<#
  Uses the release files the way a user does, with the real prover and nothing from the repository:
  an ordinary class library, 'dotnet add package Selvage.Build', a plain 'dotnet build', 'dotnet build -c Release', and
  the same with 'dotnet new selvage'. Both projects must be proven in both configurations, and with one defect in the
  method each of these builds must fail with a counterexample. A plain 'dotnet test' of a test project must stop at the
  defect in the same way, and run the tests once it is corrected. The .NET tool Selvage, installed in between, must approve and
  accept the proven project and reject the one with the defect. The .NET SDK 11 must be installed; the first build fetches Lean.

  Packages, templates and Lean go into the work directory, not into the profile of the user.

    powershell -ExecutionPolicy Bypass -File eng\release\try.ps1 -Files artifacts\release      Windows
    pwsh -File eng/release/try.ps1 -Files artifacts/release                                    Windows, Linux or a Mac

  -LeanArchive <file>  takes the pinned Lean archive from a file instead of downloading it.
#>
param(
  [Parameter(Mandatory)][string]$Files,
  [string]$LeanArchive = '',
  [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) "selvage-try-$([Guid]::NewGuid().ToString('N').Substring(0, 8))")
)
$ErrorActionPreference = 'Stop'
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
# The package of the tool holds the same template. Both at once would offer 'selvage' twice.
Invoke-Dotnet new uninstall Selvage.Templates
$tool = @(Get-ChildItem $Files -Filter 'Selvage.*.nupkg' | Where-Object Name -match '^Selvage\.(\d.*)\.nupkg$')
if ($tool.Count -ne 1) { throw "$Files holds $($tool.Count) tool packages." }
$version = $tool[0].Name -replace '^Selvage\.(\d.*)\.nupkg$', '$1'
Invoke-Dotnet new install $tool[0].FullName
Invoke-Dotnet new selvage -n FromTool
foreach ($file in 'Amounts.cs', 'global.json', '.gitignore') {
  if ((Get-Content "FromTool/$file" -Raw).Replace('FromTool', 'FromTemplate') -ne (Get-Content "FromTemplate/$file" -Raw)) { throw "The two templates differ in $file." }
}
Invoke-Dotnet new classlib -n FromPackage --framework net11.0
Invoke-Dotnet add FromPackage package Selvage.Build --prerelease
Remove-Item FromPackage/Class1.cs
Copy-Item FromTemplate/Amounts.cs FromPackage/Amounts.cs

# The tool beside the packages, as a local tool of the work directory. --lock is left out: its own lock applies.
Invoke-Dotnet new tool-manifest
Invoke-Dotnet tool install selvage --version $version
$toolArguments = '--project', (Get-Native 'FromPackage/FromPackage.csproj'), '--proofs', (Get-Native 'FromPackage/obj/selvage/proofs'), '--required', (Get-Native 'FromPackage/selvage.required.json')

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

# The skill as a version up to 1.1.0 left it, without a revision. The first build has to replace both copies.
$skills = 'FromPackage/.claude/skills/selvage/SKILL.md', 'FromPackage/.agents/skills/selvage/SKILL.md'
foreach ($skill in $skills) {
  New-Item -ItemType Directory (Split-Path $skill) -Force | Out-Null
  Set-Content $skill 'The text of an earlier version.'
}

$body = 'return total > paid ? checked(total - paid) : 0L;'
foreach ($project in 'FromPackage', 'FromTemplate') {
  # The first build is the one everybody types: Debug, which proves the optimised form of the build.
  Assert-Proven $project 'the optimised form of this build'
  Assert-Proven $project '.*Release' @('-c', 'Release')

  if ($project -eq 'FromPackage') {
    foreach ($skill in $skills) {
      $text = Get-Content $skill -Raw
      if ($text -match 'earlier version' -or $text -notmatch '(?m)^Skill revision: \d+') { throw "The build did not replace the older $skill." }
      if (@(Get-ChildItem (Split-Path $skill) -Force).Count -ne 1) { throw "The build left more than the skill beside $skill." }
    }
    Invoke-Dotnet selvage doctor --proofs (Get-Native 'FromPackage/obj/selvage/proofs')
    Invoke-Dotnet selvage approve @toolArguments --out (Get-Native 'tool/approve')
    Invoke-Dotnet selvage accept @toolArguments --out (Get-Native 'tool/accept')
    Invoke-Dotnet test Checks
  }

  $source = Get-Content $project/Amounts.cs -Raw
  if (-not $source.Contains($body)) { throw 'The template no longer contains the method body this script breaks.' }
  Set-Content $project/Amounts.cs $source.Replace($body, 'return checked(total - paid);')
  Assert-Refuted build $project
  Assert-Refuted build $project -c Release
  if ($project -eq 'FromPackage') { Assert-Refuted test Checks }

  # Corrected, it is proven again, and nothing of the defect is left behind.
  Set-Content $project/Amounts.cs $source
  Assert-Proven $project 'the optimised form of this build'
  if ($project -eq 'FromPackage') { Invoke-Dotnet test Checks }
  Set-Content $project/Amounts.cs $source.Replace($body, 'return checked(total - paid);')
}
dotnet selvage verify @toolArguments --out (Get-Native 'tool/refuted') | Out-Host
if ($LASTEXITCODE -ne 2) { throw "The tool ended with exit code $LASTEXITCODE instead of 2 for the project with the defect." }
Write-Output 'The packages are usable: both projects are proven in Debug and Release, a defect in each is refuted by both, and the tool decides the same.'
exit 0
