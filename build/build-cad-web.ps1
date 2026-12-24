<#
  Builds the drawing converter for the web version and puts it in the yrk-pdf-web repo.
  Commit the source here first: SOURCE.json names the commit the files were built from.
#>
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
# Files are deleted there, so it must be the right folder.
$Destination = [IO.Path]::GetFullPath($Destination).TrimEnd('\')
$package = Join-Path (Split-Path (Split-Path $Destination)) 'package.json'
if ($Destination -notmatch '\\vendor\\cad$' -or -not (Test-Path -LiteralPath $package) -or (Get-Content -LiteralPath $package -Raw | ConvertFrom-Json).name -ne 'yrk-pdf-web') {
    throw 'The destination must be the vendor\cad folder of yrk-pdf-web.'
}
$output = Join-Path ([IO.Path]::GetTempPath()) ('yrk-cad-web-' + [guid]::NewGuid())
try {
    dotnet publish (Join-Path $PSScriptRoot 'cad-web/Yrk.CadWeb.csproj') -c Release -o $output --nologo -v quiet
    if ($LASTEXITCODE) { throw 'The build failed.' }
    New-Item -ItemType Directory -Force $Destination | Out-Null
    # Only what the last build put there goes away.
    $source = Join-Path $Destination 'SOURCE.json'
    if (Test-Path -LiteralPath $source) {
        (Get-Content -LiteralPath $source -Raw | ConvertFrom-Json).sha256.PSObject.Properties.Name | Split-Path -Leaf |
            ForEach-Object { Join-Path $Destination $_ } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
            ForEach-Object { Remove-Item -LiteralPath $_ }
    }
    Copy-Item (Join-Path $output 'wwwroot/_framework/*') $Destination
    # The site shows these with its other licences.
    $licenses = Join-Path $Destination 'licenses'
    New-Item -ItemType Directory -Force $licenses | Out-Null
    Copy-Item (Join-Path $root 'licenses/acadsharp.txt'), (Join-Path $root 'licenses/csutilities.txt') $licenses
    Copy-Item (Join-Path $root 'LICENSE') (Join-Path $licenses 'yrk-pdf.txt')
    Copy-Item (Join-Path $root 'NOTICE') (Join-Path $licenses 'yrk-pdf-notice.txt')
    $properties = (dotnet msbuild (Join-Path $PSScriptRoot 'cad-web/Yrk.CadWeb.csproj') -getProperty:BundledNETCoreAppPackageVersion -getProperty:NuGetPackageRoot | Out-String | ConvertFrom-Json).Properties
    $version = $properties.BundledNETCoreAppPackageVersion
    $package = Join-Path $properties.NuGetPackageRoot "microsoft.netcore.app.runtime.mono.browser-wasm/$version"
    Copy-Item (Join-Path $package 'LICENSE.TXT') (Join-Path $licenses 'dotnet.txt')
    Copy-Item (Join-Path $package 'THIRD-PARTY-NOTICES.TXT') (Join-Path $licenses 'dotnet-notices.txt')
    $changed = git -C $root status --porcelain -- src/Yrk.PdfStudio.Core build/cad-web
    $files = [ordered]@{}
    Get-ChildItem $Destination -File | Where-Object { $_.Name -match '\.(wasm|js)$' } | Sort-Object Name |
        ForEach-Object { $files[$_.Name] = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    $json = [ordered]@{
        repository = 'https://github.com/YR-KEN426/YRK-PDF'
        commit = (git -C $root rev-parse HEAD) + $(if ($changed) { ' with changes' })
        sdk = "$(dotnet --version)"
        runtime = $version
        sha256 = $files
    } | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path (Resolve-Path $Destination) 'SOURCE.json'), $json.Replace("`r`n", "`n") + "`n")
}
finally {
    if (Test-Path $output) { Remove-Item -Recurse -Force $output }
}
