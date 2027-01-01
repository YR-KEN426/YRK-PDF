# Builds every index.html under docs\release-repo\site-src, skipping directories beginning with _.
# Pages keep their relative paths in docs\release-repo\site.
# {{part:name}} inserts a shared fragment from _parts, {{include:file}} inlines source text (such as style.css),
# and {{release:field}} reads release metadata. {{root}} links back to the site root, {{alt}} links to the
# same page in the other language, and {{lang}} is the page language.
# {{img:path}} (pictures and videos) and {{font:path}} link to hashed files copied to site\assets for reuse across pages.
# Upload the whole site folder (pages, assets, guide) as docs/ of the releases repository.
#
#   powershell -ExecutionPolicy Bypass -File build\build-site.ps1
param([switch]$RequireStoreLink)

$ErrorActionPreference = "Stop"
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'export-privacy.ps1') -Check
if ($LASTEXITCODE -ne 0) { throw 'Privacy policy check failed. Run build\export-privacy.ps1 before building the site.' }
$root = Split-Path $PSScriptRoot -Parent
$source = Join-Path $root "docs\release-repo\site-src"
$site = Join-Path $root "docs\release-repo\site"
$utf8 = New-Object Text.UTF8Encoding $false
$parts = Join-Path $source '_parts'
$assetRoot = Join-Path $site 'assets'

# Replace only the generated assets. Refuse to recurse through a redirected output directory.
foreach ($directory in @($site, $assetRoot)) {
    $item = Get-Item -LiteralPath $directory -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Symlink or junction in site output path: $directory"
    }
}
if (Test-Path -LiteralPath $assetRoot) {
    $resolvedAssets = (Resolve-Path -LiteralPath $assetRoot).ProviderPath
    if ($resolvedAssets -ne [IO.Path]::GetFullPath($assetRoot)) {
        throw "Unexpected assets directory: $resolvedAssets"
    }
    Remove-Item -LiteralPath $resolvedAssets -Recurse -Force
}
New-Item -ItemType Directory -Force $assetRoot | Out-Null

# {{release:...}}: the latest published release, read from GitHub now (the pages themselves contact only Cloudflare's visit counter).
# Rebuild and upload the pages after every release so the version shown matches the download links.
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$latest = Invoke-RestMethod "https://api.github.com/repos/YR-KEN426/yrk-easy-pdf-release/releases/latest" -Headers @{ "User-Agent" = "YRK-build-site" }
$setup = @($latest.assets) | Where-Object { $_.name -like "*Setup.exe" } | Select-Object -First 1
$portable = @($latest.assets) | Where-Object { $_.name -like "*Portable.zip" } | Select-Object -First 1
$published = ([datetime]$latest.published_at).ToLocalTime()
$release = @{
    "version" = $latest.tag_name.TrimStart("v")
    "date-th" = $published.ToString("d MMM yyyy", [Globalization.CultureInfo]::GetCultureInfo("th-TH"))
    "date-en" = $published.ToString("d MMM yyyy", [Globalization.CultureInfo]::GetCultureInfo("en-GB"))
    "size"    = [math]::Round($setup.size / 1MB).ToString()
    "size-portable" = [math]::Round($portable.size / 1MB).ToString()
}
"Latest release: $($release.version), $($release.'date-en'), Setup $($release.size) MB"

# The user guide (built by build-guide.ps1) goes up with the pages, as docs/guide/ of the releases repository.
$guide = Join-Path $site "guide"
New-Item -ItemType Directory -Force $guide | Out-Null
Copy-Item (Join-Path $root "src\Yrk.PdfStudio.App\Assets\Guide\YRK-PDF-Guide-*.pdf") $guide
"Copied the user guide to $guide"

