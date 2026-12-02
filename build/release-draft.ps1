[CmdletBinding()]
param(
    [string]$GitHubRepo = $env:YRK_GITHUB_REPO,
    [string]$Version,
    [ValidateSet('Snapshot', 'Upload', 'VerifyDraft', 'Open')]
    [string]$Action = 'Upload',
    [switch]$DryRun,
    [string]$Runtime = 'win-x64',
    [string]$ReleaseDir
)

$ErrorActionPreference = 'Stop'
$VerbosePreference = 'SilentlyContinue'
$DebugPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'release-draft-lib.ps1')

function Invoke-DraftVerification {
    param($Manifest)

    $download = $null
    try {
        $draft = Get-DraftAssets -GitHubRepo $GitHubRepo -Version $Version
        $download = Save-DraftAssets -GitHubRepo $GitHubRepo -Assets $draft.Assets
        $published = [pscustomobject]@{
            Version = $Manifest.Version
            Files = @($Manifest.Files | Where-Object { $_.Name -notmatch '\Aassets\..+\.json\z' })
        }
        Test-ReleaseManifest -ReleaseDir $download -Manifest $published
        Test-ReleaseSignatures -ReleaseDir $download -Version $Version
        Write-Host "Draft verification passed for $releaseName." -ForegroundColor Green
        return $draft
    }
    catch {
        Write-Host "Draft verification failed for $releaseName." -ForegroundColor Red
        throw
    }
    finally {
        if ($download) { Remove-ReleaseTempDirectory -Path $download }
    }
}

function Add-DraftReleaseFiles {
    param($Draft, $Manifest, [string]$Directory, [string]$Channel)

    $assets = @{}
    foreach ($asset in $Draft.Assets) { $assets.Add($asset.name, $asset) }
    $entries = @{}
    foreach ($entry in $Manifest.Files) { $entries.Add($entry.Name, $entry) }

    # Velopack synthesizes these assets. Keep the tested bytes instead.
    $generatedFeeds = @("releases.$Channel.json")
    if ($Channel -eq 'win') { $generatedFeeds += 'RELEASES' }
    foreach ($name in $generatedFeeds) {
        $asset = $assets[$name]
        $entry = $entries[$name]
        if ($asset -and (-not $entry -or $asset.digest -ne "sha256:$($entry.Sha256)")) {
            if ([long]$asset.id -le 0) { throw "Invalid asset ID for '$name'." }
            Invoke-ReleaseGitHubApi -Uri "${releaseApi}/assets/$([long]$asset.id)" -Request @{ Method = 'Delete' } | Out-Null
            $assets.Remove($name)
        }
    }

    foreach ($entry in $Manifest.Files) {
        $name = $entry.Name
        # assets.*.json is a local build list that earlier releases never published.
        if ($assets.ContainsKey($name) -or $name -match '\Aassets\..+\.json\z' -or
            $name -notmatch '(?:\.sig|\.json|\ARELEASES)\z') { continue }
        $uri = "https://uploads.github.com/repos/$GitHubRepo/releases/$($Draft.Id)/assets?name=$([uri]::EscapeDataString($name))"
        $request = @{
            Method = 'Post'
            ContentType = 'application/octet-stream'
            InFile = Join-Path $Directory $name
        }
        Invoke-ReleaseGitHubApi -Uri $uri -Request $request | Out-Null
    }
}

function Get-DraftUploadChannel {
    param($Manifest, [string]$Directory)

    $assetLists = @($Manifest.Files.Name -match '\Aassets\..+\.json\z')
    $assetList = 'assets.win.json'
    if ($assetList -notin $assetLists) {
        if ($assetLists.Count -ne 1) { throw 'Unable to identify the Velopack upload channel.' }
        $assetList = $assetLists[0]
    }

    # Velopack uploads paths from its build asset list.
    $expected = @($Manifest.Files.Name -match '(?:\.nupkg|-Setup\.exe|-Portable\.zip)\z')
    foreach ($name in $assetLists) {
        try {
            $json = Get-Content -LiteralPath (Join-Path $Directory $name) -Raw -Encoding UTF8
            if ([string]::IsNullOrWhiteSpace($json)) { throw 'The file is empty.' }
            $parsed = ConvertFrom-Json -InputObject $json -ErrorAction Stop
        }
        catch { throw "Invalid JSON in Velopack asset list '$name': $($_.Exception.Message)" }
        if ($name -eq $assetList) { $buildAssets = $parsed }
    }
    $listed = @($buildAssets | ForEach-Object { [string]$_.RelativeFileName })
    if ((($listed | Sort-Object) -join "`n") -cne (($expected | Sort-Object) -join "`n")) {
        throw "Velopack asset list '$assetList' differs from the selected release binaries."
    }
    return $assetList -replace '\Aassets\.(.+)\.json\z', '$1'
}

