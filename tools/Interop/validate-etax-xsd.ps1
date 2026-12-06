# Validates e-Tax XML (extracted from YRK PDFs, e.g. qpdf --show-attachment) against the ETDA 2.0 XSD.
# Schema: git clone https://gitlab.com/etdath-teda-schema/teda-objects/common/e-tax-invoice-receipt.git, then -SchemaDir <clone>\ETDA\data\standard
# Supply both -SaxonDir and -SchXsltDir to also check ETDA Schematron (.sch) rules.
param(
    [string]$SchemaDir,
    [string]$XmlDir,
    [string]$SaxonDir,
    [string]$SchXsltDir
)
$ErrorActionPreference = 'Stop'
$checkSchematron = $SaxonDir -and $SchXsltDir
if (($SaxonDir -or $SchXsltDir) -and -not $checkSchematron) {
    throw 'Supply both -SaxonDir and -SchXsltDir to enable Schematron.'
}

function Invoke-SaxonTransform {
    param([string[]]$TransformArguments)

    & $java -cp $classPath net.sf.saxon.Transform @TransformArguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Saxon failed with exit code ${LASTEXITCODE}: $($TransformArguments -join ' ')"
    }
}

$compiledRules = @{}
function Get-CompiledSchematron {
    param([string]$RootName)

    if (-not $compiledRules.ContainsKey($RootName)) {
        $ruleName = $RootName -creplace '_CrossIndustryInvoice$', ''
        $rulePath = Join-Path $SchemaDir "${ruleName}_Schematron_2p0.sch"
        $stylesheet = $null
        if ($ruleName -ne $RootName -and (Test-Path -LiteralPath $rulePath -PathType Leaf)) {
            $rulePath = (Get-Item -LiteralPath $rulePath).FullName
            $stylesheet = Join-Path $workDir "$ruleName.xsl"
            Invoke-SaxonTransform @("-s:$rulePath", "-xsl:$pipeline", "-o:$stylesheet",
                'schxslt.compile.default-query-binding=xslt2')
        }
        $compiledRules[$RootName] = $stylesheet
    }
    return $compiledRules[$RootName]
}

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

$workDir = $null
if ($checkSchematron) {
    $java = (Get-Command java -CommandType Application).Source
    $saxonJar = (Get-Item -LiteralPath (Join-Path $SaxonDir 'Saxon-HE-13.1.jar')).FullName
    $resolverJar = (Get-Item -LiteralPath (Join-Path $SaxonDir 'xmlresolver-6.1.0.jar')).FullName
    $classPath = "$saxonJar;$resolverJar"
    $pipeline = (Get-Item -LiteralPath (Join-Path $SchXsltDir 'xslt/2.0/pipeline-for-svrl.xsl')).FullName
    $workDir = Join-Path ([IO.Path]::GetTempPath()) ("yrk-etax-" + [guid]::NewGuid())
    [void](New-Item -ItemType Directory -Path $workDir)
    $svrlPath = Join-Path $workDir 'result.svrl'
}

$xsdPass = $xsdFail = $schPass = $schFail = 0
$xsdLabel = ''
if ($checkSchematron) {
    $xsdLabel = 'XSD '
}

try {
    foreach ($x in Get-ChildItem $XmlDir -Filter '*.xml') {
        $doc = New-Object System.Xml.XmlDocument
        $doc.Load($x.FullName)
        $ns = $doc.DocumentElement.NamespaceURI
        if (-not $sets.ContainsKey($ns)) {
            "${xsdLabel}NOSCHEMA $($x.Name) $ns"
            $xsdFail++
        } else {
            $doc.Schemas = $sets[$ns]
            $errs = New-Object System.Collections.ArrayList
            $doc.Validate({ param($s, $e) [void]$errs.Add("$($e.Severity): $($e.Message)") })
            if ($errs.Count -eq 0) {
                $xsdPass++
                if ($checkSchematron) { "XSD PASS $($x.Name)" }
            } else {
                $xsdFail++
                "${xsdLabel}FAIL $($x.Name)"
                $errs | Select-Object -First 5 | ForEach-Object { "   $_" }
            }
        }

        if (-not $checkSchematron) { continue }

        $rootName = $doc.DocumentElement.LocalName
        $stylesheet = Get-CompiledSchematron $rootName
        if (-not $stylesheet) {
            $schFail++
            "Schematron FAIL $($x.Name) (no rules for $rootName)"
            continue
        }

        Invoke-SaxonTransform @("-s:$($x.FullName)", "-xsl:$stylesheet", "-o:$svrlPath")
        $report = New-Object System.Xml.XmlDocument
        $report.Load($svrlPath)
        $svrl = New-Object System.Xml.XmlNamespaceManager $report.NameTable
        $svrl.AddNamespace('svrl', 'http://purl.oclc.org/dsdl/svrl')
        $violations = $report.SelectNodes('//svrl:failed-assert | //svrl:successful-report', $svrl)
        if ($violations.Count -eq 0) {
            $schPass++
            "Schematron PASS $($x.Name)"
        } else {
            $schFail++
            "Schematron FAIL $($x.Name) ($($violations.Count) violations)"
            $violations | Select-Object -First 5 | ForEach-Object {
                $message = $_.SelectSingleNode('svrl:text', $svrl).InnerText -replace '\s+', ' '
                $ruleId = $_.GetAttribute('id')
                if ($ruleId) { $message = "${ruleId}: $message" }
                "   $($message.Trim())"
            }
        }
    }
} finally {
    if ($workDir) {
        Get-ChildItem -LiteralPath $workDir -File | Remove-Item
        Remove-Item -LiteralPath $workDir
    }
}

"${xsdLabel}PASS $xsdPass / FAIL $xsdFail"
if ($checkSchematron) {
    "Schematron PASS $schPass / FAIL $schFail"
}
