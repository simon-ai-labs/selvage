<#
  Runs the extension in a real Visual Studio with the real tool, in the way issue 379 describes: a mistake that is never saved, its input
  in the error list, text that is no C#, the repair, the setting of the project, and at last a saved mistake that stops the build. Needs Windows, Visual Studio and a project that was built once.

    powershell -ExecutionPolicy Bypass -File run.ps1 -Tool <selvage.dll> -Project <Delivery.csproj> -Vsix <file>

  The project has the method Outstanding of the quickstart in Code.cs. Visual Studio cannot be told to wait for a diagnostic, so its error list is
  asked until it says what is expected.

  The installation takes minutes and does not need the project. In two calls the project can be built meanwhile:

    powershell -ExecutionPolicy Bypass -File run.ps1 -InstallOnly -Vsix <file>
    powershell -ExecutionPolicy Bypass -File run.ps1 -Installed -Tool <selvage.dll> -Project <Delivery.csproj>
#>
[CmdletBinding(DefaultParameterSetName = 'Whole')]
param(
  [Parameter(Mandatory, ParameterSetName = 'Whole')][Parameter(Mandatory, ParameterSetName = 'Installed')][string]$Tool,
  [Parameter(Mandatory, ParameterSetName = 'Whole')][Parameter(Mandatory, ParameterSetName = 'Installed')][string]$Project,
  [Parameter(Mandatory, ParameterSetName = 'Whole')][Parameter(Mandatory, ParameterSetName = 'InstallOnly')][string]$Vsix,
  [Parameter(ParameterSetName = 'Whole')][Parameter(ParameterSetName = 'Installed')][string]$Screenshot = '',
  [Parameter(Mandatory, ParameterSetName = 'InstallOnly')][switch]$InstallOnly,
  [Parameter(Mandatory, ParameterSetName = 'Installed')][switch]$Installed
)
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$path = & $vswhere -latest -prerelease -property installationPath
$major = (& $vswhere -latest -prerelease -property installationVersion).Split('.')[0]
Write-Output "Visual Studio $(& $vswhere -latest -prerelease -property catalog_productDisplayVersion)"

function Find-Extension {
  Get-ChildItem "$env:LOCALAPPDATA\Microsoft\VisualStudio\$major.*\Extensions", "$path\Common7\IDE\Extensions", "$path\Common7\IDE\VSExtensions" -Recurse -Filter Selvage.VisualStudio.dll -ErrorAction SilentlyContinue | Select-Object -First 1
}

if (-not $Installed) {
  # VSIXInstaller hands over to this program and gives up quietly there, because the extension is not signed. A person is asked, a test says so.
  $setup = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\setup.exe"
  $installer = Start-Process $setup -ArgumentList 'modify', '--installPath', "`"$path`"", '--vsix', "`"$((Resolve-Path $Vsix).Path)`"", '--quiet', '--norestart', '--allowUnsignedExtensions' -Wait -PassThru
  Write-Output "Installer: $($installer.ExitCode)"
}
if (-not (Find-Extension)) {
  throw 'The extension was not installed.'
}
Write-Output "Installed: $((Find-Extension).FullName)"
if ($InstallOnly) { exit 0 }

$Project = (Resolve-Path $Project).Path
$source = Join-Path (Split-Path $Project) 'Code.cs'
$config = Join-Path (Split-Path $Project) 'selvage.config'
$solution = Join-Path (Split-Path $Project) 'Try.sln'
dotnet new sln --name Try --output (Split-Path $Project) --format sln --force | Out-Null
dotnet sln $solution add $Project | Out-Null

