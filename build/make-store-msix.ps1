# Builds the Microsoft Store package (.msixupload) with the real Store identity. Unsigned: the Store signs it.
#   powershell -File build\make-store-msix.ps1 [-SkipPack] [-PackageVersion 1.2.7.0]
param(
    [string]$OutDir = (Join-Path $PSScriptRoot "..\msix-store"),
    [string]$SdkBin,
    [string]$PackageVersion,
    [switch]$SkipPack
)
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $root
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $env:Path = "C:\Program Files\dotnet;" + $env:Path }
$OutDir = [IO.Path]::GetFullPath($OutDir)
$layout = Join-Path $OutDir "layout"
$msix = Join-Path $OutDir "YrkPdf-Store.msix"
$upload = Join-Path $OutDir "YrkPdf-Store.msixupload"

$props = [xml](Get-Content (Join-Path $root "Directory.Build.props") -Raw)
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$version' must look like 1.2.3." }
$msixVersion = "$version.0"
# Store rule: the 4th part is reserved for the Store and must be 0, and every submission needs a higher version
# than the last one. To resubmit without changing the program version, pass a higher -PackageVersion
# (for example 1.2.8.0); the version shown inside the program stays $version.
if ($PackageVersion) {
    if ($PackageVersion -notmatch '^\d+\.\d+\.\d+\.0$') { throw "-PackageVersion must look like 1.2.3.0 (the 4th part must be 0 for the Store)." }
    if ([version]$PackageVersion -lt [version]"$version.0") { throw "-PackageVersion $PackageVersion is lower than the program version $version.0." }
    $msixVersion = $PackageVersion
}

# Layout-only builds work without the Windows SDK.
if (-not $SkipPack) {
    if (-not $SdkBin) {
        $sdkRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
        if (Test-Path $sdkRoot) {
            $SdkBin = Get-ChildItem $sdkRoot -Directory | Where-Object {
                $_.Name -match '^\d+\.\d+\.\d+\.\d+$' -and
                (Test-Path (Join-Path $_.FullName "x64\makeappx.exe")) -and
                (Test-Path (Join-Path $_.FullName "x64\signtool.exe"))
            } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 |
                ForEach-Object { Join-Path $_.FullName "x64" }
        }
    }
    if (-not $SdkBin -or -not (Test-Path (Join-Path $SdkBin "makeappx.exe")) -or
        -not (Test-Path (Join-Path $SdkBin "signtool.exe"))) {
        throw "Windows SDK tools not found. Install the Windows SDK (makeappx.exe and signtool.exe), or supply -SdkBin. Use -SkipPack for layout only."
    }
    $SdkBin = (Resolve-Path $SdkBin).Path
}

