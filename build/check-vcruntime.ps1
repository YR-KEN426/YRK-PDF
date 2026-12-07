# Checks that a published app folder carries the Visual C++ runtime that Tesseract (OCR) needs, next to the exe and
# with Microsoft's own valid signature (B-052: the app ships it app-local instead of installing vcredist).
param([Parameter(Mandatory = $true)][string]$Dir)
$ErrorActionPreference = "Stop"

foreach ($name in "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll") {
    $path = Join-Path $Dir $name
    if (-not (Test-Path -LiteralPath $path)) { throw "Visual C++ runtime missing from ${Dir}: $name (B-052)." }
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    if ($signature.Status -ne "Valid" -or $signature.SignerCertificate.Subject -notmatch '\bO=Microsoft Corporation\b') {
        throw "$name is not validly signed by Microsoft ($($signature.Status), $($signature.SignerCertificate.Subject))."
    }
    $version = (Get-Item -LiteralPath $path).VersionInfo.FileVersion
    Write-Host "Visual C++ runtime: $name $version"
}
