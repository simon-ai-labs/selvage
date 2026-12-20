# Stellt fuer diese PowerShell-Sitzung das von install.ps1 eingerichtete .NET SDK 11 voran:
#   . eng\setup\env.ps1
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
$env:PATH = "$root\dotnet;$env:PATH"
$env:DOTNET_ROOT = "$root\dotnet"