Write-Host "== Publish YRK PDF $msixVersion (Store)" -ForegroundColor Cyan
# Resolve and check the exact cleanup target before recursively removing it.
$layout = [IO.Path]::GetFullPath($layout)
if ([IO.Path]::GetDirectoryName($layout) -ne $OutDir.TrimEnd('\')) { throw "Invalid layout path: $layout" }
if (Test-Path $layout) { Remove-Item -LiteralPath $layout -Recurse -Force }
dotnet publish src\Yrk.PdfStudio.App -c Release -r win-x64 --self-contained true --nologo `
    -p:Version=$version -p:YrkStore=true -p:PublishReadyToRun=true -o $layout
if ($LASTEXITCODE) { throw "Publish failed (exit code $LASTEXITCODE)." }

$manifestPath = Join-Path $layout "AppxManifest.xml"
$template = Get-Content (Join-Path $PSScriptRoot "msix\AppxManifest.store.xml") -Raw
$template.Replace('{{VERSION}}', $msixVersion) | Set-Content $manifestPath -Encoding UTF8
$manifest = New-Object System.Xml.XmlDocument
$manifest.Load($manifestPath)
$ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
$ns.AddNamespace("m", "http://schemas.microsoft.com/appx/manifest/foundation/windows10")
$identity = $manifest.SelectSingleNode("/m:Package/m:Identity", $ns)
$display = $manifest.SelectSingleNode("/m:Package/m:Properties/m:PublisherDisplayName", $ns).InnerText
if ($identity.GetAttribute("Name") -cne "YannakornRujikornsupavit.YRKPDF" -or
    $identity.GetAttribute("Publisher") -cne "CN=9957B0BE-F6D1-4B7B-985B-38C01D112BD6" -or
    $identity.GetAttribute("Version") -cne $msixVersion -or
    $display -cne "Yannakorn Rujikornsupavit") { throw "Store manifest identity does not match Partner Center." }

# Read the ICO directory and isolate the largest frame (prefer higher bit depth on ties).
Add-Type -AssemblyName System.Drawing
$icoBytes = [IO.File]::ReadAllBytes((Join-Path $root "src\Yrk.PdfStudio.App\Assets\app.ico"))
$frames = for ($i = 0; $i -lt [BitConverter]::ToUInt16($icoBytes, 4); $i++) {
    $entry = 6 + 16 * $i
    $width = if ($icoBytes[$entry] -eq 0) { 256 } else { [int]$icoBytes[$entry] }
    $height = if ($icoBytes[$entry + 1] -eq 0) { 256 } else { [int]$icoBytes[$entry + 1] }
    [pscustomobject]@{ Entry = $entry; Area = $width * $height; Bits = [BitConverter]::ToUInt16($icoBytes, $entry + 6) }
}
$frame = $frames | Sort-Object Area, Bits -Descending | Select-Object -First 1
$length = [BitConverter]::ToUInt32($icoBytes, $frame.Entry + 8)
$offset = [BitConverter]::ToUInt32($icoBytes, $frame.Entry + 12)
$single = New-Object byte[] (22 + $length)
[Array]::Copy($icoBytes, 0, $single, 0, 6)
$single[4] = 1
$single[5] = 0
[Array]::Copy($icoBytes, $frame.Entry, $single, 6, 16)
[Array]::Copy([BitConverter]::GetBytes([uint32]22), 0, $single, 18, 4)
[Array]::Copy($icoBytes, $offset, $single, 22, $length)
$isPng = $icoBytes[$offset] -eq 137 -and $icoBytes[$offset + 1] -eq 80 -and
    $icoBytes[$offset + 2] -eq 78 -and $icoBytes[$offset + 3] -eq 71
if ($isPng) {
    # GDI+ Icon.ToBitmap can fail on PNG-compressed ICO frames; decode the PNG directly.
    $png = New-Object byte[] $length
    [Array]::Copy($icoBytes, $offset, $png, 0, $length)
    $stream = New-Object IO.MemoryStream(,$png)
}
else { $stream = New-Object IO.MemoryStream(,$single) }
$icon = $null
$source = $null
try {
    if ($isPng) { $source = [Drawing.Image]::FromStream($stream) }
    else {
        $icon = New-Object Drawing.Icon($stream)
        $source = $icon.ToBitmap()
    }
    $assets = Join-Path $layout "Assets"
    New-Item $assets -ItemType Directory -Force | Out-Null
    foreach ($logo in @(
        @{ Name = "Square44x44.png"; Width = 44; Height = 44 },
        @{ Name = "Square150x150.png"; Width = 150; Height = 150 },
        @{ Name = "Wide310x150.png"; Width = 310; Height = 150 },
        @{ Name = "StoreLogo.png"; Width = 50; Height = 50 }
    )) {
        $bitmap = New-Object Drawing.Bitmap($logo.Width, $logo.Height)
        $graphics = $null
        try {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            $graphics.Clear([Drawing.Color]::Transparent)
            $graphics.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $scale = [Math]::Min($logo.Width / $source.Width, $logo.Height / $source.Height)
            $w = [int][Math]::Round($source.Width * $scale)
            $h = [int][Math]::Round($source.Height * $scale)
            $graphics.DrawImage($source, [int](($logo.Width - $w) / 2), [int](($logo.Height - $h) / 2), $w, $h)
            $bitmap.Save((Join-Path $assets $logo.Name), [Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            if ($graphics) { $graphics.Dispose() }
            $bitmap.Dispose()
        }
    }
}
finally {
    if ($source) { $source.Dispose() }
    if ($icon) { $icon.Dispose() }
    $stream.Dispose()
}

Write-Host "Layout: $layout"
Write-Host "Manifest: $manifestPath"
Write-Host "Logos: $assets"
if ($SkipPack) {
    Write-Host "== Layout ready; rerun without -SkipPack to pack and sign." -ForegroundColor Green
    return
}

Write-Host "== Pack (unsigned: the Store signs the package)" -ForegroundColor Cyan
New-Item $OutDir -ItemType Directory -Force | Out-Null
& (Join-Path $SdkBin "makeappx.exe") pack /d $layout /p $msix /o
if ($LASTEXITCODE) { throw "MSIX packing failed (exit code $LASTEXITCODE)." }

# .msixupload is a zip that holds the .msix. Build it with System.IO.Compression (Compress-Archive rejects the extension).
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path $upload) { Remove-Item -LiteralPath $upload -Force }
$zip = [IO.Compression.ZipFile]::Open($upload, [IO.Compression.ZipArchiveMode]::Create)
try { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $msix, (Split-Path $msix -Leaf)) }
finally { $zip.Dispose() }

# The Store package must not carry the GitHub update machinery.
Write-Host "== Check contents" -ForegroundColor Cyan
$problems = New-Object System.Collections.Generic.List[string]
foreach ($pattern in @("Update.exe", "releases.*.json", "RELEASES*", "*.nupkg", "sq.version", "*.pfx", "*.pem")) {
    foreach ($hit in Get-ChildItem $layout -Recurse -File -Filter $pattern -ErrorAction SilentlyContinue) {
        # The update public key is an embedded resource of the app (compiled in), never a loose file.
        $problems.Add("Unexpected file in package: $($hit.FullName.Substring($layout.Length + 1))")
    }
}
$appDll = Join-Path $layout "YrkEasyPdf.dll"
if (Test-Path $appDll) {
    $dllBytes = [IO.File]::ReadAllBytes($appDll)
    $dllText = [Text.Encoding]::ASCII.GetString($dllBytes) + [Text.Encoding]::Unicode.GetString($dllBytes)
    # AssemblyMetadata YrkUpdateUrl must not be emitted; the repository feed address must not be embedded.
    if ($dllText -match 'github\.com/YR-KEN426/YRK-PDF') { $problems.Add("The app assembly contains the GitHub update feed address.") }
}
$check = [IO.Compression.ZipFile]::OpenRead($upload)
try {
    if ($check.Entries.Count -ne 1 -or $check.Entries[0].Name -ne (Split-Path $msix -Leaf)) { $problems.Add("The .msixupload must hold only the .msix.") }
}
finally { $check.Dispose() }
if ($problems.Count) {
    $problems | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    throw "Store package check failed."
}
Write-Host "No Update.exe, feed files or update feed address found." -ForegroundColor Green

Write-Host "== Done" -ForegroundColor Green
Write-Host "Package version: $msixVersion (app shows $version)"
Write-Host "Upload file: $upload"
Write-Host "MSIX (unsigned): $msix"
Write-Host "Submit the .msixupload in Partner Center. Do not sign it; the Store signs it."
Write-Host "WACK (admin PowerShell, run by Ken):"
Write-Host "  & `"C:\Program Files (x86)\Windows Kits\10\App Certification Kit\appcert.exe`" test -appxpackagepath `"$msix`" -reportoutputpath `"$OutDir\wack-report.xml`""
