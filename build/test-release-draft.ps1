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
function Read-Host { throw 'Unexpected confirmation in offline test.' }
function Get-Command { throw 'Unexpected native command lookup in offline test.' }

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
function dotnet {
    if ($args[0] -ne 'run' -or '--no-build' -notin $args -or '--no-restore' -notin $args -or 'verify' -notin $args) {
        throw 'Expected a verify-only signer invocation.'
    }

    $package = $args[[array]::IndexOf($args, '--package') + 1]
    $id = $args[[array]::IndexOf($args, '--id') + 1]
    $ver = $args[[array]::IndexOf($args, '--version') + 1]
    $sig = $args[[array]::IndexOf($args, '--sig') + 1]
    $contentSig = $args[[array]::IndexOf($args, '--content-sig') + 1]
    $existingPaths = @(Test-Path -LiteralPath $package, $sig, $contentSig -PathType Leaf | Where-Object { $_ })
    if ($id -cne 'YRK.EasyPdf' -or $ver -cne '9.9.9' -or
        (Split-Path -Leaf $package) -cne 'YRK.EasyPdf-9.9.9-full.nupkg' -or
        (Split-Path -Leaf $sig) -cne 'YRK.EasyPdf-9.9.9.sig' -or
        (Split-Path -Leaf $contentSig) -cne 'YRK.EasyPdf-9.9.9.content.sig' -or
        $existingPaths.Count -ne 3) {
        throw 'The signer received the wrong package or signatures.'
    }
    Set-Variable -Scope 1 -Name LASTEXITCODE -Value $signerExitCode
}