function Send-ReleaseDraft {
    param($Manifest)

    $existing = @(Get-ReleaseGitHubPages -Uri $releaseApi | Where-Object { $_.tag_name -eq $tag -or $_.name -eq $releaseName })
    if ($existing.Count) { throw "A release named '$releaseName' or tagged '$tag' already exists on $GitHubRepo." }

    $staging = New-ReleaseTempDirectory
    try {
        foreach ($entry in $Manifest.Files) {
            Copy-Item -LiteralPath (Join-Path $ReleaseDir $entry.Name) -Destination $staging
        }
        Test-ReleaseManifest -ReleaseDir $staging -Manifest $Manifest
        $channel = Get-DraftUploadChannel -Manifest $Manifest -Directory $staging

        Write-Host "Uploading '$releaseName' as a draft to $GitHubRepo."
        Push-Location -LiteralPath $root
        $previousVpkSettings = @{}
        try {
            foreach ($name in 'VPK_PUBLISH', 'VPK_MERGE', 'VPK_PRE') {
                $previousVpkSettings[$name] = [Environment]::GetEnvironmentVariable($name)
                [Environment]::SetEnvironmentVariable($name, $null)
            }
            $uploadCode = Invoke-ReleaseVpk -Arguments @('vpk', 'upload', 'github', '--repoUrl', $repoUrl,
                '--outputDir', $staging, '--releaseName', $releaseName, '--tag', $tag, '--channel', $channel)
        }
        finally {
            foreach ($name in $previousVpkSettings.Keys) {
                [Environment]::SetEnvironmentVariable($name, $previousVpkSettings[$name])
            }
            Pop-Location
        }
        if ($uploadCode -ne 0) { throw "Velopack draft upload failed (exit code $uploadCode)." }

        $draft = Get-DraftAssets -GitHubRepo $GitHubRepo -Version $Version
        Add-DraftReleaseFiles -Draft $draft -Manifest $Manifest -Directory $staging -Channel $channel
    }
    finally { Remove-ReleaseTempDirectory -Path $staging }
}

