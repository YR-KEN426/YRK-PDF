# Builds the user guide PDFs from docs\guide (th.html, en.html) with Microsoft Edge (headless, Print to PDF):
#   -> src\Yrk.PdfStudio.App\Assets\Guide\YRK-PDF-Guide-th.pdf and -en.pdf (shipped with the program, opened from Help)
# {{version}} in the pages becomes the version in Directory.Build.props. Rebuild before each release.
#
#   powershell -ExecutionPolicy Bypass -File build\build-guide.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$source = Join-Path $root "docs\guide"
$target = Join-Path $root "src\Yrk.PdfStudio.App\Assets\Guide"
$utf8 = New-Object Text.UTF8Encoding $false

$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw "Microsoft Edge was not found." }

$core = Join-Path $root "src\Yrk.PdfStudio.Core"
$project = [xml][IO.File]::ReadAllText((Join-Path $core "Yrk.PdfStudio.Core.csproj"))
$package = $project.Project.ItemGroup.PackageReference | Where-Object { $_.Include -eq "bblanchon.PDFium.Win32" }
$architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
$nativePath = "bblanchon.pdfium.win32\$($package.Version)\runtimes\win-$architecture\native\pdfium.dll"
$assets = Join-Path $core "obj\project.assets.json"
$packageFolders = @($env:NUGET_PACKAGES)
if (Test-Path -LiteralPath $assets) {
    $packageFolders += (Get-Content -LiteralPath $assets -Raw | ConvertFrom-Json).packageFolders.PSObject.Properties.Name
}
$packageFolders += Join-Path $env:USERPROFILE ".nuget\packages"
$pdfium = $packageFolders | Where-Object { $_ } | ForEach-Object { Join-Path $_ $nativePath } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $pdfium) { throw "PDFium for win-$architecture was not found in the local NuGet cache. The guide build uses the existing Core package $($package.Version)." }
$pdfium = (Resolve-Path -LiteralPath $pdfium).ProviderPath

# Use the same native PDFium package as Core. Edge writes HTML fragment IDs as PDF named destinations.
if (-not ("GuidePdf" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class GuidePdf
{
    private const string Pdfium = @"$pdfium";

    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern void FPDF_InitLibrary();
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern void FPDF_DestroyLibrary();
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, IntPtr password);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern void FPDF_CloseDocument(IntPtr document);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr FPDF_GetNamedDestByName(IntPtr document, byte[] name);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr destination);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr bookmark);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr FPDFBookmark_GetNextSibling(IntPtr document, IntPtr bookmark);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] private static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] private static extern void FPDFText_ClosePage(IntPtr textPage);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl)] private static extern int FPDFText_CountChars(IntPtr textPage);
    [DllImport(Pdfium, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int FPDFText_GetText(IntPtr textPage, int start, int count, [Out] char[] text);

    public static string ReadPageText(IntPtr document, int index)
    {
        IntPtr page = FPDF_LoadPage(document, index);
        if (page == IntPtr.Zero) throw new InvalidOperationException("Could not load PDF page " + (index + 1));
        try
        {
            IntPtr text = FPDFText_LoadPage(page);
            if (text == IntPtr.Zero) throw new InvalidOperationException("Could not read PDF page " + (index + 1));
            try
            {
                int count = FPDFText_CountChars(text);
                if (count <= 0) return String.Empty;
                char[] buffer = new char[count + 1];
                int length = FPDFText_GetText(text, 0, count, buffer);
                return new String(buffer, 0, Math.Max(0, length - 1));
            }
            finally { FPDFText_ClosePage(text); }
        }
        finally { FPDF_ClosePage(page); }
    }
}
"@
}

function Get-HeadingKey($text) {
    # Ignore line wrapping, glyph spacing and decorative symbols such as the bookmark emoji.
    # PDFium may return half of an emoji or a noncharacter, which Normalize refuses.
    $text = $text -replace '[\uD800-\uDFFF\uFFFE\uFFFF]', ''
    return ($text.Normalize([Text.NormalizationForm]::FormKC) -replace '[^\p{L}\p{M}\p{N}]', '')
}

