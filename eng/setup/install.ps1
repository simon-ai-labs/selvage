<#
  Sets up the Sizzle verifier on Windows, without administrator rights and without
  changing the user's search path:

    %USERPROFILE%\.elan              elan and the pinned Lean toolchain
    %USERPROFILE%\.sizzle\dotnet   .NET SDK 11 (verifier) and 10
    %USERPROFILE%\.sizzle\LeanCIL  LeanCIL at the pinned revision, built as a tool

  The Sizzle CLI finds these directories by itself. For 'dotnet build' only the SDK 11 has to
  be used: either this one (eng\setup\env.ps1) or one installed system-wide.

    powershell -ExecutionPolicy Bypass -File eng\setup\install.ps1
#>
param([string]$Lock = "$PSScriptRoot\..\toolchain.lock.json")
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$pin = Get-Content $Lock -Raw | ConvertFrom-Json
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
New-Item -ItemType Directory -Force $root | Out-Null
Set-Location $root
# bsdtar from System32 must come before a tar from Git for Windows (dotnet-install unpacks with it).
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
Write-Output "Sizzle verifier set up under $root."