function Get-SitePages($directory) {
    Get-ChildItem -LiteralPath $directory -File -Force -Filter 'index.html'
    foreach ($child in Get-ChildItem -LiteralPath $directory -Directory -Force) {
        if ($child.Name -notlike '_*' -and -not ($child.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Get-SitePages $child.FullName
        }
    }
}

function Convert-FaqText([string]$markup) {
    $markup = [regex]::Replace($markup, '(?is)<(button|script|svg|style)\b[^>]*>.*?</\1\s*>', '')
    $markup = [regex]::Replace($markup, '(?is)<\/?(?:p|li|ul|ol|div|br|h[1-6])\b[^>]*>', ' ')
    $markup = [regex]::Replace($markup, '(?s)<[^>]+>', '')
    $markup = [Net.WebUtility]::HtmlDecode($markup)
    return ([regex]::Replace($markup, '\s+', ' ')).Trim()
}

function New-FaqJsonLd([string]$html) {
    $faq = [regex]::Match($html, '(?is)<section\b[^>]*\bid\s*=\s*["'']faq["''][^>]*>(.*?)</section\s*>')
    $entries = @([regex]::Matches($faq.Groups[1].Value, '(?is)<details\b[^>]*>(.*?)</details\s*>'))
    if (-not $faq.Success -or $entries.Count -eq 0) { throw 'FAQ token requires details in #faq' }
    $questions = @(
        foreach ($entry in $entries) {
            $body = $entry.Groups[1].Value
            $summary = [regex]::Match($body, '(?is)<summary\b[^>]*>(.*?)</summary\s*>')
            $questionMarkup = [regex]::Replace($summary.Groups[1].Value, '(?is)<span\b[^>]*\bclass\s*=\s*["''][^"'']*\bchev\b[^"'']*["''][^>]*>.*?</span\s*>', '')
            $question = Convert-FaqText $questionMarkup
            $answer = Convert-FaqText ($body.Remove($summary.Index, $summary.Length))
            if (-not $summary.Success -or -not $question -or -not $answer) { throw 'Empty FAQ question or answer' }
            [ordered]@{
                '@type' = 'Question'
                name = $question
                acceptedAnswer = [ordered]@{ '@type' = 'Answer'; text = $answer }
            }
        }
    )
    $schema = [ordered]@{ '@context' = 'https://schema.org'; '@type' = 'FAQPage'; mainEntity = $questions }
    $json = ConvertTo-Json -InputObject $schema -Depth 8
    return '<script type="application/ld+json">' + $json.Replace('<', '\u003c') + '</script>'
}

$assetUrls = @{}
$assetToken = '\{\{(font|img):([^}]+)\}\}'
$partToken = '\{\{part:([^}]+)\}\}'
$storeLinkPending = $false
$analyticsPending = $false
$builtUrls = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($file in Get-SitePages $source) {
    $page = $file.FullName.Substring($source.Length + 1).Replace('\', '/')
    $segments = $page.Split('/')
    $pageRoot = '../' * ($segments.Length - 1)
    $lang = 'th'
    $pageFolder = $page.Substring(0, $page.LastIndexOf('/') + 1)
    $alt = $pageRoot + 'en/' + $pageFolder
    if ($segments[0] -eq 'en') {
        $lang = 'en'
        $alt = $pageRoot + $pageFolder.Substring('en/'.Length)
    }

    $html = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
    for ($depth = 0; $depth -lt 5 -and $html -match $partToken; $depth++) {
        $html = [regex]::Replace($html, $partToken, {
            param($m)
            $part = Join-Path $parts $m.Groups[1].Value
            if (-not (Test-Path -LiteralPath $part -PathType Leaf)) { throw "Missing part: $part" }
            [IO.File]::ReadAllText($part, [Text.Encoding]::UTF8)
        })
    }
    if ($html -match $partToken) { throw "Part nesting exceeds 5 levels in ${page}: $($Matches[0])" }
    $html = [regex]::Replace($html, "\{\{include:([^}]+)\}\}", {
        param($m)
        [IO.File]::ReadAllText((Join-Path $source $m.Groups[1].Value), [Text.Encoding]::UTF8)
    })
    $html = [regex]::Replace($html, "\{\{release:([^}]+)\}\}", {
        param($m)
        $value = $release[$m.Groups[1].Value]
        if ($null -eq $value) { throw "Unknown release field: $($m.Groups[1].Value)" }
        $value
    })
    # {{home}} is this language's home page ({{root}} for Thai, {{root}}en/ for English).
    $homePage = if ($lang -eq 'en') { $pageRoot + 'en/' } else { $pageRoot }
    $html = $html.Replace('{{home}}', $homePage).Replace('{{root}}', $pageRoot).Replace('{{alt}}', $alt).Replace('{{lang}}', $lang)
    $html = [regex]::Replace($html, $assetToken, {
        param($m)
        $folder = 'img'
        $kind = 'picture'
        if ($m.Groups[1].Value -eq 'font') {
            $folder = 'fonts'
            $kind = 'font'
        }
        $path = $m.Groups[2].Value.Replace('\', '/')
        $key = "$folder/$path"
        if (-not $assetUrls.ContainsKey($key)) {
            $asset = Join-Path $source $key
            if (-not (Test-Path -LiteralPath $asset -PathType Leaf)) { throw "Missing ${kind}: $asset" }
            $hash = (Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash.Substring(0, 8).ToLowerInvariant()
            $extension = [IO.Path]::GetExtension($key)
            $hashedPath = $key.Insert($key.Length - $extension.Length, ".$hash")
            $destination = [IO.Path]::GetFullPath((Join-Path $assetRoot $hashedPath))
            if (-not $destination.StartsWith($assetRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
                throw "Asset path escapes the assets directory: $path"
            }
            New-Item -ItemType Directory -Force (Split-Path $destination) | Out-Null
            Copy-Item -LiteralPath $asset -Destination $destination
            $assetUrls[$key] = "assets/$hashedPath"
        }
        $pageRoot + $assetUrls[$key]
    })
    if ($html.Contains('{{faq:jsonld}}')) {
        $html = $html.Replace('{{faq:jsonld}}', (New-FaqJsonLd $html))
    }
    if ($html -match '(?s)\{\{.*?\}\}') { throw "Unresolved token in ${page}: $($Matches[0])" }
    $output = Join-Path $site $page
    New-Item -ItemType Directory -Force (Split-Path $output) | Out-Null
    [IO.File]::WriteAllText($output, $html, $utf8)
    [void]$builtUrls.Add("https://pdf.yrklab.com/$pageFolder")
    "Wrote $output ($([math]::Round((Get-Item $output).Length / 1KB)) KB)"
    if ($html.Contains('STORE_URL_PENDING')) { $storeLinkPending = $true }
    if ($html.Contains('ANALYTICS_TOKEN_PENDING')) { $analyticsPending = $true }
}

$sitemapPath = Join-Path $source 'sitemap.xml'
$sitemap = New-Object Xml.XmlDocument
$sitemap.Load($sitemapPath)
$namespaces = New-Object Xml.XmlNamespaceManager $sitemap.NameTable
$namespaces.AddNamespace('sm', 'http://www.sitemaps.org/schemas/sitemap/0.9')
$locations = $sitemap.SelectNodes('/sm:urlset/sm:url/sm:loc', $namespaces)
if ($locations.Count -eq 0) { throw 'No page URLs found in sitemap.xml' }
foreach ($location in $locations) {
    $url = $location.InnerText.Trim()
    if (-not $builtUrls.Contains($url)) { throw "Sitemap URL has no built page: $url" }
}
foreach ($name in @('sitemap.xml', 'robots.txt', 'llms.txt', 'og-th.jpg', 'og-en.jpg')) {
    Copy-Item -LiteralPath (Join-Path $source $name) -Destination $site
}

if ($analyticsPending) { Write-Warning 'Visit counter token not set yet: do not upload' }

if ($storeLinkPending) {
    Write-Warning 'Store link not set yet: do not upload'
    if ($RequireStoreLink) { exit 1 }
}
