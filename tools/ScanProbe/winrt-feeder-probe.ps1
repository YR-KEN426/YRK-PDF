# Diagnostic (no app code): scan from a feeder through Windows.Devices.Scanners and log timing and files. Writes into a winrt-fmt-* folder next to this script; delete it after use (it holds scanned pages).
# Args: -Match "*TOSHIBA*" (name or id pattern), -Format Jpeg|DeviceIndependentBitmap|Default, -Dpi (0 = driver default), -Color Color|Grayscale|Default, -Pages (0 = all), -Size IsoA4 -Orient Landscape, -RegionW/-RegionH (inches), -WiaFirst, -Duplex
param([string]$Format = "DeviceIndependentBitmap", [int]$Dpi = 300, [string]$Color = "Color", [int]$Pages = 1, [string]$Match = "*dafwsdprovider*", [string]$Size = "", [string]$Orient = "Portrait", [double]$RegionW = 0, [double]$RegionH = 0, [switch]$WiaFirst, [switch]$Duplex)
$ErrorActionPreference = "Stop"
function Log($m) { "{0:HH:mm:ss.fff} {1}" -f (Get-Date), $m }
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Devices.Scanners.ImageScanner, Windows.Devices.Scanners, ContentType = WindowsRuntime]
$null = [Windows.Devices.Enumeration.DeviceInformation, Windows.Devices.Enumeration, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFolder, Windows.Storage, ContentType = WindowsRuntime]
$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }
function Await($op, [Type]$t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(); $task.Result }
$asTaskProg = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperationWithProgress`2' }

$sel = [Windows.Devices.Scanners.ImageScanner]::GetDeviceSelector()
$devs = Await ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($sel)) ([Windows.Devices.Enumeration.DeviceInformationCollection])
$info = $devs | Where-Object { ($_.Id -like $Match -or $_.Name -like $Match) } | Select-Object -First 1
Log ("device: " + $info.Name)
$scanner = Await ([Windows.Devices.Scanners.ImageScanner]::FromIdAsync($info.Id)) ([Windows.Devices.Scanners.ImageScanner])
$feeder = [Windows.Devices.Scanners.ImageScannerScanSource]::Feeder
$cfg = $scanner.FeederConfiguration
Log ("default format: " + $cfg.Format + "; DIB=" + $cfg.IsFormatSupported('DeviceIndependentBitmap') + " PNG=" + $cfg.IsFormatSupported('Png') + " JPEG=" + $cfg.IsFormatSupported('Jpeg'))
$cfg.MaxNumberOfPages = $Pages
if ($Color -ne "Default") { $cfg.ColorMode = [Windows.Devices.Scanners.ImageScannerColorMode]$Color }
if ($Dpi -gt 0) { $cfg.DesiredResolution = [Windows.Devices.Scanners.ImageScannerResolution]@{ DpiX = $Dpi; DpiY = $Dpi } }
if ($Format -ne "Default") { $cfg.Format = [Windows.Devices.Scanners.ImageScannerFormat]$Format }
$null = [Windows.Graphics.Printing.PrintMediaSize, Windows.Graphics.Printing, ContentType = WindowsRuntime]
if ($Size) { $cfg.PageSize = [Windows.Graphics.Printing.PrintMediaSize]$Size; $cfg.PageOrientation = [Windows.Graphics.Printing.PrintOrientation]$Orient; Log ("page " + $cfg.PageSize + " " + $cfg.PageOrientation + " area=" + $cfg.SelectedScanRegion.Width + "x" + $cfg.SelectedScanRegion.Height) }
if ($RegionW -gt 0) { $cfg.SelectedScanRegion = New-Object Windows.Foundation.Rect 0, 0, $RegionW, $RegionH; Log ("region set: " + $cfg.SelectedScanRegion.Width + "x" + $cfg.SelectedScanRegion.Height) }
Log ("using format=" + $cfg.Format + " color=" + $cfg.ColorMode + " dpi=" + $cfg.ActualResolution.DpiX)
$dir = Join-Path $PSScriptRoot ("winrt-fmt-" + (Get-Date -Format HHmmss))
New-Item $dir -ItemType Directory | Out-Null
$folder = Await ([Windows.Storage.StorageFolder]::GetFolderFromPathAsync($dir)) ([Windows.Storage.StorageFolder])
if ($WiaFirst) { $dm = New-Object -ComObject WIA.DeviceManager; foreach ($wi in $dm.DeviceInfos) { if ($wi.Properties.Item("Name").Value -like $Match) { $wd = $wi.Connect(); Log ("WIA status 3087=" + ($wd.Properties | Where-Object PropertyID -eq 3087).Value); [void][Runtime.InteropServices.Marshal]::ReleaseComObject($wd) } } }
if ($Duplex) { $cfg.Duplex = $true; Log ("duplex=" + $cfg.Duplex + " can=" + $cfg.CanScanDuplex) }
$t0 = Get-Date
$op = $scanner.ScanFilesToFolderAsync($feeder, $folder)
$task = $asTaskProg.MakeGenericMethod([Windows.Devices.Scanners.ImageScannerScanResult], [uint32]).Invoke($null, @($op))
try { $task.Wait() } catch { $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }; Log ("scan failed: hr=0x{0:X8} {1}" -f $e.HResult, $e.Message.Trim()) }
Log ("finished in {0:n1}s" -f ((Get-Date) - $t0).TotalSeconds)
Get-ChildItem $dir | ForEach-Object { Log ("file: {0} {1:n0} bytes" -f $_.Extension, $_.Length) }