$env:SELVAGE_LSP_COMMAND = "dotnet $Tool"
$env:SELVAGE_LSP_TRUST = '1'
$studio = Start-Process "$path\Common7\IDE\devenv.exe" -ArgumentList "`"$solution`"" -PassThru

# The first start asks for an account and for a colour, and Visual Studio answers nobody before that.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Skip-Welcome {
  $mine = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $studio.Id
  foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $mine)) {
    foreach ($part in $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
      $pattern = $null
      if ($part.Current.Name -match '^(Skip and add accounts later|Skip this for now|Not now|Start Visual Studio)' -and $part.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        Write-Output "Pressed: $($part.Current.Name)"
        $pattern.Invoke()
        return
      }
    }
  }
}

function Connect-Studio {
  for ($i = 0; $i -lt 150; $i++) {
    try { return [System.Runtime.InteropServices.Marshal]::GetActiveObject("VisualStudio.DTE.$major.0") }
    # After a window of the first start was closed, this call can also fail with the error of automation. It means the same: not ready yet.
    catch [System.Runtime.InteropServices.COMException], [System.Windows.Automation.ElementNotAvailableException] { Start-Sleep -Seconds 2 }
    try { Skip-Welcome | Write-Host } catch [System.Windows.Automation.ElementNotAvailableException] { Write-Host 'The window has changed meanwhile.' }
  }
  throw 'Visual Studio did not get ready.'
}

# Visual Studio refuses calls while it is busy. The same call is made again then.
function Invoke-Studio([scriptblock]$call, [int]$attempts = 300) {
  for ($i = 1; ; $i++) {
    try { return & $call }
    catch [System.Runtime.InteropServices.COMException], [System.Management.Automation.RuntimeException] {
      if ($i -ge $attempts) { throw }
      Start-Sleep -Seconds 1
    }
  }
}

# The list that automation offers does not hold what a language server reports, so the test reads the one on the screen.
function Find-Refutation {
  $mine = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $studio.Id
  foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $mine)) {
    foreach ($part in $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($part.Current.Name -match 'Outstanding is refuted') { return $part.Current.Name }
    }
  }
  return ''
}

function Wait-For([string]$what, [scriptblock]$test) {
  for ($i = 0; $i -lt 180; $i++) {
    $value = Invoke-Studio $test
    if ($value) { return $value }
    Start-Sleep -Seconds 1
  }
  throw "Visual Studio does not show: $what"
}

function Save-Screen {
  if (-not $Screenshot) { return }
  Add-Type -AssemblyName System.Windows.Forms, System.Drawing
  $area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $image = New-Object System.Drawing.Bitmap $area.Width, $area.Height
  [System.Drawing.Graphics]::FromImage($image).CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
  $image.Save($Screenshot)
}

try {
  $dte = Connect-Studio
  Invoke-Studio { if (-not $dte.Solution.IsOpen) { throw 'The solution is not open yet.' } }
  Invoke-Studio { $dte.ItemOperations.OpenFile($source) | Out-Null }
  $saved = Get-Content $source -Raw
  $document = Invoke-Studio { $dte.ActiveDocument.Object('TextDocument') }
  $right = 'return total > paid ? checked(total - paid) : 0L;'
  $broken = 'return checked(total - paid);'

  function Set-Text([string]$from, [string]$to) {
    Invoke-Studio {
      $start = $document.StartPoint.CreateEditPoint()
      $text = $start.GetText($document.EndPoint)
      if (-not $text.Contains($from)) { throw "The editor does not hold '$from'." }
      $start.ReplaceText($document.EndPoint, $text.Replace($from, $to), 0)
    }
  }

  Invoke-Studio { $dte.ExecuteCommand('View.ErrorList') }
  Set-Text $right $broken
  $shown = Wait-For 'the refutation' { Find-Refutation }
  Write-Output $shown
  if ($shown -notmatch 'total = 0, paid = 1') { throw 'The input is missing.' }
  Save-Screen
  $invalid = 'return checked(total - ;'
  Set-Text $broken $invalid
  Wait-For 'that nothing is said about text that does not compile' { -not (Find-Refutation) } | Out-Null
  Set-Text $invalid $broken
  Wait-For 'the refutation after the text that did not compile' { Find-Refutation } | Out-Null
  Set-Text $broken $right
  Wait-For 'the end of the refutation' { -not (Find-Refutation) } | Out-Null

  # The project says no while a mistake is shown, and yes again.
  Set-Text $right $broken
  Wait-For 'the second refutation' { Find-Refutation } | Out-Null
  Set-Content $config '{"liveVerification":false}'
  Wait-For 'that the project switched it off' { -not (Find-Refutation) } | Out-Null
  Remove-Item $config
  Wait-For 'the refutation of the text at hand' { Find-Refutation } | Out-Null
  if ((Get-Content $source -Raw) -ne $saved) { throw 'The file on the disk was written.' }
  if ($Screenshot) { $Screenshot = $Screenshot -replace '\.png$', '-repaired.png'; Save-Screen }

  # Only the build decides: it stops at the saved mistake with the same input, and passes after the repair.
  Invoke-Studio { $dte.ActiveDocument.Save() | Out-Null }
  $output = & dotnet build $Project -tl:off --disable-build-servers
  if ($LASTEXITCODE -eq 0 -or -not ($output -match 'Code\.cs\(\d+,\d+\): error SEL2001: .*total = 0, paid = 1')) { $output | ForEach-Object { "  $_" }; throw 'The build did not stop at the saved mistake.' }
  Set-Text $broken $right
  Invoke-Studio { $dte.ActiveDocument.Save() | Out-Null }
  $output = & dotnet build $Project -tl:off --disable-build-servers
  if ($LASTEXITCODE -ne 0) { $output; throw 'The build did not pass after the repair.' }
  Write-Output 'The extension showed the input of the mistake, took it back after the repair and followed the setting of the project, and the build decided the same.'
}
catch {
  Save-Screen
  throw
}
finally {
  if (-not $studio.HasExited) { Stop-Process -Id $studio.Id -Force }
  & dotnet $Tool live stop
}
