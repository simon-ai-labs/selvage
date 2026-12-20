<#
  Richtet den Sizzle-Pruefer unter Windows ein, ohne Administratorrechte und ohne den
  Suchpfad des Benutzers zu aendern:

    %USERPROFILE%\.elan              elan und die festgelegte Lean-Toolchain
    %USERPROFILE%\.sizzle\dotnet   .NET SDK 11 (Pruefer) und 10
    %USERPROFILE%\.sizzle\LeanCIL  LeanCIL an der festgelegten Revision, als Werkzeug gebaut

  Die Sizzle-CLI findet diese Verzeichnisse selbst. Fuer 'dotnet build' muss nur das SDK 11
  benutzt werden: entweder dieses (eng\setup\env.ps1) oder ein systemweit installiertes.

    powershell -ExecutionPolicy Bypass -File eng\setup\install.ps1
#>
param([string]$Lock = "$PSScriptRoot\..\toolchain.lock.json")
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$pin = Get-Content $Lock -Raw | ConvertFrom-Json
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
New-Item -ItemType Directory -Force $root | Out-Null
Set-Location $root
# bsdtar aus System32 muss vor einem tar aus Git fuer Windows stehen (dotnet-install entpackt damit).
$env:PATH = "$env:SystemRoot\System32;$env:PATH"

if (-not (Test-Path "$env:USERPROFILE\.elan\bin\elan.exe")) {
  Invoke-WebRequest https://raw.githubusercontent.com/leanprover/elan/master/elan-init.ps1 -OutFile elan-init.ps1
  & .\elan-init.ps1 -NoPrompt $true -DefaultToolchain none -NoModifyPath $true
}
$env:PATH = "$root\dotnet;$env:USERPROFILE\.elan\bin;$env:PATH"
$env:DOTNET_ROOT = "$root\dotnet"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$sdk = $pin.verifierSdk.version
if (-not (Test-Path "$root\dotnet\sdk\$sdk")) {
  Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
  & powershell -ExecutionPolicy Bypass -File .\dotnet-install.ps1 -Version $sdk -InstallDir "$root\dotnet"
  & powershell -ExecutionPolicy Bypass -File .\dotnet-install.ps1 -Channel 10.0 -InstallDir "$root\dotnet"
}

if (-not (Test-Path "$root\LeanCIL\.git")) { git clone "$($pin.leanCil.repository)" "$root\LeanCIL" }
Set-Location "$root\LeanCIL"
git fetch --quiet origin
git checkout --quiet --detach $pin.leanCil.revision
elan toolchain install $pin.leanToolchain
dotnet pack Extractor -c Release -o artifacts\packages
if (Test-Path .tools) { Remove-Item -Recurse -Force .tools }
dotnet tool install Nethermind.LeanCIL --tool-path "$root\LeanCIL\.tools" --add-source "$root\LeanCIL\artifacts\packages" --prerelease
& "$root\LeanCIL\.tools\leancil.exe" --version
Write-Output "Sizzle-Pruefer eingerichtet unter $root."
