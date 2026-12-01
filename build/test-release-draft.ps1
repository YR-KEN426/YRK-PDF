$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release-draft-lib.ps1')

function Invoke-TestCase {
    param([string]$Description, [scriptblock]$Test)

    try {
        & $Test
        $script:passed++
        Write-Host "PASS $Description"
    }
    catch {
        $script:failed++
        Write-Host "FAIL ${Description}: $($_.Exception.Message)" -ForegroundColor Red
    }
}

function Assert-Throws {
    param([scriptblock]$Test, [string]$Expected)

    try { & $Test | Out-Null }
    catch {
        if ($_.Exception.Message.Contains($Expected)) { return }
        throw "Expected '$Expected' in error, got '$($_.Exception.Message)'."
    }
    throw "Expected an error containing '$Expected'."
}

function Invoke-RestMethod { throw 'Unexpected REST request in offline test.' }
function Invoke-WebRequest { throw 'Unexpected web request in offline test.' }
function dotnet { throw 'Unexpected dotnet invocation in offline test.' }
function Read-Host { throw 'Unexpected confirmation in offline test.' }

$passed = 0
$failed = 0
$version = '9.9.9'
$prefix = "YRK.EasyPdf-$version"
$full = "$prefix-full.nupkg"
$required = @($full, "$prefix.sig", "$prefix.content.sig", 'YRK.EasyPdf-win-Setup.exe', 'releases.win.json', 'assets.win.json')
$optional = @("$prefix-delta.nupkg", 'YRK.EasyPdf-win-Portable.zip', 'RELEASES')
$expectedFiles = $required + $optional
$priorFiles = @('YRK.EasyPdf-9.9.8-full.nupkg', 'YRK.EasyPdf-9.9.8.sig', 'YRK.EasyPdf-9.9.8.content.sig',
    'YRK.EasyPdf-9.9.90-delta.nupkg', 'YRK.EasyPdf-9.9.90-Setup.exe', 'YRK.EasyPdf-9.9.9-rc.1-full.nupkg',
    'OtherApp-9.9.9-full.nupkg', 'release-manifest-9.9.8.json')
$verifier = {
    param($package, $id, $ver, $sig, $contentSig)

    $existingPaths = @(Test-Path -LiteralPath $package, $sig, $contentSig -PathType Leaf | Where-Object { $_ })
    if ($id -cne 'YRK.EasyPdf' -or $ver -cne '9.9.9' -or
        (Split-Path -Leaf $package) -cne 'YRK.EasyPdf-9.9.9-full.nupkg' -or
        (Split-Path -Leaf $sig) -cne 'YRK.EasyPdf-9.9.9.sig' -or
        (Split-Path -Leaf $contentSig) -cne 'YRK.EasyPdf-9.9.9.content.sig' -or
        $existingPaths.Count -ne 3) {
        return 5
    }
    return 0
}