try {
    $root = Split-Path -Parent $PSScriptRoot
    if (-not $Version) {
        $props = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
        $Version = $props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    }
    $number = '(?:0|[1-9][0-9]*)'
    $prerelease = '(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*)'
    if ($Version -notmatch "\A$number\.$number\.$number(?:-$prerelease(?:\.$prerelease)*)?(?:\+[0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*)?\z") {
        throw "Version '$Version' must be SemVer, for example 1.2.3 or 1.2.3-rc.1."
    }
    if ($Action -ne 'Snapshot' -and
        ($GitHubRepo -notmatch '\A[a-z0-9](?:[a-z0-9-]*[a-z0-9])?/[a-z0-9_.-]+\z' -or $GitHubRepo -match '/\.{1,2}\z')) {
        throw '-GitHubRepo must be owner/name. Set it explicitly or via YRK_GITHUB_REPO.'
    }
    if ($Runtime -notmatch '\A[a-z0-9]+(?:[.-][a-z0-9]+)*\z') { throw "Invalid runtime '$Runtime'." }
    if (-not $ReleaseDir) { $ReleaseDir = Join-Path $root "artifacts\releases\$Runtime" }

    $tag = "v$Version"
    $releaseName = "YRK PDF $Version"
    $repoUrl = "https://github.com/$GitHubRepo"
    $releaseApi = "https://api.github.com/repos/$GitHubRepo/releases"

    if ($DryRun -and $Action -in 'VerifyDraft', 'Open') {
        Write-Host "Dry run: download '$releaseName' from $GitHubRepo and check the local manifest and both signatures."
        if ($Action -eq 'Open') { Write-Host "Dry run: after verification, require 'PUBLISH $Version' before publishing the draft." }
        return
    }

    $ReleaseDir = (Resolve-Path -LiteralPath $ReleaseDir -ErrorAction Stop).ProviderPath
    if ($Action -eq 'Snapshot') {
        $manifest = New-ReleaseManifest -ReleaseDir $ReleaseDir -Version $Version -DryRun:$DryRun
        foreach ($entry in $manifest.Files) { Write-Host "$($entry.Sha256)  $($entry.Name)" }
        if ($DryRun) { Write-Host "Dry run: snapshot '$releaseName' in $ReleaseDir." }
        else { Write-Host "Snapshot ready: $(Join-Path $ReleaseDir "release-manifest-$Version.json")" }
        return
    }

    $manifest = Read-ReleaseManifest -ReleaseDir $ReleaseDir -Version $Version
    if ($Action -eq 'Upload') {
        $files = @(Get-ReleaseFileSet -ReleaseDir $ReleaseDir -Version $Version)
        Compare-ReleaseManifestFiles -Files $files -Manifest $manifest
        $null = Get-DraftUploadChannel -Manifest $manifest -Directory $ReleaseDir
        Test-ReleaseSignatures -ReleaseDir $ReleaseDir -Version $Version
        foreach ($entry in $manifest.Files) { Write-Host "$($entry.Sha256)  $($entry.Name)" }

        if ($DryRun) {
            Write-Host "Dry run: upload these $($files.Count) files to '$releaseName' on $GitHubRepo, then verify the draft."
            return
        }

        Send-ReleaseDraft -Manifest $manifest
        Invoke-DraftVerification -Manifest $manifest | Out-Null
        Write-Host 'Draft verified. Run -Action VerifyDraft to check it again, then -Action Open to publish.' -ForegroundColor Green
        return
    }

    $verified = Invoke-DraftVerification -Manifest $manifest
    if ($Action -eq 'VerifyDraft') { return }

    $confirmation = "PUBLISH $Version"
    if ((Read-Host "Type '$confirmation' to publish '$releaseName' on $GitHubRepo") -cne $confirmation) {
        Write-Host 'Publish cancelled. The release is still a draft.'
        return
    }

    # Check for asset replacement during the confirmation prompt.
    $current = Get-DraftAssets -GitHubRepo $GitHubRepo -Version $Version
    Assert-ReleaseAssetsMatch -Verified $verified -Current $current

    $releaseUri = "$releaseApi/$($verified.Id)"
    try {
        $request = @{ Method = 'Patch'; ContentType = 'application/json'; Body = '{"draft":false,"make_latest":"true"}' }
        Invoke-ReleaseGitHubApi -Uri $releaseUri -Request $request | Out-Null
        $published = Invoke-ReleaseGitHubApi -Uri $releaseUri
        if ($published.draft -ne $false -or $published.name -cne $releaseName -or $published.tag_name -cne $tag) {
            throw 'GitHub did not return the expected published release.'
        }
        $current = [pscustomobject]@{
            Id = [long]$published.id
            Assets = @(Get-ReleaseGitHubPages -Uri "$releaseUri/assets")
        }
        Assert-ReleaseAssetsMatch -Verified $verified -Current $current
    }
    catch {
        $publishError = $_.Exception.Message
        try {
            $request = @{ Method = 'Patch'; ContentType = 'application/json'; Body = '{"draft":true}' }
            $restored = Invoke-ReleaseGitHubApi -Uri $releaseUri -Request $request
            if ($restored.draft -ne $true -or [long]$restored.id -ne $verified.Id) {
                throw 'GitHub did not confirm that the release is a draft.'
            }
        }
        catch { throw "Publishing could not be verified and reverting to draft failed. Check $repoUrl/releases immediately. $publishError $($_.Exception.Message)" }
        throw "Release was reverted to draft. $publishError"
    }
    Set-Content -LiteralPath (Join-Path $root '.claude\released-version.txt') -Value $Version -Encoding Ascii
    Write-Host "Published: $repoUrl/releases/tag/$tag" -ForegroundColor Green
}
catch { throw (Protect-ReleaseError $_.Exception.Message) }
