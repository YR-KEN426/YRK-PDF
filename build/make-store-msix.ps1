# Builds the unsigned Microsoft Store upload with the Partner Center identity.
#   powershell -File build\make-store-msix.ps1 [-SkipPack] [-PackageVersion 1.2.7.0] [-TestSign]
# -TestSign builds only YrkPdf-Store-TESTSIGNED.msix for VM testing. The private key stays in Cert:\CurrentUser\My.
# The script exports the public .cer to %LOCALAPPDATA%\YRK-test-cert. Copy it and the test MSIX to the VM.
# In the VM, run from that folder in admin PowerShell:
#   Import-Certificate -FilePath .\YrkPdf-Store-TESTSIGNED.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
#   Add-AppxPackage -Path .\YrkPdf-Store-TESTSIGNED.msix
param(
    [string]$OutDir = (Join-Path $PSScriptRoot "..\msix-store"),
    [string]$SdkBin,
    [string]$PackageVersion,
    [switch]$SkipPack,
    [switch]$TestSign
)
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $root
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $env:Path = "C:\Program Files\dotnet;" + $env:Path }
$OutDir = [IO.Path]::GetFullPath($OutDir)
$layout = Join-Path $OutDir "layout"
$msixName = if ($TestSign) { "YrkPdf-Store-TESTSIGNED.msix" } else { "YrkPdf-Store.msix" }
$msix = Join-Path $OutDir $msixName
$upload = Join-Path $OutDir "YrkPdf-Store.msixupload"

$feedPath = "YR-KEN426/yrk-easy-pdf-release"
$feedMarkers = @(
    $feedPath
    [Text.Encoding]::ASCII.GetString([Text.Encoding]::Unicode.GetBytes($feedPath))
    [Text.Encoding]::ASCII.GetString([Text.Encoding]::BigEndianUnicode.GetBytes($feedPath))
)

function Assert-StoreFiles($Files, [scriptblock]$OpenFile) {
    foreach ($file in $Files) {
        if ($file.Name -match '^(Velopack\.dll|Update\.exe|Squirrel\.exe|releases\..*\.json|RELEASES.*|sq\.version|.*\.(nupkg|pfx|pem))$') {
            throw "Store package check failed. Unexpected file: $($file.FullName)"
        }
        if ($file.Name -notmatch '\.(dll|exe|json)$') { continue }

        # Read bytes as ASCII with BOM detection off to match UTF-16 markers at any byte offset.
        $stream = & $OpenFile $file
        try {
            $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::ASCII, $false)
            try { $contents = $reader.ReadToEnd() }
            finally { $reader.Dispose() }
        }
        finally { $stream.Dispose() }

        foreach ($marker in $feedMarkers) {
            if ($contents.IndexOf($marker, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                throw "Store package check failed. The GitHub update feed address was found in $($file.FullName)."
            }
        }
    }
}

