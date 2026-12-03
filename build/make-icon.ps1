# Makes the YRK PDF program and file icons from build\icon-source.png (1024 px, transparent background).
# The ICOs use DIB frames below 256 px, and the website uses the 128 px program icon.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File build\make-icon.ps1
param(
    [string]$Output = (Join-Path $PSScriptRoot "..\src\Yrk.PdfStudio.App\Assets\app.ico"),
    [string]$WebsiteIcon = (Join-Path $PSScriptRoot "..\docs\release-repo\site-src\img\icon.png"),
    [string]$PreviewDir
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$sourcePath = Join-Path $PSScriptRoot "icon-source.png"
$source = [Windows.Media.Imaging.BitmapDecoder]::Create((New-Object Uri (Resolve-Path $sourcePath).Path), 'PreservePixelFormat', 'OnLoad').Frames[0]

$stride = $source.PixelWidth * 4
$sourcePixels = [byte[]]::new($stride * $source.PixelHeight)
[Windows.Media.Imaging.FormatConvertedBitmap]::new($source, [Windows.Media.PixelFormats]::Bgra32, $null, 0).CopyPixels($sourcePixels, $stride, 0)
$bandSample = [int]($source.PixelWidth * 0.2) * 4 + [int]($source.PixelHeight * 0.86) * $stride
$bandBrush = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(
    $sourcePixels[$bandSample + 2], $sourcePixels[$bandSample + 1], $sourcePixels[$bandSample]))

function New-Visual {
    $visual = New-Object Windows.Media.DrawingVisual
    [Windows.Media.RenderOptions]::SetBitmapScalingMode($visual, [Windows.Media.BitmapScalingMode]::HighQuality)
    return $visual
}

function Rasterize($visual, [int]$size) {
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    return $bitmap
}

function New-AppArtwork {
    # Crop just outside the original Y, including the bottom of its stem.
    $width = 543
    $height = 474
    $pixels = [byte[]]::new($width * $height * 4)
    for ($y = 0; $y -lt $height; $y++) {
        $sourceIndex = ($y + 249) * $stride + 239 * 4
        $index = $y * $width * 4
        for ($x = 0; $x -lt $width; $x++) {
            $green = $sourcePixels[$sourceIndex + 1]
            $red = $sourcePixels[$sourceIndex + 2]
            # Reject nearly neutral paper pixels. Only coverage from the red Y reaches the gradient.
            if ($red - $green -gt 8) {
                $alpha = [Math]::Min(1.0, [Math]::Max(0.0, (247 - $green) / (247 - 69)))
                $brightness = [Math]::Min(1.0, [Math]::Max(0.78, $red / 235))
                $gray = [byte](255 * $brightness * $alpha)
                $pixels[$index] = $gray
                $pixels[$index + 1] = $gray
                $pixels[$index + 2] = $gray
                $pixels[$index + 3] = [byte](255 * $alpha)
            }
            $index += 4
            $sourceIndex += 4
        }
    }
    $mark = [Windows.Media.Imaging.BitmapSource]::Create($width, $height, 96, 96,
        [Windows.Media.PixelFormats]::Pbgra32, $null, $pixels, $width * 4)
    $gradient = [Windows.Media.LinearGradientBrush]::new(
        [Windows.Media.Color]::FromRgb(240, 80, 63), [Windows.Media.Color]::FromRgb(211, 54, 38), 90)
    $markWidth = $width * 256 / $source.PixelWidth * 1.12
    $markHeight = $height * 256 / $source.PixelHeight * 1.12
    $visual = New-Visual
    $dc = $visual.RenderOpen()
    $dc.DrawRoundedRectangle($gradient, $null, [Windows.Rect]::new(16, 16, 224, 224), 52, 52)
    $dc.DrawImage($mark, [Windows.Rect]::new((256 - $markWidth) / 2, (256 - $markHeight) / 2, $markWidth, $markHeight))
    $dc.Close()
    return (Rasterize $visual 256)
}

function New-TealArtwork {
    $pixels = [byte[]]$sourcePixels.Clone()
    $teal = 110, 118, 15 # BGRA channel order
    for ($y = 768; $y -lt $source.PixelHeight; $y++) {
        for ($x = 0; $x -lt $source.PixelWidth; $x++) {
            $index = $y * $stride + $x * 4
            if ($pixels[$index + 3] -eq 0) { continue }
            if ($y -lt 772) {
                # Keep the source's antialiasing at the top edge, between the paper and the band.
                $paper = 767 * $stride + $x * 4
                $coverage = [Math]::Min(1.0, [Math]::Max(0.0,
                    ($sourcePixels[$paper] - $sourcePixels[$index]) / [Math]::Max(1, $sourcePixels[$paper] - $sourcePixels[$bandSample])))
                for ($channel = 0; $channel -lt 3; $channel++) {
                    $pixels[$index + $channel] = [byte][Math]::Min(255, [Math]::Max(0,
                        $sourcePixels[$index + $channel] + $coverage * ($teal[$channel] - $sourcePixels[$bandSample + $channel])))
                }
            } else {
                # The solid band also covers the original PDF lettering, keeping the silhouette alpha.
                $pixels[$index] = $teal[0]
                $pixels[$index + 1] = $teal[1]
                $pixels[$index + 2] = $teal[2]
            }
        }
    }
    return [Windows.Media.Imaging.BitmapSource]::Create($source.PixelWidth, $source.PixelHeight, 96, 96,
        [Windows.Media.PixelFormats]::Bgra32, $null, $pixels, $stride)
}

