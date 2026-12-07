# Builds a release of YRK PDF: tests, self-contained publish, then a Velopack package with
# Setup.exe (per-user install, no admin), a portable zip, and the update feed files.
#
#   powershell -ExecutionPolicy Bypass -File build\release.ps1 -UpdateUrl https://downloads.example.com/pdfstudio
#
# Upload everything in artifacts\releases\<runtime> to the update URL (keep earlier releases there too:
# vpk makes small delta updates from them). Code signing, when configured, signs the app's own files,
# Update.exe and Setup.exe:
#   -SignPfx <file.pfx> (password in YRK_SIGN_PFX_PASSWORD)   signs with PowerShell (no Windows SDK needed)
#   -AzureTrustedSigningMetadata <metadata.json>              signs with Azure Trusted Signing
#
# GitHub Releases as the download site and update feed (the repository must be public, so people can
# download without an account):
#   -GitHubRepo owner/name            builds with https://github.com/owner/name as the update address and
#                                     fetches the previous release first, so updates are small deltas
#   Use build\release-draft.ps1 for Snapshot, Upload, VerifyDraft, and Open.
#
# Signed updates: every build with an update address signs its package with YRK's update key, and the app
# installs only updates whose signature matches the public key built into it. Create the key once with
#   dotnet run --project build\UpdateSigner -- new-key --private "$env:USERPROFILE\YRK-keys\update-signing-key.pem" --public src\Yrk.PdfStudio.App\Assets\update-public-key.pem
# -UpdateKey points at the private key (default: %USERPROFILE%\YRK-keys\update-signing-key.pem); its
# password is asked for once at the start (or read from YRK_UPDATE_KEY_PASSWORD). Two signatures are made:
# <id>-<version>.sig for the package file, and <id>-<version>.content.sig for the program files inside it,
# which also matches a package that the updater rebuilt from a delta (apps from 1.0.5 on check that one).
#   -NoDelta                          makes no delta update, so every copy downloads the full package. Used
#                                     once for 1.0.5: older copies check only the file signature, which a
#                                     package rebuilt from a delta never matches.
param(
    [string]$Version,
    [string]$UpdateUrl = $env:YRK_UPDATE_URL,
    [string]$GitHubRepo = $env:YRK_GITHUB_REPO,
    [switch]$Publish,
    [string]$UpdateKey = $(if ($env:YRK_UPDATE_KEY) { $env:YRK_UPDATE_KEY } else { Join-Path $env:USERPROFILE "YRK-keys\update-signing-key.pem" }),
    [string]$Runtime = "win-x64",
    [string]$SignPfx = $env:YRK_SIGN_PFX,
    [string]$AzureTrustedSigningMetadata,
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$NoTimestamp,
    [string]$ReleaseNotes,
    [switch]$SkipTests,
    [switch]$NoDelta,
    # Kept to redirect callers of the old draft publishing command.
    [switch]$FinishDraft
)
$ErrorActionPreference = "Stop"

if ($FinishDraft) {
    throw '-FinishDraft has been retired. Use build\release-draft.ps1 -Action Open.'
}
if ($Publish) {
    throw '-Publish has been retired. Build without -Publish, then follow docs/release-checklist.md for Snapshot, feed testing, Upload, VerifyDraft, and Open.'
}
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Set-Location $root
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $env:Path = "C:\Program Files\dotnet;" + $env:Path }