$signerExitCode = 0
$root = New-ReleaseTempDirectory
$oldToken = $env:GITHUB_TOKEN
try {
    $source = (New-Item -ItemType Directory -Path (Join-Path $root 'local release')).FullName
    $download = (New-Item -ItemType Directory -Path (Join-Path $root 'download')).FullName
    $dryRunSource = (New-Item -ItemType Directory -Path (Join-Path $root 'dry run')).FullName
    foreach ($name in $expectedFiles + $priorFiles) {
        [IO.File]::WriteAllBytes((Join-Path $source $name), [byte[]]@(1, 2, 3, 4))
    }
    $binaries = @($expectedFiles -match '(?:\.nupkg|-Setup\.exe|-Portable\.zip)\z')
    $buildAssets = @($binaries | ForEach-Object { @{ RelativeFileName = $_ } })
    [IO.File]::WriteAllText((Join-Path $source 'assets.win.json'), (ConvertTo-Json -InputObject $buildAssets))
    foreach ($name in $expectedFiles + $priorFiles) {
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
        Test-ReleaseSignatures -ReleaseDir $source -Version $version
    }

    Invoke-TestCase 'Reject a failed signature verifier' {
        $signerExitCode = 7
        Assert-Throws { Test-ReleaseSignatures -ReleaseDir $source -Version $version } 'exit code: 7'
    }

    Remove-Item Env:\GITHUB_TOKEN -ErrorAction SilentlyContinue
    $entryPoint = Join-Path $PSScriptRoot 'release-draft.ps1'
    Invoke-TestCase 'Retire the old publishing paths before starting a build' {
        $oldEntryPoint = Join-Path $PSScriptRoot 'release.ps1'
        Assert-Throws { & $oldEntryPoint -FinishDraft -Version 'invalid' } 'build\release-draft.ps1 -Action Open'
        Assert-Throws { & $oldEntryPoint -Publish -Version 'invalid' } 'follow docs/release-checklist.md'
    }

    Invoke-TestCase 'Upload requires a snapshot even in DryRun' {
        $parameters = @{ GitHubRepo = 'test-owner/test-feed'; Version = $version; ReleaseDir = $dryRunSource; Action = 'Upload' }
        Assert-Throws { & $entryPoint @parameters -DryRun } 'Run -Action Snapshot'
        Assert-Throws { & $entryPoint @parameters } 'Run -Action Snapshot'
        if (Test-Path -LiteralPath (Join-Path $dryRunSource "release-manifest-$version.json")) { throw 'Upload wrote a manifest.' }
    }

    Invoke-TestCase 'Snapshot dry run writes nothing and Snapshot keeps the original manifest' {
        $parameters = @{ Version = $version; ReleaseDir = $dryRunSource; Action = 'Snapshot' }
        $path = Join-Path $dryRunSource "release-manifest-$version.json"
        & $entryPoint @parameters -DryRun 6>&1 | Out-Null
        if (Test-Path -LiteralPath $path) { throw 'Snapshot dry run wrote a manifest.' }
        & $entryPoint @parameters 6>&1 | Out-Null
        $before = (Get-FileHash -LiteralPath $path).Hash
        & $entryPoint @parameters 6>&1 | Out-Null
        $file = Join-Path $dryRunSource $full
        try {
            [IO.File]::WriteAllBytes($file, [byte[]]@(4, 3, 2, 1))
            Assert-Throws { & $entryPoint @parameters } 'Existing snapshot was kept'
            Assert-Throws {
                & $entryPoint -GitHubRepo 'test-owner/test-feed' -Action Upload -Version $version -ReleaseDir $dryRunSource -DryRun
            } "SHA-256 mismatch: $full"
        }
        finally { Copy-Item -LiteralPath (Join-Path $source $full) -Destination $file -Force }
        if ((Get-FileHash -LiteralPath $path).Hash -cne $before) { throw 'Snapshot overwrote the manifest.' }
    }

    Invoke-TestCase 'Upload dry run hashes the current files without a token or network calls' {
        $output = & $entryPoint -GitHubRepo 'test-owner/test-feed' -Version $version -Action Upload -DryRun `
            -ReleaseDir $dryRunSource 6>&1 | Out-String
        $dryManifest = Read-ReleaseManifest -ReleaseDir $dryRunSource -Version $version
        if ($dryManifest.Files.Count -ne $expectedFiles.Count -or $output -notmatch 'Dry run: upload') {
            throw 'Dry run did not report the current file set.'
        }
        foreach ($entry in $dryManifest.Files) {
            if (-not $output.Contains("$($entry.Sha256)  $($entry.Name)")) { throw "Missing hash for $($entry.Name)." }
        }
    }

    Invoke-TestCase 'Upload dry run rejects malformed JSON in an additional Velopack asset list' {
        $invalid = (New-Item -ItemType Directory -Path (Join-Path $root 'invalid json')).FullName
        foreach ($name in $expectedFiles) { Copy-Item -LiteralPath (Join-Path $source $name) -Destination $invalid }
        [IO.File]::WriteAllText((Join-Path $invalid 'releases.other.json'), '{}')
        [IO.File]::WriteAllText((Join-Path $invalid 'assets.other.json'), '{bad json')
        & $entryPoint -Version $version -Action Snapshot -ReleaseDir $invalid 6>&1 | Out-Null
        Assert-Throws {
            & $entryPoint -GitHubRepo 'test-owner/test-feed' -Version $version -Action Upload -DryRun -ReleaseDir $invalid
        } "Invalid JSON in Velopack asset list 'assets.other.json'"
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

    Invoke-TestCase 'Mock release verifies upload, publishes after confirmation, and reverts changed assets' {
        $mockSource = (New-Item -ItemType Directory -Path (Join-Path $root 'mock upload')).FullName
        foreach ($name in $expectedFiles | Where-Object { $_ -ne 'RELEASES' }) {
            Copy-Item -LiteralPath (Join-Path $source $name) -Destination $mockSource
        }
        $vpkStub = Join-Path $root 'vpk-stub.exe'
        $receipt = Join-Path $root 'upload-receipt.txt'
        # A local process exercises native stream handling without running Velopack or contacting GitHub.
        Add-Type -OutputAssembly $vpkStub -OutputType ConsoleApplication -TypeDefinition @'
using System;
using System.IO;
class VpkStub
{
    static int Main(string[] args)
    {
        string token = Environment.GetEnvironmentVariable("VPK_TOKEN");
        Console.WriteLine(token);
        Console.Error.WriteLine(token);
        if (args.Length < 3 || args[0] != "vpk" || args[2] != "github" || token != "offline-test-token" ||
            Array.IndexOf(args, "--token") != -1 || Array.IndexOf(args, token) != -1)
            return 6;
        if (args[1] == "download")
            return 23;
        if (args.Length != 13 || args[1] != "upload" || Environment.GetEnvironmentVariable("VPK_PUBLISH") != null ||
            Environment.GetEnvironmentVariable("VPK_MERGE") != null || Environment.GetEnvironmentVariable("VPK_PRE") != null)
            return 7;
        int outputDir = Array.IndexOf(args, "--outputDir");
        if (outputDir < 0 || outputDir + 1 >= args.Length || !Directory.Exists(args[outputDir + 1]))
            return 8;
        File.WriteAllText(Environment.GetEnvironmentVariable("YRK_TEST_VPK_RECEIPT"), args[outputDir + 1]);
        return 0;
    }
}
'@
        function Get-Command {
            param($Name, $CommandType, $ErrorAction)
            if ($Name -ne 'dotnet' -or $CommandType -ne 'Application') { throw 'Unexpected command lookup.' }
            return [pscustomobject]@{ Source = $vpkStub }
        }

        $mock = @{
            Release = $null; Assets = @{}; NextId = 90; Downloads = 0; Uploads = 0; Confirmations = 0
            DownloadDir = $null; Patches = @(); PublishedReads = 0; RecordedVersions = @()
            Confirmation = 'cancel'; DownloadsAtPrompt = 0; ChangeOnPublish = $null
        }
        function Add-MockAsset([string]$AssetName, [byte[]]$Bytes) {
            $mock.NextId++
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $digest = 'sha256:' + [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-', '').ToLowerInvariant() }
            finally { $sha.Dispose() }
            $mock.Assets.Add([string]$mock.NextId, [pscustomobject]@{ id = $mock.NextId; name = $AssetName; digest = $digest; Bytes = $Bytes })
        }
        function Set-Content {
            param($LiteralPath, $Value, $Encoding)
            $marker = Join-Path (Split-Path -Parent $PSScriptRoot) '.claude\released-version.txt'
            if ($LiteralPath -cne $marker -or $mock.Release.draft -or $Encoding -ne 'Ascii') { throw 'Unexpected release marker write.' }
            $mock.RecordedVersions += $Value
        }
        function Invoke-RestMethod {
            param($Uri, $Headers, $Method, $ContentType, $InFile, $Body, [switch]$UseBasicParsing, $ErrorAction)

            if ($Headers.Authorization -cne "Bearer $env:GITHUB_TOKEN") { throw 'Missing bearer authentication.' }
            switch -Regex ($Uri) {
                '/releases\?per_page=100&page=1\z' {
                    if (Test-Path -LiteralPath $receipt) {
                        $dir = [IO.File]::ReadAllText($receipt)
                        Remove-Item -LiteralPath $receipt
                        if (Test-Path -LiteralPath (Join-Path $dir "release-manifest-$version.json")) { throw 'Manifest included in staging.' }
                        $mock.Uploads++
                        $mock.Release = [pscustomobject]@{ draft = $true; id = 51; name = 'YRK PDF 9.9.9'; tag_name = 'v9.9.9' }
                        foreach ($name in $binaries) { Add-MockAsset $name ([IO.File]::ReadAllBytes((Join-Path $dir $name))) }
                        Add-MockAsset 'releases.win.json' ([byte[]]@(255))
                        Add-MockAsset 'RELEASES' ([byte[]]@(255))
                    }
                    if ($mock.Release) { return ,@($mock.Release) }
                    return
                }
                '/releases/51\z' {
                    if ($Method -eq 'Patch') {
                        $mock.Release.draft = (ConvertFrom-Json -InputObject $Body).draft
                        $mock.Patches += $mock.Release.draft
                        if (-not $mock.Release.draft -and $mock.ChangeOnPublish) {
                            $asset = $mock.Assets.Values | Where-Object Name -eq $full
                            $asset.($mock.ChangeOnPublish) = '99'
                        }
                    }
                    elseif (-not $mock.Release.draft) { $mock.PublishedReads++ }
                    return $mock.Release
                }
                '/releases/51/assets\?per_page=100&page=1\z' {
                    # Return a fresh response so the pre-PATCH snapshot cannot change with the mock server.
                    $assets = @($mock.Assets.Values | Select-Object id, name, digest)
                    return ,$assets
                }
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
            if ($mock.Downloads - $mock.DownloadsAtPrompt -ne $expectedFiles.Count - 2) {
                throw 'Prompted before verifying the draft again.'
            }
            $mock.Confirmations++
            return $mock.Confirmation
        }

        $previousPublish = $env:VPK_PUBLISH
        $previousMerge = $env:VPK_MERGE
        $previousPre = $env:VPK_PRE
        $previousVpkToken = $env:VPK_TOKEN
        $previousReceipt = $env:YRK_TEST_VPK_RECEIPT
        try {
            $env:GITHUB_TOKEN = 'offline-test-token'
            $env:VPK_TOKEN = 'old-vpk-token'
            $env:YRK_TEST_VPK_RECEIPT = $receipt
            $env:VPK_PUBLISH = $env:VPK_MERGE = $env:VPK_PRE = 'true'
            $downloadResult = @(Invoke-ReleaseVpk -Arguments @('vpk', 'download', 'github') *>&1)
            if ($downloadResult.Count -ne 1 -or $downloadResult[0] -ne 23 -or $env:VPK_TOKEN -ne 'old-vpk-token') {
                throw 'Velopack download did not return only the exit code and restore VPK_TOKEN.'
            }
            $parameters = @{ GitHubRepo = 'test-owner/test-feed'; Version = $version; ReleaseDir = $mockSource }
            & $entryPoint @parameters -Action Snapshot 6>&1 | Out-Null
            $output = & $entryPoint @parameters -Action Upload *>&1 | Out-String
            if ($mock.Uploads -ne 1 -or $mock.Downloads -ne $expectedFiles.Count - 2 -or
                ($mock.Assets.Values | Where-Object { $_.name -like 'assets.*.json' }) -or
                $output -notmatch 'Draft verification passed' -or $output -notmatch '-Action Open' -or
                (Test-Path -LiteralPath $mock.DownloadDir) -or $mock.Patches.Count -ne 0 -or
                $env:VPK_PUBLISH -ne 'true' -or $env:VPK_MERGE -ne 'true' -or $env:VPK_PRE -ne 'true' -or
                $env:VPK_TOKEN -ne 'old-vpk-token') {
                throw 'Draft upload did not complete with verified assets and restored settings.'
            }
            if ($output.Contains($env:GITHUB_TOKEN) -or (($Error | Out-String).Contains($env:GITHUB_TOKEN))) {
                throw 'Velopack output exposed the token.'
            }
            Assert-Throws { & $entryPoint @parameters -Action Upload 6>&1 } 'already exists'
            & $entryPoint @parameters -Action VerifyDraft 6>&1 | Out-Null
            $mock.DownloadsAtPrompt = $mock.Downloads
            & $entryPoint @parameters -Action Open 6>&1 | Out-Null
            $asset = $mock.Assets.Values | Where-Object Name -eq $full
            $asset.Bytes[0] = 5
            Assert-Throws { & $entryPoint @parameters -Action Open 6>&1 } "SHA-256 mismatch: $full"
            $asset.Bytes[0] = 1
            if ($mock.Confirmations -ne 1 -or $mock.Patches.Count -ne 0 -or -not $mock.Release.draft -or
                (Test-Path -LiteralPath $mock.DownloadDir)) { throw 'Draft did not remain private or downloads were left behind.' }

            $mock.Confirmation = "PUBLISH $version"
            foreach ($property in 'id', 'name', 'digest') {
                $before = $asset.$property
                $mock.ChangeOnPublish = $property
                $mock.DownloadsAtPrompt = $mock.Downloads
                $mock.Patches = @()
                Assert-Throws { & $entryPoint @parameters -Action Open 6>&1 } 'Release was reverted to draft. The release assets changed'
                if (-not $mock.Release.draft -or ($mock.Patches -join ',') -ne 'False,True' -or $mock.RecordedVersions.Count) {
                    throw "Publication was not rolled back after the asset $property changed."
                }
                $asset.$property = $before
            }

            $mock.ChangeOnPublish = $null
            $mock.DownloadsAtPrompt = $mock.Downloads
            $mock.Patches = @()
            $publishedReads = $mock.PublishedReads
            $output = & $entryPoint @parameters -Action Open 6>&1 | Out-String
            if ($mock.Release.draft -or ($mock.Patches -join ',') -ne 'False' -or
                $mock.PublishedReads -ne $publishedReads + 1 -or $mock.RecordedVersions.Count -ne 1 -or
                $mock.RecordedVersions[0] -ne $version -or $output -notmatch 'Published:' -or
                (Test-Path -LiteralPath $mock.DownloadDir)) { throw 'Publication did not complete and verify on readback.' }
        }
        finally {
            $env:GITHUB_TOKEN = $null
            $env:VPK_PUBLISH = $previousPublish
            $env:VPK_MERGE = $previousMerge
            $env:VPK_PRE = $previousPre
            $env:VPK_TOKEN = $previousVpkToken
            $env:YRK_TEST_VPK_RECEIPT = $previousReceipt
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
