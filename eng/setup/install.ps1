<#
  Sets up Sizzle on Windows, without administrator rights and without changing the user's
  search path:

    %USERPROFILE%\.sizzle\packages  Sizzle.Sdk and Sizzle.Templates from the GitHub release
    %USERPROFILE%\.sizzle\sdk       the unpacked Sizzle.Sdk, from which 'sizzle' runs outside a project
    %USERPROFILE%\.sizzle\env.ps1   for one PowerShell session: the .NET SDK 11 first, and the command 'sizzle'
    %USERPROFILE%\.elan             elan and the pinned Lean toolchain
    %USERPROFILE%\.sizzle\dotnet    .NET SDK 11 (verifier) and 10

  The Sizzle packages come from the release v<Version> of <Repository> and are compared with the
  SHA256SUMS file of that release; a file that does not match stops the setup. Lean and the .NET
  SDK come from their publishers; nothing else is needed. The project template is registered with
  'dotnet new'.

    powershell -ExecutionPolicy Bypass -File install.ps1

  -PackageSource <directory>  takes the release files from a local directory (the output of
                              eng/release/pack.sh) instead of downloading them.
  -SkipToolchain              only fetches the Sizzle packages; Lean and the SDK are left as
                              they are.
#>
param(
  [string]$Lock = '',
  [string]$Version = '0.1.0-pilot.1',
  [string]$Repository = 'simon-ai-labs/sizzle',
  [string]$PackageSource = '',
  [switch]$SkipToolchain
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
New-Item -ItemType Directory -Force $root | Out-Null
$packages = Join-Path $root 'packages'
New-Item -ItemType Directory -Force $packages | Out-Null
$release = "https://github.com/$Repository/releases/download/v$Version"
if ($PackageSource) { $PackageSource = (Resolve-Path $PackageSource).Path }

# Copies or downloads one release file. A missing file is an error, never a skipped step.
function Get-ReleaseFile([string]$Name, [string]$Target) {
  if ($PackageSource) { Copy-Item (Join-Path $PackageSource $Name) $Target -Force }
  else { Invoke-WebRequest "$release/$Name" -OutFile $Target }
}

$sums = Join-Path $root 'SHA256SUMS'
Get-ReleaseFile 'SHA256SUMS' $sums
$expected = @{}
foreach ($line in Get-Content $sums) {
  if ($line -match '^([0-9a-fA-F]{64})\s+\*?(\S+)$') { $expected[$Matches[2]] = $Matches[1].ToLowerInvariant() }
}

# Fetches a release file and compares it with SHA256SUMS; a mismatch removes the file and stops.
function Install-ReleaseFile([string]$Name, [string]$Target) {
  if (-not $expected.ContainsKey($Name)) { throw "SHA256SUMS of release v$Version does not list $Name." }
  Get-ReleaseFile $Name $Target
  $actual = (Get-FileHash $Target -Algorithm SHA256).Hash.ToLowerInvariant()
  if ($actual -ne $expected[$Name]) {
    Remove-Item $Target -Force
    throw "$Name does not match SHA256SUMS of release v$Version (expected $($expected[$Name]), got $actual)."
  }
}

$sdkPackage = "Sizzle.Sdk.$Version.nupkg"
$templatePackage = "Sizzle.Templates.$Version.nupkg"
Install-ReleaseFile $sdkPackage (Join-Path $packages $sdkPackage)
Install-ReleaseFile $templatePackage (Join-Path $packages $templatePackage)
# The command 'sizzle' of env.ps1 must work before the first project has restored the package.
$unpacked = Join-Path $root "sdk\$Version"
if (Test-Path $unpacked) { Remove-Item $unpacked -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $packages $sdkPackage), $unpacked)
Install-ReleaseFile 'env.ps1' (Join-Path $root 'env.ps1')

# The lock: given explicitly, next to this script (release download), in the repository, or from the release.
if (-not $Lock) {
  $candidates = @()
  if ($PSScriptRoot) { $candidates = @("$PSScriptRoot\toolchain.lock.json", "$PSScriptRoot\..\toolchain.lock.json") }
  $Lock = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $Lock) {
    $Lock = Join-Path $root 'toolchain.lock.json'
    Install-ReleaseFile 'toolchain.lock.json' $Lock
  }
}
$pin = Get-Content $Lock -Raw | ConvertFrom-Json

if (-not $SkipToolchain) {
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

  elan toolchain install $pin.leanToolchain
  if ($LASTEXITCODE -ne 0) { throw "elan toolchain install $($pin.leanToolchain) failed with exit code $LASTEXITCODE." }
}

# Registers the template. The SDK 11 under $root is used when it is there.
if (Test-Path "$root\dotnet\dotnet.exe") {
  $env:PATH = "$root\dotnet;$env:PATH"
  $env:DOTNET_ROOT = "$root\dotnet"
}
dotnet new install (Join-Path $packages $templatePackage) --force
if ($LASTEXITCODE -ne 0) { throw "dotnet new install failed with exit code $LASTEXITCODE." }

Write-Output "Sizzle $Version set up under $root."
Write-Output "Next:  . `"$root\env.ps1`"   then   sizzle doctor ,   dotnet new sizzle -n MyProject   and   dotnet build -c Release"