$root = New-ReleaseTempDirectory
$oldToken = $env:GITHUB_TOKEN
try {
    $source = (New-Item -ItemType Directory -Path (Join-Path $root 'local release')).FullName
    $download = (New-Item -ItemType Directory -Path (Join-Path $root 'download')).FullName
    $dryRunSource = (New-Item -ItemType Directory -Path (Join-Path $root 'dry run')).FullName
    foreach ($name in $expectedFiles + $priorFiles) {
        [IO.File]::WriteAllBytes((Join-Path $source $name), [byte[]]@(1, 2, 3, 4))
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination $dryRunSource
    }
    foreach ($name in $expectedFiles) {
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination $download
    }

    Invoke-TestCase 'Find exactly the current release files' {
        $files = @(Get-ReleaseFileSet -ReleaseDir $source -Version $version)
        if (Compare-Object ($expectedFiles | Sort-Object) @($files.Name)) { throw 'Incorrect release file set.' }
    }

    foreach ($name in $required) {
        Invoke-TestCase "Require $name" {
            $path = Join-Path $source $name
            $saved = Join-Path $root $name
            Move-Item -LiteralPath $path -Destination $saved
            try { Assert-Throws { Get-ReleaseFileSet -ReleaseDir $source -Version $version } $name }
            finally { Move-Item -LiteralPath $saved -Destination $path }
        }
    }

    Invoke-TestCase 'Allow optional release files to be absent' {
        foreach ($name in $optional) { Move-Item -LiteralPath (Join-Path $source $name) -Destination $root }
        try {
            $files = @(Get-ReleaseFileSet -ReleaseDir $source -Version $version)
            if (Compare-Object ($required | Sort-Object) @($files.Name)) { throw 'Incorrect required file set.' }
        }
        finally {
            foreach ($name in $optional) { Move-Item -LiteralPath (Join-Path $root $name) -Destination $source }
        }
    }

    Invoke-TestCase 'Write and read a manifest with the original SHA-256 and size' {
        $written = New-ReleaseManifest -ReleaseDir $source -Version $version
        $script:manifest = Read-ReleaseManifest -ReleaseDir $source -Version $version
        $expectedHash = (Get-FileHash -LiteralPath (Join-Path $source $full) -Algorithm SHA256).Hash
        $entry = $manifest.Files | Where-Object Name -eq $full
        if (($written | ConvertTo-Json -Depth 4) -cne ($manifest | ConvertTo-Json -Depth 4) -or
            $manifest.Version -ne $version -or $manifest.Files.Count -ne $expectedFiles.Count -or
            $entry.Size -ne 4 -or $entry.Sha256 -cne $expectedHash -or -not $manifest.CreatedUtc) {
            throw 'Manifest metadata did not round-trip.'
        }
    }

    Invoke-TestCase 'Accept a matching downloaded folder' {
        Test-ReleaseManifest -ReleaseDir $download -Manifest $manifest
    }

    Invoke-TestCase 'Reject a one-byte change with the same size' {
        $path = Join-Path $download $full
        try {
            [IO.File]::WriteAllBytes($path, [byte[]]@(1, 2, 3, 5))
            Assert-Throws { Test-ReleaseManifest -ReleaseDir $download -Manifest $manifest } "SHA-256 mismatch: $full"
        }
        finally { Copy-Item -LiteralPath (Join-Path $source $full) -Destination $path -Force }
    }

    Invoke-TestCase 'Reject a changed file size' {
        $path = Join-Path $download $full
        try {
            [IO.File]::WriteAllBytes($path, [byte[]]@(1, 2, 3))
            Assert-Throws { Test-ReleaseManifest -ReleaseDir $download -Manifest $manifest } "size mismatch: $full"
        }
        finally { Copy-Item -LiteralPath (Join-Path $source $full) -Destination $path -Force }
    }

    Invoke-TestCase 'Reject a missing downloaded file' {
        $path = Join-Path $download $full
        try {
            Remove-Item -LiteralPath $path
            Assert-Throws { Test-ReleaseManifest -ReleaseDir $download -Manifest $manifest } "missing: $full"
        }
        finally { Copy-Item -LiteralPath (Join-Path $source $full) -Destination $path }
    }

    Invoke-TestCase 'Reject an extra downloaded file' {
        $path = Join-Path $download 'extra.txt'
        try {
            Set-Content -LiteralPath $path -Value 'extra'
            Assert-Throws { Test-ReleaseManifest -ReleaseDir $download -Manifest $manifest } 'unexpected: extra.txt'
        }
        finally { Remove-Item -LiteralPath $path }
    }

    Invoke-TestCase 'Keep the existing manifest when a source file changes' {
        $manifestPath = Join-Path $source "release-manifest-$version.json"
        $before = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash
        $path = Join-Path $source $full
        try {
            [IO.File]::WriteAllBytes($path, [byte[]]@(4, 3, 2, 1))
            Assert-Throws { New-ReleaseManifest -ReleaseDir $source -Version $version } "SHA-256 mismatch: $full"
        }
        finally { Copy-Item -LiteralPath (Join-Path $download $full) -Destination $path -Force }
        if ((Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash -ne $before) { throw 'Manifest changed.' }
        New-ReleaseManifest -ReleaseDir $source -Version $version | Out-Null
    }

    Invoke-TestCase 'Accept a successful signature verifier' {
        Test-ReleaseSignatures -ReleaseDir $source -Version $version -SignatureVerifier $verifier
    }

    Invoke-TestCase 'Reject a failed signature verifier' {
        Assert-Throws { Test-ReleaseSignatures -ReleaseDir $source -Version $version -SignatureVerifier { 7 } } 'exit code: 7'
    }

    Remove-Item Env:\GITHUB_TOKEN -ErrorAction SilentlyContinue
    $entryPoint = Join-Path $PSScriptRoot 'release-draft.ps1'
    Invoke-TestCase 'Upload dry run hashes the current files without a token or network calls' {
        $output = & $entryPoint -GitHubRepo 'test-owner/test-feed' -Version $version -Action Upload -DryRun `
            -ReleaseDir $dryRunSource -SignatureVerifier $verifier 6>&1 | Out-String
        $dryManifest = Read-ReleaseManifest -ReleaseDir $dryRunSource -Version $version
        if ($dryManifest.Files.Count -ne $expectedFiles.Count -or $output -notmatch 'Dry run: upload') {
            throw 'Dry run did not report the current file set.'
        }
        foreach ($entry in $dryManifest.Files) {
            if (-not $output.Contains("$($entry.Sha256)  $($entry.Name)")) { throw "Missing hash for $($entry.Name)." }
        }
    }

    foreach ($action in 'VerifyDraft', 'Open') {
        Invoke-TestCase "$action dry run needs no manifest, token, network or confirmation" {
            $output = & $entryPoint -GitHubRepo 'test-owner/test-feed' -Version $version -Action $action -DryRun `
                -ReleaseDir (Join-Path $root 'absent') 6>&1 | Out-String
            if ($output -notmatch 'Dry run: download' -or ($action -eq 'Open' -and $output -notmatch 'PUBLISH 9\.9\.9')) {
                throw 'Dry run did not describe the action.'
            }
        }
    }

    Invoke-TestCase 'Mock upload verifies the exact draft and leaves publishing to Open' {
        $mockSource = (New-Item -ItemType Directory -Path (Join-Path $root 'mock upload')).FullName
        foreach ($name in $expectedFiles | Where-Object { $_ -ne 'RELEASES' }) {
            Copy-Item -LiteralPath (Join-Path $source $name) -Destination $mockSource
        }
        $binaries = @($expectedFiles -match '(?:\.nupkg|-Setup\.exe|-Portable\.zip)\z')
        $buildAssets = @($binaries | ForEach-Object { @{ RelativeFileName = $_ } })
        Set-Content -LiteralPath (Join-Path $mockSource 'assets.win.json') -Value (ConvertTo-Json -InputObject $buildAssets) -Encoding UTF8

        $mock = @{ Release = $null; Assets = @{}; NextId = 90; Downloads = 0; Uploads = 0; Confirmations = 0; DownloadDir = $null }
        function Add-MockAsset([string]$AssetName, [byte[]]$Bytes) {
            $mock.NextId++
            $mock.Assets.Add([string]$mock.NextId, [pscustomobject]@{ id = $mock.NextId; name = $AssetName; Bytes = $Bytes })
        }
        function dotnet {
            if ($args[0] -eq 'run') {
                if ('--no-build' -notin $args -or '--no-restore' -notin $args -or 'verify' -notin $args) {
                    throw 'Expected a verify-only signer invocation.'
                }
                $code = & $verifier $args[[array]::IndexOf($args, '--package') + 1] 'YRK.EasyPdf' $version `
                    $args[[array]::IndexOf($args, '--sig') + 1] $args[[array]::IndexOf($args, '--content-sig') + 1]
                Set-Variable -Scope 1 -Name LASTEXITCODE -Value $code
                return
            }
            if (($args[0..2] -join ' ') -ne 'vpk upload github' -or '--publish' -in $args -or '--merge' -in $args -or
                $env:VPK_PUBLISH -or $env:VPK_MERGE -or $env:VPK_PRE) {
                throw 'Unsafe or unexpected native invocation.'
            }
            $dir = $args[[array]::IndexOf($args, '--outputDir') + 1]
            if (Test-Path -LiteralPath (Join-Path $dir "release-manifest-$version.json")) { throw 'Manifest included in staging.' }
            $mock.Uploads++
            $mock.Release = [pscustomobject]@{ draft = $true; id = 51; name = 'YRK PDF 9.9.9'; tag_name = 'v9.9.9' }
            foreach ($name in $binaries) { Add-MockAsset $name ([IO.File]::ReadAllBytes((Join-Path $dir $name))) }
            Add-MockAsset 'releases.win.json' ([byte[]]@(255))
            Add-MockAsset 'RELEASES' ([byte[]]@(255))
            Set-Variable -Scope 1 -Name LASTEXITCODE -Value 0
        }
        function Invoke-RestMethod {
            param($Uri, $Headers, $Method, $ContentType, $InFile, [switch]$UseBasicParsing, $ErrorAction)

            if ($Headers.Authorization -cne "Bearer $env:GITHUB_TOKEN") { throw 'Missing bearer authentication.' }
            switch -Regex ($Uri) {
                '/releases\?per_page=100&page=1\z' { if ($mock.Release) { return ,@($mock.Release) } return }
                '/releases/51/assets\?per_page=100&page=1\z' { return ,@($mock.Assets.Values) }
                '/releases/assets/([0-9]+)\z' {
                    if ($Method -eq 'Delete' -and $mock.Assets[$Matches[1]].name -in 'releases.win.json', 'RELEASES') {
                        $mock.Assets.Remove($Matches[1])
                        return
                    }
                }
                '/releases/51/assets\?name=(.+)\z' {
                    if ($Method -eq 'Post' -and $ContentType -eq 'application/octet-stream') {
                        Add-MockAsset ([uri]::UnescapeDataString($Matches[1])) ([IO.File]::ReadAllBytes($InFile))
                        return
                    }
                }
            }
            throw 'Unexpected draft API operation.'
        }
        function Invoke-WebRequest {
            param($Uri, $Headers, $OutFile, [switch]$UseBasicParsing, $ErrorAction)

            if ($Uri -notmatch '/releases/assets/([0-9]+)\z' -or $Headers.Accept -cne 'application/octet-stream' -or
                $Headers.Authorization -cne "Bearer $env:GITHUB_TOKEN") { throw 'Unexpected asset download request.' }
            [IO.File]::WriteAllBytes($OutFile, $mock.Assets[$Matches[1]].Bytes)
            $mock.DownloadDir = Split-Path -Parent $OutFile
            $mock.Downloads++
        }
        function Read-Host {
            # Draft = expected files minus RELEASES (not in the mock source) and assets.win.json (never published).
            if ($mock.Downloads -ne 2 * ($expectedFiles.Count - 2)) { throw 'Prompted before verifying the draft again.' }
            $mock.Confirmations++
            return 'cancel'
        }

        $previousPublish = $env:VPK_PUBLISH
        $previousMerge = $env:VPK_MERGE
        $previousPre = $env:VPK_PRE
        try {
            $env:GITHUB_TOKEN = 'offline-test-token'
            $env:VPK_PUBLISH = $env:VPK_MERGE = $env:VPK_PRE = 'true'
            $parameters = @{ GitHubRepo = 'test-owner/test-feed'; Version = $version; ReleaseDir = $mockSource }
            $output = & $entryPoint @parameters -Action Upload 6>&1 | Out-String
            if ($mock.Uploads -ne 1 -or $mock.Downloads -ne $expectedFiles.Count - 2 -or
                ($mock.Assets.Values | Where-Object { $_.name -like 'assets.*.json' }) -or
                $output -notmatch 'Draft verification passed' -or $output -notmatch '-Action Open' -or
                (Test-Path -LiteralPath $mock.DownloadDir) -or
                $env:VPK_PUBLISH -ne 'true' -or $env:VPK_MERGE -ne 'true' -or $env:VPK_PRE -ne 'true') {
                throw 'Draft upload did not complete with verified assets and restored settings.'
            }
            Assert-Throws { & $entryPoint @parameters -Action Upload 6>&1 } 'already exists'
            & $entryPoint @parameters -Action Open 6>&1 | Out-Null
            $asset = $mock.Assets.Values | Where-Object Name -eq $full
            $asset.Bytes[0] = 5
            Assert-Throws { & $entryPoint @parameters -Action Open 6>&1 } "SHA-256 mismatch: $full"
            if ($mock.Confirmations -ne 1 -or $mock.Uploads -ne 1 -or -not $mock.Release.draft -or
                (Test-Path -LiteralPath $mock.DownloadDir)) { throw 'Draft did not remain private or downloads were left behind.' }
        }
        finally {
            $env:GITHUB_TOKEN = $null
            $env:VPK_PUBLISH = $previousPublish
            $env:VPK_MERGE = $previousMerge
            $env:VPK_PRE = $previousPre
        }
    }
}
finally {
    $env:GITHUB_TOKEN = $oldToken
    Remove-ReleaseTempDirectory -Path $root
}

Write-Host "$passed passed, $failed failed."
if ($failed) { exit 1 }
exit 0
