using System.Text.RegularExpressions;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class GuideOutlineTests
{
    [Theory]
    [InlineData("th")]
    [InlineData("en")]
    public void Guide_explains_every_error_code_and_has_no_unfilled_values(string language)
    {
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
            root = root.Parent;
        Assert.NotNull(root);
        var html = File.ReadAllText(Path.Combine(root.FullName, "docs", "guide", $"{language}.html"));
        var catalog = File.ReadAllText(Path.Combine(root.FullName, "src", "Yrk.PdfStudio.App", "Services", "Errors", "ErrorCatalog.cs"));
        string[] Codes(string text) => [.. Regex.Matches(text, @"YRK-[A-Z]+-\d{3}").Select(m => m.Value).Distinct().Order()];
        Assert.NotEmpty(Codes(catalog));
        // Each code has its own row with a message and advice.
        var rows = Regex.Matches(html, @"<tr><td>(YRK-[A-Z]+-\d{3})</td><td>[^<\s][^<]*</td><td>[^<\s][^<]*</td></tr>").Select(m => m.Groups[1].Value).Order();
        Assert.Equal(Codes(catalog), rows);
        Assert.DoesNotMatch(@"\{\d\}", html);
    }

    [Theory]
    [InlineData("th")]
    [InlineData("en")]
    public async Task Guide_has_chapter_bookmarks_including_legal(string language)
    {
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
            root = root.Parent;
        Assert.NotNull(root);

        var html = File.ReadAllText(Path.Combine(root.FullName, "docs", "guide", $"{language}.html"));
        var toc = Regex.Match(html, "(?is)<div\\b[^>]*\\bclass=\"toc\"[^>]*>.*?</div>");
        Assert.True(toc.Success);
        var links = Regex.Matches(toc.Value, "(?is)<a\\b[^>]*\\bhref=\"#[^\"]+\"[^>]*>");
        Assert.NotEmpty(links);
        var legalHeading = Regex.Match(html, "(?is)<section\\b[^>]*\\bid=\"legal\"[^>]*>\\s*<h2>(.*?)</h2>");
        Assert.True(legalHeading.Success);

        var path = Path.Combine(root.FullName, "src", "Yrk.PdfStudio.App", "Assets", "Guide", $"YRK-PDF-Guide-{language}.pdf");
        using var engine = new PdfiumEngine();
        await using var document = await engine.OpenAsync(path);
        var top = await document.GetBookmarksAsync();
        // The title heading spans two lines (<br>). Edge drops ordinary spaces at the break, so the HTML
        // puts &nbsp; before <br>; the bookmark must keep a space (normal or no-break) before "YRK PDF".
        Assert.True(top.Any(bookmark => bookmark.Title.Length > 8 && bookmark.Title.EndsWith("YRK PDF", StringComparison.Ordinal) && char.IsWhiteSpace(bookmark.Title[^8])),
            "Top bookmarks: [" + string.Join("], [", top.Select(b => b.Title)) + "]");
        var bookmarks = Flatten(top).ToList();
        Assert.True(bookmarks.Count >= links.Count,
            $"{language} guide has {bookmarks.Count} bookmarks for {links.Count} TOC links.");

        var legalPage = await document.GetNamedDestinationPageAsync("legal");
        Assert.NotNull(legalPage);
        Assert.Contains(bookmarks, bookmark => bookmark.PageIndex == legalPage &&
            bookmark.Title.Contains(legalHeading.Groups[1].Value, StringComparison.Ordinal));
    }

    private static IEnumerable<Yrk.PdfStudio.Core.Pdf.PdfBookmark> Flatten(IEnumerable<Yrk.PdfStudio.Core.Pdf.PdfBookmark> bookmarks) =>
        bookmarks.SelectMany(b => new[] { b }.Concat(Flatten(b.Children)));
}
