# Prepares this PowerShell session for Sizzle:
#   . eng\setup\env.ps1        (after the setup: . $env:USERPROFILE\.sizzle\env.ps1)
#
# - puts the .NET SDK 11 set up by install.ps1 first on the path,
# - defines the command 'sizzle', which runs the CLI out of the Sizzle.Sdk package: in a project the
#   version that its global.json pins, elsewhere the one that the setup placed. Commands that need the
#   toolchain lock get the lock of the same package unless --lock is given, as the build does.
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
$env:PATH = "$root\dotnet;$env:PATH"
$env:DOTNET_ROOT = "$root\dotnet"

function sizzle {
  $sizzleHome = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
  $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }

  # The nearest global.json decides, as it does for the build.
  $pinned = $null
  $directory = Get-Item -LiteralPath (Get-Location -PSProvider FileSystem).ProviderPath
  while ($directory) {
    $file = Join-Path $directory.FullName 'global.json'
    if (Test-Path -LiteralPath $file) {
      $pinned = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).'msbuild-sdks'.'Sizzle.Sdk'
      break
    }
    $directory = $directory.Parent
  }

  $places = @("$sizzleHome\sdk", "$cache\sizzle.sdk")
  $tools = if ($pinned) { $places | ForEach-Object { "$_\$pinned\tools" } }
           else { $places | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object { Get-ChildItem -LiteralPath $_ -Directory | Sort-Object LastWriteTime -Descending | ForEach-Object { "$($_.FullName)\tools" } } }
  $tool = $tools | Where-Object { Test-Path -LiteralPath "$_\sizzle.dll" } | Select-Object -First 1
  if (-not $tool) {
    $what = if ($pinned) { "Sizzle.Sdk $pinned (pinned in $file)" } else { 'Sizzle.Sdk' }
    Write-Error "$what was not found under $($places -join ' or '). Run the setup, or restore the project with 'dotnet restore'."
    $global:LASTEXITCODE = 4
    return
  }

  $arguments = @($args)
  $needsLock = 'doctor', 'init', 'verify', 'accept', 'approve', 'check'
  if ($arguments.Count -gt 0 -and $needsLock -ccontains $arguments[0] -and -not ($arguments | Where-Object { $_ -cin '--lock', '--help', '-h' })) {
    $arguments += '--lock', "$tool\toolchain.lock.json"
  }

  & dotnet "$tool\sizzle.dll" @arguments
}
