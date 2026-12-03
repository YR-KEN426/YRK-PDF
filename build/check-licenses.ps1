#Requires -Version 5.1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$projects = @('src/Yrk.PdfStudio.App', 'src/Yrk.PdfStudio.Core')
$restoreFolder = 'obj/license-check-' + [guid]::NewGuid().ToString('N')
$allowedLicenses = @('MIT', 'Apache-2.0', 'BSD-2-Clause', 'BSD-3-Clause', 'OFL-1.1',
    'MS-PL', 'Zlib', 'Unlicense', 'BSL-1.0')
# The Windows SDK pack supplies two managed runtime assemblies under Microsoft's SDK terms.
$allowedMicrosoftLicenses = @{ 'Microsoft.Windows.SDK.NET.Ref' = 'LicenseRef-Microsoft-Windows-SDK' }
$previousExtensionsPath = $env:MSBuildProjectExtensionsPath
$previousStore = $env:YrkStore

function Check-PackageLicense {
    param([string]$Id, [string]$Version, [string]$Source)

    if (-not $Id -or -not $Version) {
        throw "Missing package ID or resolved version ($Source)."
    }

    $packageEntry = $allowlist.PSObject.Properties[$Id]
    $versionEntry = $null
    if ($packageEntry) {
        $versionEntry = $packageEntry.Value.PSObject.Properties[$Version]
    }
    if (-not $versionEntry) {
        throw "$Id $Version is missing from build/license-allowlist.json ($Source)."
    }

    $license = $versionEntry.Value
    if ($license -isnot [string] -or
        ($allowedLicenses -cnotcontains $license -and $allowedMicrosoftLicenses[$Id] -cne $license)) {
        throw "$Id $Version has a disallowed license '$license' ($Source)."
    }
    $variantPackages["$Id/$Version"] = $true
    $allPackages["$Id/$Version"] = $true
}

$exitCode = 0
Push-Location -LiteralPath $root
try {
    $allowlist = Get-Content -LiteralPath 'build/license-allowlist.json' -Encoding UTF8 -Raw | ConvertFrom-Json
    $allPackages = @{}
    $counts = @{}
    $env:MSBuildProjectExtensionsPath = "$restoreFolder/"
    $publishProperties = @('-p:Configuration=Release', '-p:RuntimeIdentifier=win-x64',
        '-p:SelfContained=true', '-p:PublishReadyToRun=true')

    foreach ($variant in @('GitHub', 'Store')) {
        $env:YrkStore = if ($variant -eq 'Store') { 'true' } else { 'false' }
        $storeProperty = "-p:YrkStore=$env:YrkStore"
        $variantPackages = @{}
        # Restoring App also restores Core. The list command has no MSBuild property option.
        $restoreOutput = & dotnet restore $projects[0] @publishProperties $storeProperty '-p:NuGetAudit=false' --verbosity quiet
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet restore failed for $variant (exit $LASTEXITCODE). $($restoreOutput -join ' ')"
        }

        foreach ($project in $projects) {
            $source = "$variant / $project"
            $output = & dotnet list $project package --include-transitive --format json --no-restore
            if ($LASTEXITCODE -ne 0) {
                throw "dotnet list failed for $source (exit $LASTEXITCODE). $($output -join ' ')"
            }
            $inventory = ($output -join "`n") | ConvertFrom-Json
            if (-not $inventory.projects -or -not $inventory.projects[0].frameworks) {
                throw "dotnet list returned no project frameworks for $source."
            }
            foreach ($listedProject in $inventory.projects) {
                foreach ($framework in $listedProject.frameworks) {
                    foreach ($package in $framework.topLevelPackages) {
                        Check-PackageLicense $package.id $package.resolvedVersion $source
                    }
                    foreach ($package in $framework.transitivePackages) {
                        Check-PackageLicense $package.id $package.resolvedVersion $source
                    }
                }
            }
        }

        # Self-contained publish also copies SDK-resolved packs absent from dotnet list.
        # This target resolves the copy list without compiling or packaging the app.
        $arguments = @('-t:_ComputeResolvedCopyLocalPublishAssets', '-getItem:_ResolvedCopyLocalPublishAssets')
        $output = & dotnet msbuild $projects[0] -nologo @publishProperties $storeProperty @arguments
        if ($LASTEXITCODE -ne 0) {
            throw "MSBuild could not resolve publish assets for $variant (exit $LASTEXITCODE). $($output -join ' ')"
        }
        $assets = (($output -join "`n") | ConvertFrom-Json).Items._ResolvedCopyLocalPublishAssets
        if (-not $assets) {
            throw "MSBuild returned no publish assets for $variant."
        }
        $assetPackages = $assets | Where-Object NuGetPackageId |
            Group-Object NuGetPackageId, NuGetPackageVersion
        foreach ($group in $assetPackages) {
            $asset = $group.Group[0]
            Check-PackageLicense $asset.NuGetPackageId $asset.NuGetPackageVersion "$variant / publish assets"
        }

        if ($variant -eq 'GitHub') {
            # The tool stays on the build machine; its installer and updater binaries ship.
            $tools = Get-Content -LiteralPath 'dotnet-tools.json' -Encoding UTF8 -Raw | ConvertFrom-Json
            Check-PackageLicense 'vpk' $tools.tools.vpk.version 'GitHub / installer and updater'
        }
        $counts[$variant] = $variantPackages.Count
    }
    Write-Host "License check passed: $($allPackages.Count) unique package versions (GitHub: $($counts.GitHub); Store: $($counts.Store))."
}
catch {
    [Console]::Error.WriteLine("License check failed: $($_.Exception.Message)")
    $exitCode = 1
}
finally {
    $env:MSBuildProjectExtensionsPath = $previousExtensionsPath
    $env:YrkStore = $previousStore
    foreach ($project in $projects) {
        $projectPath = [IO.Path]::GetFullPath((Join-Path $root $project))
        $restorePath = [IO.Path]::GetFullPath((Join-Path $projectPath $restoreFolder))
        if ($restorePath.StartsWith($projectPath + '\', [StringComparison]::OrdinalIgnoreCase) -and
            (Test-Path -LiteralPath $restorePath)) {
            Remove-Item -LiteralPath $restorePath -Recurse -Force
        }
    }
    Pop-Location
}
exit $exitCode
