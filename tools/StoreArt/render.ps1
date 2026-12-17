$ErrorActionPreference = 'Stop'

function Assert-StoreImage {
    param([string]$Path)

    $image = [System.Drawing.Bitmap]::new($Path)
    try {
        if ($image.RawFormat.Guid -ne [System.Drawing.Imaging.ImageFormat]::Png.Guid -or
            $image.Width -ne 1920 -or $image.Height -ne 1080) {
            throw "Expected a 1920x1080 PNG: $Path"
        }

        # Sample the central screenshot area for local detail. A bare backdrop
        # changes gradually, even with the radial highlights and shadows.
        for ($y = 272; $y -lt 808; $y += 16) {
            for ($x = 480; $x -lt 1440; $x += 16) {
                $pixel = $image.GetPixel($x, $y)
                foreach ($neighbor in @($image.GetPixel($x + 8, $y), $image.GetPixel($x, $y + 8))) {
                    if ([Math]::Abs($pixel.R - $neighbor.R) -ge 24 -or
                        [Math]::Abs($pixel.G - $neighbor.G) -ge 24 -or
                        [Math]::Abs($pixel.B - $neighbor.B) -ge 24) {
                        return
                    }
                }
            }
        }

        throw "No screenshot detail found in the center of: $Path"
    }
    finally {
        $image.Dispose()
    }
}

function Invoke-StoreRender {
    param([string[]]$Arguments)

    $startInfo = [Diagnostics.ProcessStartInfo]::new($edge, ($Arguments -join ' '))
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $log = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(30000)) {
            $process.Kill()
            $process.WaitForExit()
            throw 'Edge screenshot timed out.'
        }
        [pscustomobject]@{ ExitCode = $process.ExitCode; Log = $log.GetAwaiter().GetResult() }
    }
    finally {
        $process.Dispose()
    }
}

$workDir = $null
try {
    $edge = @(${env:ProgramFiles(x86)}, $env:ProgramFiles) |
        Where-Object { $_ } |
        ForEach-Object { Join-Path $_ 'Microsoft\Edge\Application\msedge.exe' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if (-not $edge) {
        throw 'Microsoft Edge (msedge.exe) was not found under Program Files.'
    }

    Add-Type -AssemblyName System.Drawing
    $imageDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\docs\store\img'))
    $frameUri = [Uri]::new((Join-Path $PSScriptRoot 'frame.html')).AbsoluteUri
    $heroUri = [Uri]::new((Join-Path $PSScriptRoot 'hero.html')).AbsoluteUri

    $jobs = @(
        foreach ($language in 'th', 'en') {
            $sources = @(Get-ChildItem -LiteralPath (Join-Path $imageDir $language) -File -Filter '*.png' |
                Sort-Object Name)
            $expectedCount = @{ th = 8; en = 7 }[$language]
            if ($sources.Count -ne $expectedCount) {
                throw "Expected $expectedCount source images for $language, found $($sources.Count)."
            }

            foreach ($source in $sources) {
                $theme = if ($source.Name -eq '8-home-dark.png') { 'dark' } else { 'light' }
                $imageUri = [Uri]::new($source.FullName).AbsoluteUri
                $queryImage = [Uri]::EscapeDataString($imageUri)
                [pscustomobject]@{
                    Url = "${frameUri}?img=$queryImage&theme=$theme"
                    Output = "framed\$language\$($source.Name)"
                }
            }
        }

        [pscustomobject]@{ Url = $heroUri; Output = 'hero-1920.png' }
    )

    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    $tempPath = Join-Path $tempRoot ('YrkStoreArt-' + [Guid]::NewGuid().ToString('N'))
    $workDir = New-Item -ItemType Directory -Path $tempPath
    $profile = Join-Path $workDir.FullName 'edge-profile'
    $edgeOptions = @(
        '--headless=new'
        '--disable-gpu'
        '--no-first-run'
        '--disable-background-networking'
        '--disable-extensions'
        '--hide-scrollbars'
        '--force-device-scale-factor=1'
        '--window-size=1920,1080'
        '--allow-file-access-from-files'
        '--virtual-time-budget=3000'
        '--enable-logging=stderr'
        "--user-data-dir=`"$profile`""
    )

    for ($i = 0; $i -lt $jobs.Count; $i++) {
        $job = $jobs[$i]
        $staged = Join-Path $workDir.FullName "$i.png"
        $edgeArguments = $edgeOptions + @("--screenshot=`"$staged`"", "`"$($job.Url)`"")
        $result = Invoke-StoreRender $edgeArguments
        if ($i -eq 0 -and $result.Log.Contains("GPU process isn't usable")) {
            # A restricted Windows host can prevent Edge from starting its
            # sandboxed subprocesses. Retry only the local render in that case.
            Write-Host 'Retrying local Edge rendering with --no-sandbox after a GPU process failure.'
            $edgeOptions += '--no-sandbox'
            $result = Invoke-StoreRender ($edgeArguments + '--no-sandbox')
        }
        if ($result.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $staged -PathType Leaf)) {
            $result.Log -split '\r?\n' | Select-Object -Last 10 |
                ForEach-Object { [Console]::Error.WriteLine($_) }
            throw "Edge failed to render $($job.Output) (exit $($result.ExitCode))."
        }
        Assert-StoreImage $staged
    }

    for ($i = 0; $i -lt $jobs.Count; $i++) {
        $relativePath = $jobs[$i].Output
        $output = Join-Path $imageDir $relativePath
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
        Copy-Item -LiteralPath (Join-Path $workDir.FullName "$i.png") -Destination $output -Force
        Write-Host "docs\store\img\$relativePath"
    }
    Write-Host "Created and verified $($jobs.Count) PNG files (1920x1080)."
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
finally {
    if ($workDir) {
        # The generated directory is a direct child of the resolved temp root.
        $resolvedWorkDir = (Resolve-Path -LiteralPath $workDir.FullName).ProviderPath
        if ($resolvedWorkDir -eq $tempPath -and
            [IO.Path]::GetDirectoryName($resolvedWorkDir) -eq $tempRoot.TrimEnd('\')) {
            Remove-Item -LiteralPath $resolvedWorkDir -Recurse -Force
        }
    }
}
