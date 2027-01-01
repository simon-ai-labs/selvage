<#
  Uses the release files the way a user does, with the real prover and nothing from the repository:
  an ordinary class library, 'dotnet add package Selvage.Build', a plain 'dotnet build', 'dotnet build -c Release', and
  the same with 'dotnet new selvage'. Both projects must be proven in both configurations, and with one defect in the
  method each of these builds must fail with a counterexample. A plain 'dotnet test' of a test project must stop at the
  defect in the same way, and run the tests once it is corrected. The .NET tool Selvage, installed in between, must approve and
  accept the proven project and reject the one with the defect. The local service must refute and prove the text of a file
  without a build, and the build after it must take its proof (issues 373 and 380). The .NET SDK 11 must be installed; the first build fetches Lean.

  Packages, templates and Lean go into the work directory, not into the profile of the user.

    powershell -ExecutionPolicy Bypass -File eng\release\try.ps1 -Files artifacts\release      Windows
    pwsh -File eng/release/try.ps1 -Files artifacts/release                                    Windows, Linux or a Mac

  -LeanArchive <file>  takes the pinned Lean archive from a file instead of downloading it.
  -Part Builds|Tool    does one half, each on a machine of its own: the builds of both projects, or the tool, the guided setup, the tests and the edits.
                       Both halves start without Lean and together do all that the script does without this.
#>
param(
  [Parameter(Mandatory)][string]$Files,
  [string]$LeanArchive = '',
  [ValidateSet('All', 'Builds', 'Tool')][string]$Part = 'All',
  [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) "selvage-try-$([Guid]::NewGuid().ToString('N').Substring(0, 8))")
)
$ErrorActionPreference = 'Stop'
$builds = $Part -ne 'Tool'
$withTool = $Part -ne 'Builds'
$Files = (Resolve-Path $Files).Path
New-Item -ItemType Directory $Work | Out-Null
$Work = (Resolve-Path $Work).Path

# Nothing that is already on this machine may help: no Lean, no cached package, no registered template.
$env:SELVAGE_HOME = Join-Path $Work 'home'
$env:ELAN_HOME = Join-Path $Work 'no-elan'
$env:SELVAGE_LAKE = ''
$env:NUGET_PACKAGES = Join-Path $Work 'packages'
$env:DOTNET_CLI_HOME = Join-Path $Work 'cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
# English messages, whatever the language of the machine; the output is shown and searched.
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
if ($LeanArchive) { $env:SelvageLeanArchive = (Resolve-Path $LeanArchive).Path }

# The commands of PowerShell take / on every system. What a program is given is written as a user of this system writes it.
function Get-Native([string]$path) { $path.Replace('/', [IO.Path]::DirectorySeparatorChar) }

function Invoke-Dotnet {
  & dotnet @args | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "dotnet $args failed with exit code $LASTEXITCODE." }
}

Set-Location $Work
# Users get the packages from nuget.org. The files are tried before they are published there, so here they come from the files.
Set-Content nuget.config @"
<configuration>
  <packageSources>
    <clear />
    <add key="release-files" value="$Files" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="release-files"><package pattern="Selvage" /><package pattern="Selvage.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@

$template = @(Get-ChildItem $Files -Filter 'Selvage.Templates.*.nupkg')
if ($template.Count -ne 1) { throw "$Files holds $($template.Count) template packages." }
Invoke-Dotnet new install $template[0].FullName
Invoke-Dotnet new selvage -n FromTemplate
$tool = @(Get-ChildItem $Files -Filter 'Selvage.*.nupkg' | Where-Object Name -match '^Selvage\.(\d.*)\.nupkg$')
if ($tool.Count -ne 1) { throw "$Files holds $($tool.Count) tool packages." }
$version = $tool[0].Name -replace '^Selvage\.(\d.*)\.nupkg$', '$1'
if ($withTool) {
  # The package of the tool holds the same template. Both at once would offer 'selvage' twice.
  Invoke-Dotnet new uninstall Selvage.Templates
  Invoke-Dotnet new install $tool[0].FullName
  Invoke-Dotnet new selvage -n FromTool
  foreach ($file in 'Amounts.cs', 'global.json', '.gitignore') {
    if ((Get-Content "FromTool/$file" -Raw).Replace('FromTool', 'FromTemplate') -ne (Get-Content "FromTemplate/$file" -Raw)) { throw "The two templates differ in $file." }
  }
}
Invoke-Dotnet new classlib -n FromPackage --framework net11.0
# The version of these files: --prerelease would take a newer one that is published on nuget.org.
Invoke-Dotnet add FromPackage package Selvage.Build --version $version
Remove-Item FromPackage/Class1.cs
Copy-Item FromTemplate/Amounts.cs FromPackage/Amounts.cs