function New-FileLabel([string]$label) {
    $typeface = [Windows.Media.Typeface]::new([Windows.Media.FontFamily]::new("Segoe UI"),
        [Windows.FontStyles]::Normal, [Windows.FontWeights]::Bold, [Windows.FontStretches]::Normal)
    $text = [Windows.Media.FormattedText]::new($label, [Globalization.CultureInfo]::InvariantCulture,
        [Windows.FlowDirection]::LeftToRight, $typeface, 200, [Windows.Media.Brushes]::White, 1)
    $ink = $text.BuildGeometry([Windows.Point]::new(0, 0))
    $bounds = $ink.Bounds
    $scale = [Math]::Min(144 / $bounds.Height, 620 / $bounds.Width)
    $ink.Transform = [Windows.Media.MatrixTransform]::new($scale, 0, 0, $scale,
        512 - ($bounds.Left + $bounds.Width / 2) * $scale, 950 - $text.Baseline * $scale)
    return $ink
}

$appArtwork = New-AppArtwork
$tealArtwork = New-TealArtwork
$labels = @{ "file-ai" = (New-FileLabel "AI"); "file-dwg" = (New-FileLabel "DWG"); "file-dxf" = (New-FileLabel "DXF") }

function Render([string]$name, [int]$size) {
    if ($name -eq "app" -and $size -eq 256) { return $appArtwork }

    $visual = New-Visual
    $dc = $visual.RenderOpen()
    $artwork = switch ($name) {
        "app" { $appArtwork }
        { $_ -in "file-dwg", "file-dxf" } { $tealArtwork }
        default { $source }
    }
    $dc.DrawImage($artwork, [Windows.Rect]::new(0, 0, $size, $size))
    if ($name -eq "file-ai" -or ($name -eq "file-pdf" -and $size -lt 32)) {
        $dc.DrawRectangle($bandBrush, $null, [Windows.Rect]::new($size * 0.26, $size * 0.78, $size * 0.48, $size * 0.16))
    }
    if ($size -ge 32 -and $labels.ContainsKey($name)) {
        $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 1024, $size / 1024))
        $dc.DrawGeometry([Windows.Media.Brushes]::White, $null, $labels[$name])
        $dc.Pop()
    }
    $dc.Close()
    return (Rasterize $visual $size)
}

function Png($bitmap) {
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    return , $stream.ToArray()
}

function Frame([string]$name, [int]$size) {
    $bitmap = Render $name $size
    if ($size -ge 256) { return , (Png $bitmap) }

    # Smaller sizes as classic 32-bit DIB frames (BITMAPINFOHEADER, bottom-up rows, then a 1-bit AND mask),
    # which every Windows icon reader understands.
    $straight = New-Object Windows.Media.Imaging.FormatConvertedBitmap $bitmap, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
    $pixels = New-Object byte[] ($size * $size * 4)
    $straight.CopyPixels($pixels, $size * 4, 0)
    $maskRow = [int]([Math]::Ceiling($size / 32.0) * 4)
    $dib = New-Object IO.MemoryStream
    $bw = New-Object IO.BinaryWriter $dib
    $bw.Write([uint32]40); $bw.Write([int32]$size); $bw.Write([int32]($size * 2)); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]0); $bw.Write([uint32]($size * $size * 4 + $maskRow * $size)); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $size - 1; $y -ge 0; $y--) { $bw.Write($pixels, $y * $size * 4, $size * 4) }
    $bw.Write((New-Object byte[] ($maskRow * $size)))
    $bw.Flush()
    return , $dib.ToArray()
}

function Write-Icon([string]$name, [string]$path) {
    $sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
    $frames = $sizes | ForEach-Object { , (Frame $name $_) }
    $out = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $out
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($f in $frames) { $w.Write($f) }
    $w.Flush()
    [IO.File]::WriteAllBytes($path, $out.ToArray())
    "Wrote $path ($($out.Length) bytes)"
}

$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$WebsiteIcon = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($WebsiteIcon)
$assets = Split-Path $Output
New-Item -ItemType Directory -Force $assets, (Split-Path $WebsiteIcon) | Out-Null
if ($PreviewDir) {
    $PreviewDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PreviewDir)
    New-Item -ItemType Directory -Force $PreviewDir | Out-Null
}
foreach ($name in "app", "file-pdf", "file-ai", "file-dwg", "file-dxf") {
    $path = if ($name -eq "app") { $Output } else { Join-Path $assets "$name.ico" }
    Write-Icon $name $path
    if ($PreviewDir) {
        foreach ($size in 256, 48, 32, 24, 16) {
            [IO.File]::WriteAllBytes((Join-Path $PreviewDir "$name-$size.png"), (Png (Render $name $size)))
        }
    }
}

[IO.File]::WriteAllBytes($WebsiteIcon, (Png (Render "app" 128)))
"Wrote $WebsiteIcon"
