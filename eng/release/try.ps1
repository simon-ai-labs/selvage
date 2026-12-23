<#
  Uses the release files the way a user does, with the real prover and nothing from the repository:
  an ordinary class library, 'dotnet add package Selvage.Build', 'dotnet build -c Release', and the same
  with 'dotnet new selvage'. Both projects must be proven, and with one defect in the method the same
  build must fail with a counterexample. The .NET SDK 11 must be installed; the first build fetches Lean.

  Packages, templates and Lean go into the work directory, not into the profile of the user.

    powershell -ExecutionPolicy Bypass -File eng\release\try.ps1 -Files artifacts\release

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
$env:SELVAGE_HOME = "$Work\home"
$env:ELAN_HOME = "$Work\no-elan"
$env:SELVAGE_LAKE = ''
$env:NUGET_PACKAGES = "$Work\packages"
$env:DOTNET_CLI_HOME = "$Work\cli"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
# English messages, whatever the language of the machine; the output is shown and searched.
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
if ($LeanArchive) { $env:SelvageLeanArchive = (Resolve-Path $LeanArchive).Path }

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
    <packageSource key="release-files"><package pattern="Selvage.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@

$template = @(Get-ChildItem $Files -Filter 'Selvage.Templates.*.nupkg')
if ($template.Count -ne 1) { throw "$Files holds $($template.Count) template packages." }
Invoke-Dotnet new install $template[0].FullName
Invoke-Dotnet new selvage -n FromTemplate
Invoke-Dotnet new classlib -n FromPackage --framework net11.0
Invoke-Dotnet add FromPackage package Selvage.Build --prerelease
Remove-Item FromPackage\Class1.cs
Copy-Item FromTemplate\Amounts.cs FromPackage\Amounts.cs

$body = 'return total > paid ? checked(total - paid) : 0L;'
foreach ($project in 'FromPackage', 'FromTemplate') {
  dotnet build $project -c Release | Tee-Object -Variable proven
  if ($LASTEXITCODE -ne 0 -or -not ($proven -match "Selvage: all rules of $project are proven")) {
    throw "$project was not proven with the packages."
  }

  $source = Get-Content $project\Amounts.cs -Raw
  if (-not $source.Contains($body)) { throw 'The template no longer contains the method body this script breaks.' }
  Set-Content $project\Amounts.cs $source.Replace($body, 'return checked(total - paid);')
  dotnet build $project -c Release | Tee-Object -Variable refuted
  if ($LASTEXITCODE -eq 0 -or -not ($refuted -match 'Amounts\.cs\(\d+,\d+\): error SEL2001: .*Input \(total = ')) {
    throw "The defect in $project was not refuted with concrete inputs."
  }
}
Write-Output 'The packages are usable: both projects are proven, and a defect in each is refuted.'
exit 0