function Assert-StoreMsix([string]$Path) {
    $package = [IO.Compression.ZipFile]::OpenRead($Path)
    try { Assert-StoreFiles $package.Entries { param($entry) $entry.Open() } }
    finally { $package.Dispose() }
}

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
                (-not $TestSign -or (Test-Path (Join-Path $_.FullName "x64\signtool.exe")))
            } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 |
                ForEach-Object { Join-Path $_.FullName "x64" }
        }
    }
    if (-not $SdkBin -or -not (Test-Path (Join-Path $SdkBin "makeappx.exe"))) {
        throw "Windows SDK makeappx.exe not found. Install the Windows SDK or supply -SdkBin. Use -SkipPack for layout only."
    }
    if ($TestSign -and -not (Test-Path (Join-Path $SdkBin "signtool.exe"))) {
        throw "-TestSign requires Windows SDK signtool.exe. Install the Windows SDK or supply -SdkBin."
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
# The manifest file-type logos must be PNG (MSIX schema rejects .ico); copy them into the package.
$typeAssets = Join-Path $layout "Assets"
New-Item $typeAssets -ItemType Directory -Force | Out-Null
foreach ($logo in @("file-pdf.png", "file-ai.png", "file-dwg.png", "file-dxf.png")) {
    $logoSource = Join-Path $PSScriptRoot "msix\FileTypeLogos\$logo"
    if (-not (Test-Path -LiteralPath $logoSource -PathType Leaf)) { throw "Missing file association logo: $logoSource" }
    Copy-Item -LiteralPath $logoSource -Destination (Join-Path $typeAssets $logo) -Force
}
& (Join-Path $PSScriptRoot "check-vcruntime.ps1") -Dir $layout

$manifestPath = Join-Path $layout "AppxManifest.xml"
$template = Get-Content (Join-Path $PSScriptRoot "msix\AppxManifest.store.xml") -Raw
$template.Replace('{{VERSION}}', $msixVersion) | Set-Content $manifestPath -Encoding UTF8
$manifest = New-Object System.Xml.XmlDocument
$manifest.Load($manifestPath)
$ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
$ns.AddNamespace("m", "http://schemas.microsoft.com/appx/manifest/foundation/windows10")
$identity = $manifest.SelectSingleNode("/m:Package/m:Identity", $ns)
$publisher = $identity.GetAttribute("Publisher")
$display = $manifest.SelectSingleNode("/m:Package/m:Properties/m:PublisherDisplayName", $ns).InnerText
if ($identity.GetAttribute("Name") -cne "YannakornRujikornsupavit.YRKPDF" -or
    $publisher -cne "CN=9957B0BE-F6D1-4B7B-985B-38C01D112BD6" -or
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
Write-Host "== Check layout for update files and feed address" -ForegroundColor Cyan
Assert-StoreFiles (Get-ChildItem -LiteralPath $layout -Recurse -File -Force) { param($file) $file.OpenRead() }
if ($SkipPack) {
    Write-Host "== Layout check passed. Rerun without -SkipPack to create a package." -ForegroundColor Green
    return
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Publish the deliverables only after checking the artifacts produced by this run.
$staging = Join-Path $OutDir (".pack-" + [Guid]::NewGuid().ToString("N"))
$pendingMsix = Join-Path $staging $msixName
$pendingUpload = Join-Path $staging (Split-Path $upload -Leaf)
$unpackedMsix = Join-Path $staging "from-upload.msix"
New-Item -Path $staging -ItemType Directory | Out-Null
try {
    Write-Host "== Pack MSIX" -ForegroundColor Cyan
    & (Join-Path $SdkBin "makeappx.exe") pack /d $layout /p $pendingMsix /o
    if ($LASTEXITCODE) { throw "MSIX packing failed (exit code $LASTEXITCODE)." }

    if ($TestSign) {
        $friendlyName = "YRK PDF Store VM Test"
        $now = Get-Date
        $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object {
            $_.Subject -ceq $publisher -and $_.Issuer -ceq $publisher -and
            $_.FriendlyName -eq $friendlyName -and $_.HasPrivateKey -and $_.NotBefore -le $now -and $_.NotAfter -gt $now
        } | Sort-Object NotAfter -Descending | Select-Object -First 1
        if (-not $cert) {
            $cert = New-SelfSignedCertificate -Type Custom -Subject $publisher -FriendlyName $friendlyName `
                -KeyUsage DigitalSignature -KeyExportPolicy NonExportable `
                -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
                -CertStoreLocation Cert:\CurrentUser\My -NotAfter $now.AddYears(1)
        }
        & (Join-Path $SdkBin "signtool.exe") sign /fd SHA256 /s My /sha1 $cert.Thumbprint $pendingMsix
        if ($LASTEXITCODE) { throw "MSIX test signing failed (exit code $LASTEXITCODE)." }
        Assert-StoreMsix $pendingMsix

        $certDir = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) "YRK-test-cert"
        $cer = Join-Path $certDir "YrkPdf-Store-TESTSIGNED.cer"
        New-Item -Path $certDir -ItemType Directory -Force | Out-Null
        Export-Certificate -Cert $cert -FilePath $cer -Force | Out-Null
    }
    else {
        # .msixupload is a ZIP containing the unsigned MSIX. Compress-Archive rejects the extension.
        $zip = [IO.Compression.ZipFile]::Open($pendingUpload, [IO.Compression.ZipArchiveMode]::Create)
        try { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $pendingMsix, $msixName) }
        finally { $zip.Dispose() }

        Write-Host "== Check the MSIX inside the upload" -ForegroundColor Cyan
        $zip = [IO.Compression.ZipFile]::OpenRead($pendingUpload)
        try {
            if ($zip.Entries.Count -ne 1 -or $zip.Entries[0].FullName -cne $msixName) {
                throw "Store package check failed. The .msixupload must contain only $msixName."
            }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.Entries[0], $unpackedMsix)
        }
        finally { $zip.Dispose() }
        Assert-StoreMsix $unpackedMsix
    }

    Move-Item -LiteralPath $pendingMsix -Destination $msix -Force
    if (-not $TestSign) { Move-Item -LiteralPath $pendingUpload -Destination $upload -Force }
}
finally {
    foreach ($path in @($pendingMsix, $pendingUpload, $unpackedMsix)) { [IO.File]::Delete($path) }
    [IO.Directory]::Delete($staging)
}
Write-Host "Package check passed. No GitHub updater files or feed address found." -ForegroundColor Green

Write-Host "== Done" -ForegroundColor Green
Write-Host "Package version: $msixVersion (app shows $version)"
if ($TestSign) {
    Write-Host "VM test MSIX: $msix"
    Write-Host "Public certificate exported to: $cer"
    Write-Host "Copy both files to the VM and run from that folder in admin PowerShell:"
    Write-Host '  Import-Certificate -FilePath .\YrkPdf-Store-TESTSIGNED.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople'
    Write-Host '  Add-AppxPackage -Path .\YrkPdf-Store-TESTSIGNED.msix'
    return
}
Write-Host "Upload file: $upload"
Write-Host "MSIX (unsigned): $msix"
Write-Host "Submit the .msixupload in Partner Center. Do not sign it; the Store signs it."
Write-Host "WACK (admin PowerShell, run by Ken):"
Write-Host "  & `"C:\Program Files (x86)\Windows Kits\10\App Certification Kit\appcert.exe`" test -appxpackagepath `"$msix`" -reportoutputpath `"$OutDir\wack-report.xml`""
