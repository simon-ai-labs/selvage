<#
  Builds a project with the package once (project.ps1) and installs the extension at the same time (run.ps1 -InstallOnly).
  Each takes minutes and neither needs the other. Needs Windows, Visual Studio and PowerShell 7 beside Windows PowerShell.

    powershell -ExecutionPolicy Bypass -File prepare.ps1 -Packages <directory> -Extension <directory with the .vsix> -Tool <directory> -Project <directory>

  The installer writes into files, so that its output stands in one piece behind that of the build.
#>
param(
  [Parameter(Mandatory)][string]$Packages,
  [Parameter(Mandatory)][string]$Extension,
  [Parameter(Mandatory)][string]$Tool,
  [Parameter(Mandatory)][string]$Project
)
$ErrorActionPreference = 'Stop'
$vsix = @(Get-ChildItem $Extension -Filter *.vsix)
$output, $errors = "$pwd\install.txt", "$pwd\install-errors.txt"
$install = Start-Process powershell -PassThru -NoNewWindow -RedirectStandardOutput $output -RedirectStandardError $errors -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$PSScriptRoot\run.ps1", '-InstallOnly', '-Vsix', $vsix[0].FullName
# Without this .NET forgets the exit code of a process that ends before it is asked for.
$install.Handle | Out-Null
pwsh -NoProfile -File "$PSScriptRoot\project.ps1" -Packages $Packages -Tool $Tool -Project $Project
$built = $LASTEXITCODE
$install.WaitForExit()
Get-Content $output, $errors
if ($built -ne 0) { throw 'The project was not built.' }
if ($install.ExitCode -ne 0) { throw "The extension was not installed, exit code $($install.ExitCode)." }
