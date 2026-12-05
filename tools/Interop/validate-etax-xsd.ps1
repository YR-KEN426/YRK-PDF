# Validates e-Tax XML (extracted from YRK PDFs, e.g. qpdf --show-attachment) against the ETDA 2.0 XSD.
# Schema: git clone https://gitlab.com/etdath-teda-schema/teda-objects/common/e-tax-invoice-receipt.git, then -SchemaDir <clone>\ETDA\data\standard
# Schematron (.sch) rules are not checked here.
param([string]$SchemaDir, [string]$XmlDir)
$ErrorActionPreference = 'Stop'
$roots = Get-ChildItem $SchemaDir -Filter '*_CrossIndustryInvoice_2p0.xsd'
$sets = @{}
foreach ($r in $roots) {
    $set = New-Object System.Xml.Schema.XmlSchemaSet
    $set.XmlResolver = New-Object System.Xml.XmlUrlResolver
    $rs = New-Object System.Xml.XmlReaderSettings
    $rs.DtdProcessing = 'Ignore'
    $reader = [System.Xml.XmlReader]::Create($r.FullName, $rs)
    $schema = [System.Xml.Schema.XmlSchema]::Read($reader, $null)
    $reader.Close()
    $schema.SourceUri = (New-Object Uri $r.FullName).AbsoluteUri
    [void]$set.Add($schema)
    $set.Compile()
    $sets[$schema.TargetNamespace] = $set
}
"Schemas loaded: " + ($sets.Keys -join ', ')
$pass = 0; $fail = 0
foreach ($x in Get-ChildItem $XmlDir -Filter '*.xml') {
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($x.FullName)
    $ns = $doc.DocumentElement.NamespaceURI
    if (-not $sets.ContainsKey($ns)) { "NOSCHEMA $($x.Name) $ns"; $fail++; continue }
    $doc.Schemas = $sets[$ns]
    $errs = New-Object System.Collections.ArrayList
    $doc.Validate({ param($s, $e) [void]$errs.Add("$($e.Severity): $($e.Message)") })
    if ($errs.Count -eq 0) { $pass++ } else { $fail++; "FAIL $($x.Name)"; $errs | Select-Object -First 5 | ForEach-Object { "   $_" } }
}
"PASS $pass / FAIL $fail"
