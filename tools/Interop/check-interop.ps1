[CmdletBinding()]
param(
    [string]$PdfDir,
    [string]$ETaxPdf,
    [string]$XsdDir,
    [string]$XmlPath,
    [string]$Password,
    [string]$QpdfPath,
    [string]$VeraPdfPath
)

$ErrorActionPreference = 'Stop'
$results = New-Object 'System.Collections.Generic.List[object]'
$interopRoot = $PSScriptRoot

function Add-Result([string]$Check, [string]$Target, [string]$Result, [string]$Detail) {
    $script:results.Add([pscustomobject]@{ Check=$Check; Target=$Target; Result=$Result; Detail=$Detail })
}

function Resolve-Program([string]$ExplicitPath, [string]$CommandName) {
    if ($ExplicitPath) {
        if (Test-Path -LiteralPath $ExplicitPath -PathType Leaf) { return (Resolve-Path -LiteralPath $ExplicitPath).Path }
        return $null
    }
    $found = Get-Command $CommandName -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.Source }
    return $null
}

function Get-XmlDocumentKind([string]$Path) {
    try {
        $settings = New-Object System.Xml.XmlReaderSettings
        $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $settings.XmlResolver = $null
        $reader = [System.Xml.XmlReader]::Create($Path, $settings)
        try {
            while ($reader.Read()) {
                if ($reader.NodeType -eq [System.Xml.XmlNodeType]::Element) {
                    if ($reader.LocalName -match 'Debit|Credit|Note') { return 'DebitCreditNote' }
                    if ($reader.LocalName -match 'TaxInvoice|Invoice') { return 'TaxInvoice' }
                }
            }
        } finally { $reader.Dispose() }
    } catch { return $null }
    return $null
}

function Test-XmlAgainstSchema([string]$Xml, [string]$SchemaDirectory, [string]$Kind) {
    if (-not $Kind) { Add-Result 'XML schema' $Xml 'SKIPPED' 'Cannot determine document kind'; return }
    $schemaName = if ($Kind -eq 'TaxInvoice') { 'TaxInvoice_CrossIndustryInvoice_2p0.xsd' } else { 'DebitCreditNote_CrossIndustryInvoice_2p0.xsd' }
    if (-not $SchemaDirectory -or -not (Test-Path -LiteralPath $SchemaDirectory -PathType Container)) {
        Add-Result 'XML schema' $Xml 'SKIPPED' 'Schema directory unavailable'; return
    }
    $schemaFiles = @(Get-ChildItem -LiteralPath $SchemaDirectory -Filter $schemaName -File -Recurse -ErrorAction SilentlyContinue)
    if ($schemaFiles.Count -ne 1) {
        Add-Result 'XML schema' $Xml 'SKIPPED' "Expected one $schemaName; found $($schemaFiles.Count)"; return
    }
    try {
        $errors = New-Object 'System.Collections.Generic.List[string]'
        $schemas = New-Object System.Xml.Schema.XmlSchemaSet
        $schemas.XmlResolver = New-Object System.Xml.XmlUrlResolver
        $schemaHandler = [System.Xml.Schema.ValidationEventHandler]{ param($sender, $evt) $errors.Add($evt.Message) }
        $schemas.add_ValidationEventHandler($schemaHandler)
        # PowerShell turns $null into '' for a string parameter; NullString keeps the schema's own namespace.
        $null = $schemas.Add([NullString]::Value, $schemaFiles[0].FullName)
        $schemas.Compile()
        $settings = New-Object System.Xml.XmlReaderSettings
        $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $settings.XmlResolver = $null
        $settings.ValidationType = [System.Xml.ValidationType]::Schema
        $settings.Schemas = $schemas
        $settings.ValidationFlags = $settings.ValidationFlags -bor [System.Xml.Schema.XmlSchemaValidationFlags]::ReportValidationWarnings
        $settings.add_ValidationEventHandler($schemaHandler)
        $reader = [System.Xml.XmlReader]::Create($Xml, $settings)
        try { while ($reader.Read()) { } } finally { $reader.Dispose() }
        if ($errors.Count) { Add-Result 'XML schema' $Xml 'FAIL' (($errors -join ' | ') -replace '[\r\n]+',' ') }
        else { Add-Result 'XML schema' $Xml 'PASS' "Valid against $schemaName" }
    } catch { Add-Result 'XML schema' $Xml 'FAIL' (($_.Exception.Message) -replace '[\r\n]+',' ') }
}

