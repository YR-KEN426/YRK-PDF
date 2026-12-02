function Get-ReleaseFileSet {
    param([string]$ReleaseDir, [string]$Version)

    if (-not (Test-Path -LiteralPath $ReleaseDir -PathType Container)) {
        throw "Release directory not found: $ReleaseDir"
    }

    $prefix = "YRK.EasyPdf-$Version"
    $required = @("$prefix-full.nupkg", "$prefix.sig", "$prefix.content.sig")
    $packages = $required + "$prefix-delta.nupkg"
    $installerPrefix = [regex]::Escape($prefix)
    $setupPattern = "\A(?:YRK\.EasyPdf-win|$installerPrefix(?:-win)?)-Setup\.exe\z"
    $portablePattern = "\A(?:YRK\.EasyPdf-win|$installerPrefix(?:-win)?)-Portable\.zip\z"
    $files = @(Get-ChildItem -LiteralPath $ReleaseDir -File -Force -ErrorAction Stop)
    $names = @($files.Name)
    $missing = @($required | Where-Object { $_ -notin $names })
    if (-not ($names -match $setupPattern)) { $missing += 'YRK.EasyPdf-win-Setup.exe' }

    $indexes = @($names -match '\Areleases\.[a-z0-9_.-]+\.json\z')
    $assetLists = @($names -match '\Aassets\.[a-z0-9_.-]+\.json\z')
    if (-not $indexes) { $missing += 'releases.*.json' }
    if (-not $assetLists) { $missing += 'assets.*.json' }
    foreach ($index in $indexes) {
        $expected = $index -replace '\Areleases\.', 'assets.'
        if ($expected -notin $names) { $missing += $expected }
    }
    foreach ($assetList in $assetLists) {
        $expected = $assetList -replace '\Aassets\.', 'releases.'
        if ($expected -notin $names) { $missing += $expected }
    }
    if ($missing) { throw "Missing release files for ${Version}: $($missing -join ', ')" }

    $files | Where-Object {
        $_.Name -in ($packages + $indexes + $assetLists + 'RELEASES') -or
        $_.Name -match $setupPattern -or $_.Name -match $portablePattern
    } | Sort-Object Name
}

function Read-ReleaseManifest {
    param([string]$ReleaseDir, [string]$Version)

    $path = Join-Path $ReleaseDir "release-manifest-$Version.json"
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Release manifest not found: $path. Run -Action Snapshot after building and before testing the feed."
    }

    $manifest = Get-Content -LiteralPath $path -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
    if ($manifest.Version -cne $Version -or -not $manifest.CreatedUtc -or -not $manifest.Files) {
        throw "Invalid release manifest for ${Version}: $path"
    }

    $seen = @{}
    foreach ($entry in $manifest.Files) {
        $name = [string]$entry.Name
        if ($name -notmatch '\A[a-z0-9_][a-z0-9_.+\-]*[a-z0-9_]\z' -or $seen.ContainsKey($name) -or
            $entry.Size -isnot [ValueType] -or [string]$entry.Size -notmatch '\A[0-9]+\z' -or
            $entry.Sha256 -notmatch '\A[0-9a-f]{64}\z') {
            throw "Invalid or duplicate manifest entry: '$name' in $path"
        }
        $seen[$name] = $true
    }
    return $manifest
}

function Compare-ReleaseManifestFiles {
    param([object[]]$Files, $Manifest)

    $actual = @{}
    foreach ($file in $Files) { $actual.Add($file.Name, $file) }
    $problems = foreach ($entry in $Manifest.Files) {
        $file = $actual[$entry.Name]
        if (-not $file) { "missing: $($entry.Name)" }
        else {
            $actual.Remove($entry.Name)
            if ($file.Name -cne $entry.Name) { "name mismatch: $($entry.Name) != $($file.Name)" }
            elseif ($file.Length -ne $entry.Size) { "size mismatch: $($entry.Name)" }
            elseif ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256 -ErrorAction Stop).Hash -ne $entry.Sha256) {
                "SHA-256 mismatch: $($entry.Name)"
            }
        }
    }
    $problems = @($problems | Where-Object { $_ }) + @($actual.Keys | Sort-Object | ForEach-Object { "unexpected: $_" })
    if ($problems.Count) { throw "Release manifest check failed: $($problems -join ', ')" }
}