if (-not $Version) {
    $Version = ([xml](Get-Content "Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { throw "Version '$Version' must look like 1.2.3 (SemVer)." }

$packId = "YRK.EasyPdf"
$publishDir = Join-Path $root "artifacts\publish\$Runtime"
$releaseDir = Join-Path $root "artifacts\releases\$Runtime"
$publicKey = Join-Path $root "src\Yrk.PdfStudio.App\Assets\update-public-key.pem"
$signerProject = Join-Path $PSScriptRoot "UpdateSigner"
$repoUrl = $null
if ($GitHubRepo) {
    if ($GitHubRepo -notmatch '^[\w.-]+/[\w.-]+$') { throw "-GitHubRepo must look like owner/name." }
    $repoUrl = "https://github.com/$GitHubRepo"
    if (-not $UpdateUrl) { $UpdateUrl = $repoUrl }
}
Write-Host "== YRK PDF $Version ($Runtime)" -ForegroundColor Cyan

if (-not $UpdateUrl) { Write-Warning "No -UpdateUrl: this build will not check for updates." }

$askedForPassword = $false
try {
    if ($UpdateUrl) {
        # An app that updates itself must be able to check its updates: key first, before the long build.
        if (-not (Test-Path $publicKey)) { throw "No update key yet ($publicKey). Create it once with build\UpdateSigner new-key (see the top of this script)." }
        if (-not (Test-Path $UpdateKey)) { throw "The private update key was not found at $UpdateKey (set -UpdateKey)." }
        if (-not $env:YRK_UPDATE_KEY_PASSWORD) {
            $secure = Read-Host -AsSecureString "Update key password"
            $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
            try { $env:YRK_UPDATE_KEY_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
            finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
            $askedForPassword = $true
        }

        Write-Host "== Update key check" -ForegroundColor Cyan
        $probe = Join-Path ([IO.Path]::GetTempPath()) "yrk-key-probe.bin"
        [IO.File]::WriteAllBytes($probe, [byte[]](1, 2, 3))
        dotnet run --project $signerProject -c Release -- sign --private $UpdateKey --public $publicKey --package $probe --id $packId --version $Version --out "$probe.sig"
        $failed = $LASTEXITCODE
        Remove-Item $probe, "$probe.sig" -ErrorAction SilentlyContinue
        if ($failed) { throw "The update key could not be used (wrong password, or not the key built into the app)." }
    }

    if (-not $SkipTests) {
        Write-Host "== Tests" -ForegroundColor Cyan
        # The tests don't need the key password or the GitHub token, so they don't get to see them.
        $hidden = @{}
        foreach ($name in "YRK_UPDATE_KEY_PASSWORD", "YRK_SIGN_PFX_PASSWORD", "GITHUB_TOKEN") {
            $hidden[$name] = [Environment]::GetEnvironmentVariable($name)
            [Environment]::SetEnvironmentVariable($name, $null)
        }
        try { dotnet test --configuration Release --nologo }
        finally { foreach ($name in $hidden.Keys) { [Environment]::SetEnvironmentVariable($name, $hidden[$name]) } }
        if ($LASTEXITCODE) { throw "Tests failed." }
    }

    # 1.1.8 and 1.1.9 shipped an old guide because this step was run by hand; it now runs with every release.
    Write-Host "== User guide" -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "build-guide.ps1")

    Write-Host "== Publish" -ForegroundColor Cyan
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
    dotnet publish src\Yrk.PdfStudio.App -c Release -r $Runtime --self-contained true --nologo `
        -p:Version=$Version -p:YrkUpdateUrl=$UpdateUrl -p:PublishReadyToRun=true -o $publishDir
    if ($LASTEXITCODE) { throw "Publish failed." }
    & (Join-Path $PSScriptRoot "check-vcruntime.ps1") -Dir $publishDir

    $pack = @(
        "vpk", "pack",
        "--packId", $packId,
        "--packVersion", $Version,
        "--packDir", $publishDir,
        "--mainExe", "YrkEasyPdf.exe",
        "--packTitle", "YRK PDF",
        "--packAuthors", "YRK LAB",
        "--icon", "src\Yrk.PdfStudio.App\Assets\app.ico",
        "--runtime", $Runtime,
        "--outputDir", $releaseDir
        # No "--framework vcredist143": it made Setup ask for admin rights on PCs without it (B-052). The publish
        # step now copies the Visual C++ runtime next to the exe instead (see CopyVcRuntime in the app's .csproj).
    )
    if ($ReleaseNotes) { $pack += @("--releaseNotes", $ReleaseNotes) }
    if ($NoDelta) { $pack += @("--delta", "None") }

    if ($SignPfx) {
        if (-not $env:YRK_SIGN_PFX_PASSWORD) { throw "Set YRK_SIGN_PFX_PASSWORD to the password of $SignPfx." }
        $env:YRK_SIGN_PFX = (Resolve-Path $SignPfx).Path
        $env:YRK_SIGN_TIMESTAMP = if ($NoTimestamp) { "" } else { $TimestampUrl }
        $signer = Join-Path $PSScriptRoot "sign.ps1"
        # Passed through vpk's environment variables: Windows PowerShell mangles quotes in native arguments.
        $env:VPK_SIGN_TEMPLATE = "powershell -NoProfile -ExecutionPolicy Bypass -File `"$signer`" {{file}}"
        $env:VPK_SIGN_PARALLEL = "1"
        Write-Host "Signing with $SignPfx"
    }
    elseif ($AzureTrustedSigningMetadata) {
        $pack += @("--azureTrustedSignFile", (Resolve-Path $AzureTrustedSigningMetadata).Path)
        Write-Host "Signing with Azure Trusted Signing"
    }
    else {
        Write-Warning "Not code signed: Windows SmartScreen will warn people who download Setup.exe."
    }

    if ($repoUrl -and -not $NoDelta) {
        # The latest published release, so vpk can make a delta update from it (none yet on the first release).
        Write-Host "== Previous release from $repoUrl" -ForegroundColor Cyan
        . (Join-Path $PSScriptRoot 'release-draft-lib.ps1')
        $download = @("vpk", "download", "github", "--repoUrl", $repoUrl, "--outputDir", $releaseDir)
        if ((Invoke-ReleaseVpk -Arguments $download) -ne 0) {
            Write-Warning "No earlier release downloaded: this one will have no delta update."
        }
    }

    Write-Host "== Package" -ForegroundColor Cyan
    dotnet @pack
    if ($LASTEXITCODE) { throw "Packaging failed." }

    $signatures = @()
    if ($UpdateUrl) {
        Write-Host "== Sign the update" -ForegroundColor Cyan
        $package = Join-Path $releaseDir "$packId-$Version-full.nupkg"
        $signatures = @((Join-Path $releaseDir "$packId-$Version.sig"), (Join-Path $releaseDir "$packId-$Version.content.sig"))
        dotnet run --project $signerProject -c Release -- sign --private $UpdateKey --public $publicKey --package $package --id $packId --version $Version `
            --out $signatures[0] --content-out $signatures[1]
        if ($LASTEXITCODE) { throw "Signing the update failed." }
    }
}
finally {
    if ($askedForPassword) { Remove-Item Env:\YRK_UPDATE_KEY_PASSWORD -ErrorAction SilentlyContinue }
}

Write-Host "== Done" -ForegroundColor Green
Get-ChildItem $releaseDir | Where-Object { $_.Name -like "*$Version*" -or $_.Name -like "releases.*" -or $_.Name -like "RELEASES*" -or $_.Name -like "assets.*" } |
    Select-Object Name, @{ Name = "MB"; Expression = { [Math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