$qpdf = Resolve-Program $QpdfPath 'qpdf'
if (-not $PdfDir -or -not (Test-Path -LiteralPath $PdfDir -PathType Container)) {
    Add-Result 'qpdf --check' $(if ($PdfDir) {$PdfDir} else {'PDF directory'}) 'SKIPPED' 'PDF directory unavailable'
} elseif (-not $qpdf) {
    Add-Result 'qpdf --check' $PdfDir 'SKIPPED' 'qpdf not found'
} else {
    $pdfFiles = @(Get-ChildItem -LiteralPath $PdfDir -Filter '*.pdf' -File -Recurse)
    if (-not $pdfFiles.Count) { Add-Result 'qpdf --check' $PdfDir 'SKIPPED' 'No PDF files found' }
    foreach ($pdf in $pdfFiles) {
        try {
            $args = @('--check')
            if ($Password) { $args += @('--password=' + $Password) }
            $args += $pdf.FullName
            $output = & $qpdf @args 2>&1
            if ($LASTEXITCODE -eq 0) { Add-Result 'qpdf --check' $pdf.Name 'PASS' 'PDF structure check passed' }
            else { Add-Result 'qpdf --check' $pdf.Name 'FAIL' ("Exit ${LASTEXITCODE}: " + (($output -join ' ') -replace '[\r\n]+',' ')) }
        } catch { Add-Result 'qpdf --check' $pdf.Name 'FAIL' (($_.Exception.Message) -replace '[\r\n]+',' ') }
    }
}

$vera = Resolve-Program $VeraPdfPath 'verapdf'
if (-not $ETaxPdf -or -not (Test-Path -LiteralPath $ETaxPdf -PathType Leaf)) {
    Add-Result 'veraPDF PDF/A-3U' $(if ($ETaxPdf) {$ETaxPdf} else {'e-Tax PDF'}) 'SKIPPED' 'e-Tax PDF unavailable'
} elseif (-not $vera) {
    Add-Result 'veraPDF PDF/A-3U' (Split-Path -Leaf $ETaxPdf) 'SKIPPED' 'veraPDF not found'
} else {
    try {
        $output = & $vera --flavour 3u --format text $ETaxPdf 2>&1
        if ($LASTEXITCODE -eq 0) { Add-Result 'veraPDF PDF/A-3U' (Split-Path -Leaf $ETaxPdf) 'PASS' (($output -join ' ') -replace '[\r\n]+',' ') }
        else { Add-Result 'veraPDF PDF/A-3U' (Split-Path -Leaf $ETaxPdf) 'FAIL' ("Exit ${LASTEXITCODE}: " + (($output -join ' ') -replace '[\r\n]+',' ')) }
    } catch { Add-Result 'veraPDF PDF/A-3U' (Split-Path -Leaf $ETaxPdf) 'FAIL' (($_.Exception.Message) -replace '[\r\n]+',' ') }
}

if ($XmlPath) {
    if (Test-Path -LiteralPath $XmlPath -PathType Leaf) {
        $kind = Get-XmlDocumentKind $XmlPath
        Test-XmlAgainstSchema $XmlPath $XsdDir $kind
    } else { Add-Result 'XML schema' $XmlPath 'SKIPPED' 'XML file unavailable' }
} elseif ($ETaxPdf) {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $dotnet) {
        Add-Result 'XML schema' (Split-Path -Leaf $ETaxPdf) 'SKIPPED' 'dotnet not found; cannot extract embedded XML'
    } else {
        $extractor = Join-Path $interopRoot 'ExtractEmbedded/ExtractEmbedded.csproj'
        $temp = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
        try {
            New-Item -ItemType Directory -Path $temp | Out-Null
            $output = & $dotnet.Source run --project $extractor --configuration Release -- $ETaxPdf $temp 2>&1
            if ($LASTEXITCODE -ne 0) {
                Add-Result 'XML extraction' (Split-Path -Leaf $ETaxPdf) 'FAIL' (($output -join ' ') -replace '[\r\n]+',' ')
            } else {
                $xmlFiles = @(Get-ChildItem -LiteralPath $temp -Filter 'embedded-*.xml' -File | Sort-Object Name)
                if (-not $xmlFiles.Count) {
                    Add-Result 'XML extraction' (Split-Path -Leaf $ETaxPdf) 'FAIL' 'e-Tax PDF ไม่มี XML แนบ'
                } else {
                    foreach ($xmlFile in $xmlFiles) {
                        $kind = Get-XmlDocumentKind $xmlFile.FullName
                        if (-not $kind) { Add-Result 'XML extraction' $xmlFile.Name 'FAIL' 'Embedded attachment is not readable XML'; continue }
                        Add-Result 'XML extraction' $xmlFile.Name 'PASS' 'Extracted readable XML attachment'
                        Test-XmlAgainstSchema $xmlFile.FullName $XsdDir $kind
                    }
                }
            }
        } catch {
            Add-Result 'XML extraction' (Split-Path -Leaf $ETaxPdf) 'FAIL' (($_.Exception.Message) -replace '[\r\n]+',' ')
        } finally {
            if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
        }
    }
} else {
    Add-Result 'XML schema' 'XML input' 'SKIPPED' 'Pass -XmlPath or -ETaxPdf with extractable XML'
}

$results | Format-Table -Property Check,Target,Result,Detail -AutoSize -Wrap | Out-String -Width 240 | Write-Output
if (@($results | Where-Object { $_.Result -eq 'FAIL' }).Count) { exit 1 }
exit 0