function New-ReleaseManifest {
    param([string]$ReleaseDir, [string]$Version, [switch]$DryRun)

    $ReleaseDir = (Resolve-Path -LiteralPath $ReleaseDir -ErrorAction Stop).ProviderPath
    $path = Join-Path $ReleaseDir "release-manifest-$Version.json"
    if (Test-Path -LiteralPath $path) {
        try {
            $manifest = Read-ReleaseManifest -ReleaseDir $ReleaseDir -Version $Version
            $files = @(Get-ReleaseFileSet -ReleaseDir $ReleaseDir -Version $Version)
            Compare-ReleaseManifestFiles -Files $files -Manifest $manifest
        }
        catch {
            throw "Existing snapshot was kept at '$path'. Archive it before taking a new snapshot and retesting the feed. $($_.Exception.Message)"
        }
        return $manifest
    }

    $entries = foreach ($file in (Get-ReleaseFileSet -ReleaseDir $ReleaseDir -Version $Version)) {
        [pscustomobject]@{
            Name = $file.Name
            Size = $file.Length
            Sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
        }
    }
    $manifest = [pscustomobject]@{
        Version = $Version
        CreatedUtc = [DateTime]::UtcNow.ToString('o')
        Files = @($entries)
    }
    if (-not $DryRun) {
        $bytes = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Depth 4) + [Environment]::NewLine)
        $temporaryPath = "$path.$([guid]::NewGuid().ToString('N')).tmp"
        try {
            [IO.File]::WriteAllBytes($temporaryPath, $bytes)
            # The final name appears only after a complete write. Move fails if another snapshot won the race.
            [IO.File]::Move($temporaryPath, $path)
        }
        finally { [IO.File]::Delete($temporaryPath) }
    }
    return $manifest
}

function Test-ReleaseManifest {
    param([string]$ReleaseDir, $Manifest)

    $files = @(Get-ChildItem -LiteralPath $ReleaseDir -File -Force -ErrorAction Stop)
    Compare-ReleaseManifestFiles -Files $files -Manifest $Manifest
}