if ($withTool) {
  # The guided setup of issue 379 in a repository of its own, without a person and without an editor.
  New-Item -ItemType Directory Guided | Out-Null
  git init --quiet Guided
  Invoke-Dotnet new classlib -n App -o (Get-Native 'Guided/App') --framework net11.0
  Copy-Item FromTemplate/Amounts.cs Guided/App/Amounts.cs
  Push-Location Guided
  # PowerShell keeps a bare -- for itself, and dotnet would take the second --yes as its own then.
  Invoke-Dotnet tool exec selvage --version $version --yes '--' start --yes --editor none
  # The setup ends with a build. If it proved every rule and nothing changed since, this one says so instead of verifying again (ADR-54).
  & dotnet build App | Tee-Object -Variable guided | Out-Host
  if ($LASTEXITCODE -ne 0 -or -not ($guided -match 'Selvage: (all rules of App are proven|nothing changed since the last verification of App)') -or -not (Test-Path dotnet-tools.json)) { throw 'The guided setup did not leave a proven project and the tool.' }
  Pop-Location

  # The tool beside the packages, as a local tool of the work directory. --lock is left out: its own lock applies.
  Invoke-Dotnet new tool-manifest
  Invoke-Dotnet tool install selvage --version $version
  $toolArguments = '--project', (Get-Native 'FromPackage/FromPackage.csproj'), '--required', (Get-Native 'FromPackage/selvage.required.json')

  $tests = @'
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Checks;

[TestClass]
public class AmountsTests
{
    [TestMethod]
    public void NothingIsOwedAfterTheWholeSum() => Assert.AreEqual(0L, FromTemplate.Amounts.Outstanding(5L, 5L));
}
'@
  Invoke-Dotnet new mstest -n Checks --framework net11.0
  Get-ChildItem Checks -Filter '*.cs' | Remove-Item
  Set-Content Checks/AmountsTests.cs $tests
  Invoke-Dotnet add Checks reference (Get-Native 'FromPackage/FromPackage.csproj')
}

# A command that must fail. Its output is shown indented, so that GitHub does not mark the expected errors as errors of
# the run: the problem matcher of setup-dotnet takes only lines that start without a space. The check reads the original.
function Assert-Refuted {
  & dotnet @args | Tee-Object -Variable refuted | ForEach-Object { "  $_" } | Out-Host
  if ($LASTEXITCODE -eq 0 -or -not ($refuted -match 'Amounts\.cs\(\d+,\d+\): error SEL2001: .*Input \(total = ')) {
    throw "dotnet $args did not refute the defect with concrete inputs."
  }
}

function Assert-Proven([string]$project, [string]$form, [string[]]$options) {
  & dotnet build $project @options | Tee-Object -Variable proven | Out-Host
  if ($LASTEXITCODE -ne 0 -or -not ($proven -match "Selvage: all rules of $project are proven for $form")) {
    throw "dotnet build $project $options did not prove the project with the packages."
  }
}

