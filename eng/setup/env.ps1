# Puts the .NET SDK 11 set up by install.ps1 first on the path for this PowerShell session:
#   . eng\setup\env.ps1
$root = if ($env:SIZZLE_HOME) { $env:SIZZLE_HOME } else { "$env:USERPROFILE\.sizzle" }
$env:PATH = "$root\dotnet;$env:PATH"
$env:DOTNET_ROOT = "$root\dotnet"