function Get-GuidePages($pdf, $headings, $minimumOutlineCount = 0) {
    $data = [IO.File]::ReadAllBytes($pdf)
    # PDFium borrows the byte buffer until the document closes.
    $buffer = [Runtime.InteropServices.GCHandle]::Alloc($data, [Runtime.InteropServices.GCHandleType]::Pinned)
    $document = [IntPtr]::Zero
    try {
        $document = [GuidePdf]::FPDF_LoadMemDocument($buffer.AddrOfPinnedObject(), $data.Length, [IntPtr]::Zero)
        if ($document -eq [IntPtr]::Zero) { throw "PDFium could not open $pdf" }
        if ($minimumOutlineCount -gt 0) {
            # Edge nests the chapters under the document title, so count every bookmark in the tree.
            $bookmarks = New-Object 'System.Collections.Generic.HashSet[System.IntPtr]'
            $pending = New-Object 'System.Collections.Generic.Stack[System.IntPtr]'
            $pending.Push([IntPtr]::Zero)
            while ($pending.Count -gt 0) {
                $parent = $pending.Pop()
                $bookmark = [GuidePdf]::FPDFBookmark_GetFirstChild($document, $parent)
                while ($bookmark -ne [IntPtr]::Zero) {
                    if (-not $bookmarks.Add($bookmark)) { throw "PDF outline has a repeated bookmark in $pdf" }
                    $pending.Push($bookmark)
                    $bookmark = [GuidePdf]::FPDFBookmark_GetNextSibling($document, $bookmark)
                }
            }
            if ($bookmarks.Count -lt $minimumOutlineCount) {
                throw "PDF outline has $($bookmarks.Count) bookmarks, expected at least $minimumOutlineCount for the TOC in $pdf"
            }
        }
        $pages = @{}
        $pageText = @{}
        foreach ($id in $headings.psbase.Keys) {
            $name = $utf8.GetBytes($id + [char]0)
            $destination = [GuidePdf]::FPDF_GetNamedDestByName($document, $name)
            if ($destination -eq [IntPtr]::Zero) { throw "Missing PDF destination '#$id' in $pdf" }
            $index = [GuidePdf]::FPDFDest_GetDestPageIndex($document, $destination)
            if ($index -lt 0) { throw "PDF destination '#$id' has no page in $pdf" }
            if (-not $pageText.ContainsKey($index)) {
                $pageText[$index] = Get-HeadingKey ([GuidePdf]::ReadPageText($document, $index))
            }
            if (-not $pageText[$index].Contains($headings[$id])) {
                throw "Heading '#$id' was not found on PDF page $($index + 1) in $pdf"
            }
            $pages[$id] = $index + 1
        }
        return $pages
    }
    finally {
        if ($document -ne [IntPtr]::Zero) { [GuidePdf]::FPDF_CloseDocument($document) }
        $buffer.Free()
    }
}

function Print-Guide($page, $pdf, $html) {
    [IO.File]::WriteAllText($page, $html, $utf8)
    $url = ([Uri]$page).AbsoluteUri
    $edgeArgs = @("--headless", "--disable-gpu", "--no-first-run", "--user-data-dir=`"$profile`"", "--no-pdf-header-footer",
        "--disable-background-networking", "--disable-component-update", "--run-all-compositor-stages-before-draw",
        "--virtual-time-budget=10000", "--generate-pdf-document-outline", "--print-to-pdf=`"$pdf`"", $url)
    $process = Start-Process -FilePath $edge -ArgumentList $edgeArgs -Wait -WindowStyle Hidden -PassThru
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $pdf -PathType Leaf)) {
        throw "Edge did not print $pdf (exit code $($process.ExitCode))."
    }
}

$tocPattern = [regex]'(?is)<div\b[^>]*\bclass="toc"[^>]*>.*?</div>'
$linkPattern = [regex]'(?is)<a\b[^>]*\bhref="#(?<id>[^"]+)"[^>]*>.*?</a>'
$tocStyle = @'
<style>
  .toc li { display: grid; grid-template-columns: max-content minmax(0, 1fr); column-gap: .35em; }
  .toc li::before { grid-row: 1; grid-column: 1; }
  .toc li > br { display: none; }
  .toc .toc-entry { display: flex; grid-column: 2; align-items: baseline; gap: .35em; }
  .toc .toc-entry::after { content: ""; order: 1; flex: 1; min-width: .5em; border-bottom: 1px dotted var(--muted); }
  .toc .pg { order: 2; min-width: 2ch; text-align: right; font-variant-numeric: tabular-nums; }