# The verification of edits, by hand and without an editor. It is another process of the same tool, reached over a pipe.
function Assert-Live {
  $file = 'FromPackage/Amounts.cs'
  $live = 'selvage', 'live', 'verify', '--project', (Get-Native 'FromPackage/FromPackage.csproj'), '--trust'
  $kept = Get-Content $file -Raw
  try {
    Invoke-Dotnet @live
    Set-Content $file $kept.Replace($body, 'return checked(total - paid);')
    Assert-Refuted @live
    Set-Content $file $kept.Replace($body, 'return total >= paid ? checked(total - paid) : 0L;')
    Invoke-Dotnet @live
    & dotnet build FromPackage | Tee-Object -Variable built | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not ($built -match 'proofs were accepted by Lean before this build')) { throw 'The build did not take the proof of the edit.' }
    Set-Content FromPackage/selvage.config '{"liveVerification":false}'
    & dotnet @live | Out-Host
    if ($LASTEXITCODE -ne 4) { throw "The verification of edits is switched off and ended with exit code $LASTEXITCODE instead of 4." }
    Remove-Item FromPackage/selvage.config
  }
  finally {
    Set-Content $file $kept
    Invoke-Dotnet selvage live stop
  }
}

# The skill as a version up to 1.1.0 left it, without a revision. The first build has to replace both copies.
$skills = 'FromPackage/.claude/skills/selvage/SKILL.md', 'FromPackage/.agents/skills/selvage/SKILL.md'
foreach ($skill in $skills) {
  New-Item -ItemType Directory (Split-Path $skill) -Force | Out-Null
  Set-Content $skill 'The text of an earlier version.'
}

$body = 'return total > paid ? checked(total - paid) : 0L;'
foreach ($project in 'FromPackage', 'FromTemplate') {
  $tooled = $withTool -and $project -eq 'FromPackage'
  if (-not $builds -and -not $tooled) { continue }

  # The first build is the one everybody types: Debug, which proves the optimised form of the build.
  Assert-Proven $project 'the optimised form of this build'
  if ($builds) { Assert-Proven $project '.*Release' @('-c', 'Release') }

  if ($project -eq 'FromPackage') {
    foreach ($skill in $skills) {
      $text = Get-Content $skill -Raw
      if ($text -match 'earlier version' -or $text -notmatch '(?m)^Skill revision: \d+') { throw "The build did not replace the older $skill." }
      if (@(Get-ChildItem (Split-Path $skill) -Force).Count -ne 1) { throw "The build left more than the skill beside $skill." }
    }
  }
  if ($tooled) {
    Invoke-Dotnet selvage doctor
    Invoke-Dotnet selvage approve @toolArguments --out (Get-Native 'tool/approve')
    Invoke-Dotnet selvage accept @toolArguments --out (Get-Native 'tool/accept')
    Invoke-Dotnet test Checks
    Assert-Live
  }

  $source = Get-Content $project/Amounts.cs -Raw
  if (-not $source.Contains($body)) { throw 'The template no longer contains the method body this script breaks.' }
  Set-Content $project/Amounts.cs $source.Replace($body, 'return checked(total - paid);')
  if ($builds) {
    Assert-Refuted build $project
    Assert-Refuted build $project -c Release
  }
  if ($tooled) { Assert-Refuted test Checks }

  # Corrected, it is proven again, and nothing of the defect is left behind.
  Set-Content $project/Amounts.cs $source
  if ($builds) { Assert-Proven $project 'the optimised form of this build' }
  if ($tooled) { Invoke-Dotnet test Checks }
  Set-Content $project/Amounts.cs $source.Replace($body, 'return checked(total - paid);')
}
if ($withTool) {
  dotnet selvage verify @toolArguments --out (Get-Native 'tool/refuted') | Out-Host
  if ($LASTEXITCODE -ne 2) { throw "The tool ended with exit code $LASTEXITCODE instead of 2 for the project with the defect." }
}
$shown = @()
if ($builds) { $shown += 'both projects are proven in Debug and Release, and a defect in each is refuted by both' }
if ($withTool) { $shown += 'the guided setup leaves a proven project, the tool accepts a proven project and refuses one with a defect, a test run stops at the defect, and an edit is judged without a build' }
Write-Output "The packages are usable: $($shown -join '; ')."
exit 0
