<#
  Uses the release files the way a user does, with the real prover and nothing from the repository:
  install.ps1, 'dotnet new sizzle', 'dotnet build -c Release'. The project of the template must be
  proven, and with one defect in its method the same build must fail with a counterexample.
  It installs into the profile of the current user, so it is meant for a fresh machine.

    powershell -ExecutionPolicy Bypass -File eng\release\try.ps1 -Files artifacts\release
#>
param(
  [Parameter(Mandatory)][string]$Files,
  [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) "sizzle-try-$([Guid]::NewGuid().ToString('N').Substring(0, 8))")
)
$ErrorActionPreference = 'Stop'
$Files = (Resolve-Path $Files).Path
New-Item -ItemType Directory $Work | Out-Null

& powershell -NoProfile -ExecutionPolicy Bypass -File "$Files\install.ps1" -PackageSource $Files
if ($LASTEXITCODE -ne 0) { throw "install.ps1 failed with exit code $LASTEXITCODE." }
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
. "$root\env.ps1"

Set-Location $Work
# Users get Sizzle.Sdk from nuget.org. This version is not there yet, so here it comes from the files.
Set-Content nuget.config @"
<configuration>
  <packageSources>
    <clear />
    <add key="release-files" value="$Files" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="release-files"><package pattern="Sizzle.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@
dotnet new sizzle -n MyProject
if ($LASTEXITCODE -ne 0) { throw "dotnet new sizzle failed with exit code $LASTEXITCODE." }
Set-Location MyProject

# English messages, whatever the language of the machine; the output is shown and searched.
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
dotnet build -c Release | Tee-Object -Variable proven
if ($LASTEXITCODE -ne 0 -or -not ($proven -match 'Sizzle: all rules of MyProject are proven')) {
  throw 'The project of the template was not proven with the packages.'
}

$source = Get-Content Amounts.cs -Raw
$body = 'return total > paid ? checked(total - paid) : 0L;'
if (-not $source.Contains($body)) { throw 'The template no longer contains the method body this script breaks.' }
Set-Content Amounts.cs $source.Replace($body, 'return checked(total - paid);')
dotnet build -c Release | Tee-Object -Variable refuted
if ($LASTEXITCODE -eq 0 -or -not ($refuted -match 'Amounts\.cs\(\d+,\d+\): error SIZ2001: .*Input \(total = ')) {
  throw 'The defect was not refuted with concrete inputs.'
}
Write-Output 'The packages are usable: the template is proven, and a defect in it is refuted.'
exit 0