</style>
'@

$version = ([xml](Get-Content (Join-Path $root "Directory.Build.props"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$buildId = [Guid]::NewGuid().ToString("N")
$scratch = Join-Path ([IO.Path]::GetTempPath()) "yrk-guide-$buildId"
# A profile of its own, so an open Edge window does not take the job.
$profile = Join-Path $scratch "edge"
$outputs = @{}
[GuidePdf]::FPDF_InitLibrary()
try {
    New-Item -ItemType Directory -Path $scratch | Out-Null
    foreach ($lang in @("th", "en")) {
        $html = [IO.File]::ReadAllText((Join-Path $source "$lang.html"), $utf8).Replace("{{version}}", $version)
        $toc = $tocPattern.Match($html)
        $links = $linkPattern.Matches($toc.Value)
        if ($links.Count -eq 0) { throw "No table of contents links found in $lang.html" }

        $headings = @{}
        foreach ($link in $links) {
            $id = $link.Groups["id"].Value
            $escapedId = [regex]::Escape($id)
            $heading = [regex]::Match($html, "(?is)(?:<section\b[^>]*\bid=""$escapedId""[^>]*>\s*<h2\b[^>]*>|<h[1-6]\b[^>]*\bid=""$escapedId""[^>]*>)(?<title>.*?)</h[1-6]>")
            if (-not $heading.Success) { throw "No heading for '#$id' in $lang.html" }
            $title = [Net.WebUtility]::HtmlDecode(($heading.Groups["title"].Value -replace '<[^>]+>', ''))
            $headings[$id] = Get-HeadingKey $title
        }

        # Keep the temporary HTML beside the source so relative asset paths still resolve.
        $page = Join-Path $source "~build-$lang-$buildId.html"
        try {
            $pdf = Join-Path $scratch "$lang-1.pdf"
            Print-Guide $page $pdf $html
            $pages = Get-GuidePages $pdf $headings
            for ($pass = 2; $pass -le 3; $pass++) {
                $numberedToc = $linkPattern.Replace($toc.Value, {
                    param($link)
                    $number = $pages[$link.Groups["id"].Value]
                    return '<span class="toc-entry">' + $link.Value + '<span class="pg">' + $number + '</span></span>'
                })
                $numberedHtml = $html.Remove($toc.Index, $toc.Length).Insert($toc.Index, $numberedToc)
                $numberedHtml = $numberedHtml.Replace("</head>", "$tocStyle`r`n</head>")
                $pdf = Join-Path $scratch "$lang-$pass.pdf"
                Print-Guide $page $pdf $numberedHtml
                $actualPages = Get-GuidePages $pdf $headings
                $moved = @($pages.psbase.Keys | Where-Object { $pages[$_] -ne $actualPages[$_] })
                if ($moved.Count -eq 0) {
                    $null = Get-GuidePages $pdf $headings $links.Count
                    $outputs[$lang] = $pdf
                    "$lang guide: $($links.Count) TOC links verified in $pass passes."
                    break
                }
                $pages = $actualPages
            }
            if (-not $outputs.ContainsKey($lang)) {
                throw "Guide pagination for '$lang' did not stabilize after 3 passes. Destinations that moved: $($moved -join ', ')."
            }
        }
        finally {
            Remove-Item -LiteralPath $page -ErrorAction SilentlyContinue
        }
    }

    New-Item -ItemType Directory -Force $target | Out-Null
    foreach ($lang in @("th", "en")) {
        $pdf = Join-Path $target "YRK-PDF-Guide-$lang.pdf"
        Copy-Item -LiteralPath $outputs[$lang] -Destination $pdf -Force
        "{0}: {1:N0} KB" -f (Split-Path $pdf -Leaf), ((Get-Item -LiteralPath $pdf).Length / 1KB)
    }
}
finally {
    [GuidePdf]::FPDF_DestroyLibrary()
    if ((Test-Path -LiteralPath $scratch) -and
        (Resolve-Path -LiteralPath $scratch).ProviderPath -eq [IO.Path]::GetFullPath($scratch)) {
        Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    }
}