function Test-ReleaseSignatures {
    param([string]$ReleaseDir, [string]$Version)

    $id = 'YRK.EasyPdf'
    $directory = (Resolve-Path -LiteralPath $ReleaseDir -ErrorAction Stop).ProviderPath
    $package = Join-Path $directory "$id-$Version-full.nupkg"
    $sig = Join-Path $directory "$id-$Version.sig"
    $contentSig = Join-Path $directory "$id-$Version.content.sig"
    $root = Split-Path -Parent $PSScriptRoot
    Push-Location -LiteralPath $root
    $telemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
    $workloadUpdates = $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE
    try {
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
        dotnet run --project build\UpdateSigner -c Release --no-build --no-restore -- verify `
            --package $package --id $id --version $Version --sig $sig --content-sig $contentSig | Out-Host
        $code = $LASTEXITCODE
    }
    finally {
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = $telemetry
        $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = $workloadUpdates
        Pop-Location
    }
    if ($code -isnot [int] -or $code -ne 0) { throw "Signature verification failed for $id $Version (exit code: $code)." }
}

function Invoke-ReleaseVpk {
    param([string[]]$Arguments)

    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    # Apply Windows argument quoting for paths containing spaces, quotes, or trailing backslashes.
    $start.Arguments = ($Arguments | ForEach-Object { '"' + ($_ -creplace '(\\*)"', '$1$1\"' -creplace '(\\+)$', '$1$1') + '"' }) -join ' '
    $start.WorkingDirectory = $PWD.ProviderPath
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.CreateNoWindow = $true

    $previousToken = $env:VPK_TOKEN
    try {
        $env:VPK_TOKEN = $env:GITHUB_TOKEN
        $process = [Diagnostics.Process]::Start($start)
        try {
            # Drain both streams at the process boundary so token-bearing output never enters PowerShell.
            $stdout = $process.StandardOutput.BaseStream.CopyToAsync([IO.Stream]::Null)
            $stderr = $process.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
            $process.WaitForExit()
            [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($stdout, $stderr))
            return $process.ExitCode
        }
        finally { $process.Dispose() }
    }
    finally { $env:VPK_TOKEN = $previousToken }
}

function Assert-ReleaseAssetsMatch {
    param($Verified, $Current)

    $verifiedAssets = @($Verified.Assets | Sort-Object id | Select-Object id, name, digest)
    $currentAssets = @($Current.Assets | Sort-Object id | Select-Object id, name, digest)
    if ($Current.Id -ne $Verified.Id -or (ConvertTo-Json -InputObject $currentAssets -Compress) -cne
        (ConvertTo-Json -InputObject $verifiedAssets -Compress)) {
        throw 'The release assets changed after verification.'
    }
}

function New-ReleaseTempDirectory {
    $path = Join-Path ([IO.Path]::GetTempPath()) "yrk-release-draft-$([guid]::NewGuid().ToString('N'))"
    (New-Item -ItemType Directory -Path $path -ErrorAction Stop).FullName
}

function Remove-ReleaseTempDirectory {
    param([string]$Path)

    $resolved = (Resolve-Path -LiteralPath $Path -ErrorAction Stop).ProviderPath
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
    if ((Split-Path -Parent $resolved).TrimEnd('\', '/') -ne $temp -or
        (Split-Path -Leaf $resolved) -notmatch '\Ayrk-release-draft-[0-9a-f]{32}\z') {
        throw "Unexpected release temporary directory: $resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction Stop
}

function Protect-ReleaseError {
    param([string]$Message)

    if ($env:GITHUB_TOKEN) { return $Message.Replace($env:GITHUB_TOKEN, '[REDACTED]') }
    return $Message
}

function Invoke-ReleaseGitHubApi {
    param([string]$Uri, [hashtable]$Request = @{}, [string]$OutFile)

    if (-not $env:GITHUB_TOKEN) { throw 'Set GITHUB_TOKEN to a token with access to the release repository.' }
    $ProgressPreference = 'SilentlyContinue'
    $headers = @{
        Authorization = "Bearer $env:GITHUB_TOKEN"
        Accept = 'application/vnd.github+json'
        'X-GitHub-Api-Version' = '2022-11-28'
    }
    $protocol = [Net.ServicePointManager]::SecurityProtocol
    try {
        [Net.ServicePointManager]::SecurityProtocol = $protocol -bor [Net.SecurityProtocolType]::Tls12
        if ($OutFile) {
            $headers.Accept = 'application/octet-stream'
            Invoke-WebRequest -Uri $Uri -Headers $headers -OutFile $OutFile -UseBasicParsing -ErrorAction Stop
        }
        else {
            Invoke-RestMethod -Uri $Uri -Headers $headers -UseBasicParsing -ErrorAction Stop @Request
        }
    }
    catch { throw (Protect-ReleaseError "GitHub request failed for ${Uri}: $($_.Exception.Message)") }
    finally { [Net.ServicePointManager]::SecurityProtocol = $protocol }
}

function Get-ReleaseGitHubPages {
    param([string]$Uri)

    $page = 1
    do {
        # Windows PowerShell returns the JSON array as a single pipeline object.
        $items = Invoke-ReleaseGitHubApi -Uri "${Uri}?per_page=100&page=$page"
        foreach ($item in $items) { $item }
        $page++
    } while ($items.Count -eq 100)
}

function Get-DraftAssets {
    param([string]$GitHubRepo, [string]$Version)

    $api = "https://api.github.com/repos/$GitHubRepo/releases"
    $name = "YRK PDF $Version"
    $releases = @(Get-ReleaseGitHubPages -Uri $api | Where-Object { $_.draft -and $_.name -ceq $name })
    if ($releases.Count -ne 1) { throw "Expected one draft named '$name', found $($releases.Count)." }
    $release = $releases[0]
    if ($release.tag_name -cne "v$Version" -or [long]$release.id -le 0) {
        throw "Draft '$name' must have tag 'v$Version' and a valid release ID."
    }
    return [pscustomobject]@{
        Id = [long]$release.id
        Assets = @(Get-ReleaseGitHubPages -Uri "$api/$($release.id)/assets")
    }
}

function Save-DraftAssets {
    param([string]$GitHubRepo, [object[]]$Assets)

    $directory = New-ReleaseTempDirectory
    try {
        $seen = @{}
        $invalidNameChars = [IO.Path]::GetInvalidFileNameChars()
        foreach ($asset in $Assets) {
            $name = [string]$asset.name
            if (-not $name -or $name.IndexOfAny($invalidNameChars) -ge 0 -or $name -match '[. ]\z' -or
                $name -match '\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)' -or
                $seen.ContainsKey($name) -or [long]$asset.id -le 0) {
                throw "Unsafe or duplicate draft asset: '$name'."
            }
            $seen[$name] = $true
            $uri = "https://api.github.com/repos/$GitHubRepo/releases/assets/$([long]$asset.id)"
            Invoke-ReleaseGitHubApi -Uri $uri -OutFile (Join-Path $directory $name) | Out-Null
        }
        return $directory
    }
    catch {
        Remove-ReleaseTempDirectory -Path $directory
        throw
    }
}
