using System.Text;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ThaiTextSearchTests : IDisposable
{
    private const string Phrase = "Token+ [A]";
    private const string PhraseDrawing = """
        BT /F 18 Tf 35 350 Td (Token+ [A]) Tj ET
        BT /F 18 Tf 35 290 Td (left Token+) Tj 0 -45 Td ([A] right) Tj ET
        """;
    private const string ThaiLetters = """
        2 beginbfchar
        <41> <0E01>
        <42> <0E04>
        endbfchar
        """;
    private readonly PdfiumEngine _engine = new();

    public void Dispose() => _engine.Dispose();

    [Fact]
    public async Task ActualText_search_matches_native_page_numbers_and_rectangles_across_lines()
    {
        await using var document = await _engine.OpenBytesAsync(BuildPdf([
            PhraseDrawing, PhraseDrawing + ActualTextNote]), "phrase.pdf");

        var native = await document.FindTextAsync(0, Phrase, PdfSearchOptions.None);
        var repaired = await document.FindTextAsync(1, Phrase, PdfSearchOptions.None);
        Assert.Equal(2, native.Count);
        Assert.Equal(native.Count, repaired.Count);
        for (var i = 0; i < native.Count; i++)
        {
            Assert.Equal(0, native[i].PageIndex);
            Assert.Equal(1, repaired[i].PageIndex);
            Assert.Equal(native[i].Rects, repaired[i].Rects);
        }

        var wrapped = repaired[1].Rects;
        Assert.Equal(2, wrapped.Count);
        Assert.True(wrapped[0].Y + wrapped[0].Height < wrapped[1].Y);
        Assert.True(wrapped[0].X > 55.0 / 300); // Excludes "left".
        Assert.True(wrapped[1].X + wrapped[1].Width < 60.0 / 300); // Excludes "right".
    }

    [Fact]
    public async Task Redacting_search_results_removes_both_phrases_in_the_render()
    {
        const string drawing = """
            BT /F 18 Tf 35 350 Td (Token+ [A]) Tj ET
            BT /F 18 Tf 35 290 Td (Token+) Tj 0 -45 Td ([A]) Tj ET
            BT /F 18 Tf 35 170 Td (Public) Tj ET
            """;
        var pdf = BuildPdf([drawing + ActualTextNote]);
        await using var document = await _engine.OpenBytesAsync(pdf, "redact-phrases.pdf");
        var matches = await document.FindTextAsync(0, Phrase, PdfSearchOptions.None);
        var areas = matches.SelectMany(m => m.Rects.Select(r => new PdfRedactionArea(m.PageIndex, r))).ToArray();
        var result = await PdfRedactor.RedactAsync(pdf, areas, _engine, new WpfImageCodec());
        await using var redacted = await _engine.OpenBytesAsync(result.Output, "redacted.pdf");

        var before = await document.RenderPageAsync(0, 600, 800);
        var after = await redacted.RenderPageAsync(0, 600, 800);
        // Every printed line initially has ink. Afterwards the only dark pixels in each window
        // must be inside the filled redaction boxes, including if the page has been rasterized.
        foreach (var (top, bottom) in new[] { (60, 130), (180, 250), (270, 340) })
        {
            Assert.NotEmpty(Ink(before, top, bottom));
            Assert.DoesNotContain(Ink(after, top, bottom), pixel => !areas.Any(a =>
                pixel.X >= a.Bounds.X - .002 && pixel.X <= a.Bounds.X + a.Bounds.Width + .002
                && pixel.Y >= a.Bounds.Y - .002 && pixel.Y <= a.Bounds.Y + a.Bounds.Height + .002));
        }
        Assert.NotEmpty(Ink(after, 420, 500));
    }

    [Fact]
    public async Task ActualText_search_treats_metacharacters_literally_and_keeps_search_options()
    {
        const string drawing = """
            BT /F 18 Tf 35 350 Td (Token+) Tj 0 -45 Td ([A]) Tj ET
            BT /F 18 Tf 35 230 Td (token+ [A]) Tj 0 -45 Td (xToken+ [A]x) Tj ET
            BT /F 18 Tf 35 110 Td (Token A) Tj ET
            """;
        await using var document = await _engine.OpenBytesAsync(BuildPdf([drawing + ActualTextNote]), "options.pdf");
        Assert.Equal(3, (await document.FindTextAsync(0, Phrase, PdfSearchOptions.None)).Count);
        Assert.Equal(2, (await document.FindTextAsync(0, Phrase, PdfSearchOptions.WholeWord)).Count);
        Assert.Equal(2, (await document.FindTextAsync(0, Phrase, PdfSearchOptions.MatchCase)).Count);
        Assert.Single(await document.FindTextAsync(0, Phrase, PdfSearchOptions.WholeWord | PdfSearchOptions.MatchCase));
    }

    [Theory]
    [InlineData("<0020>")]
    [InlineData("<0009>")]
    [InlineData("<00A0>")]
    public async Task Search_accepts_whitespace_runs(string unicode)
    {
        var cmap = $"1 beginbfchar\n<7E> {unicode}\nendbfchar";
        await using var document = await _engine.OpenBytesAsync(
            BuildPdf(["BT /F 18 Tf 35 350 Td (Token+~~~[A]) Tj ET" + ActualTextNote], cmap), "whitespace.pdf");

        Assert.Single(await document.FindTextAsync(0, Phrase, PdfSearchOptions.None));
        Assert.Single(await document.FindTextAsync(0, "Token+  \t[A]", PdfSearchOptions.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Empty_ActualText_keeps_the_visible_text_and_search_results(bool nested)
    {
        const string words = "BT /F 18 Tf 30 340 Td (Alpha) Tj 90 0 Td (Beta) Tj ET";
        const string plain = "/Outer BMC " + words + " EMC";
        var empty = nested
            ? "/Outer << /ActualText () >> BDC /Inner BMC " + words + " EMC EMC"
            : "/Outer << /ActualText () >> BDC " + words + " EMC";
        // PDFium orders X between the marked objects. It can then return both printed words.
        const string bridge = " BT /F 18 Tf 84 340 Td (X) Tj ET";
        await using var document = await _engine.OpenBytesAsync(BuildPdf([plain + bridge, empty + bridge]), "empty-actual-text.pdf");

        var expected = await document.GetPageTextAsync(0);
        Assert.Contains("Beta", expected, StringComparison.Ordinal);
        Assert.Equal(expected, await document.GetPageTextAsync(1));
        var native = Assert.Single(await document.FindTextAsync(0, "Beta", PdfSearchOptions.None));
        var kept = Assert.Single(await document.FindTextAsync(1, "Beta", PdfSearchOptions.None));
        Assert.Equal(native.Rects, kept.Rects);
        var alpha = Assert.Single(Assert.Single(await document.FindTextAsync(0, "Alpha", PdfSearchOptions.None)).Rects);
        var beta = Assert.Single(native.Rects);
        var start = new NormalizedPoint(alpha.X + .007, alpha.Y + alpha.Height / 2);
        var end = new NormalizedPoint(beta.X + beta.Width - .007, beta.Y + beta.Height / 2);
        var copied = await document.GetTextSelectionAsync(0, start, end);
        Assert.NotNull(copied);
        Assert.Contains("Beta", copied.Text, StringComparison.Ordinal);
        Assert.Equal(copied.Text, (await document.GetTextSelectionAsync(1, start, end))?.Text);
    }

    [Fact]
    public async Task Repaired_Thai_search_finds_phrase_wrapped_across_real_lines()
    {
        await using var document = await _engine.OpenBytesAsync(BuildPdf([
            ThaiBrokenWord + " BT /F 18 Tf 35 285 Td (AB) Tj ET"], ThaiLetters), "thai-wrap.pdf");

        Assert.Contains("ก\r\nค", await document.GetPageTextAsync(0), StringComparison.Ordinal);
        Assert.Equal(2, (await document.FindTextAsync(0, "กค", PdfSearchOptions.None)).Count);
        var match = Assert.Single(await document.FindTextAsync(0, "กค กค", PdfSearchOptions.None));
        Assert.Contains(match.Rects, r => r.Y < .2);
        Assert.Contains(match.Rects, r => r.Y > .2);
    }

    [Fact]
    public async Task Unrelated_ActualText_does_not_block_Thai_line_break_repair()
    {
        await using var document = await _engine.OpenBytesAsync(
            BuildPdf([ThaiBrokenWord, ThaiBrokenWord + ActualTextNote], ThaiLetters), "thai-repair.pdf");

        Assert.Contains("ก\r\nค", await document.GetPageTextAsync(0), StringComparison.Ordinal);
        var plain = Assert.Single(await document.FindTextAsync(0, "กค", PdfSearchOptions.None));
        var marked = Assert.Single(await document.FindTextAsync(1, "กค", PdfSearchOptions.None));
        Assert.Equal(plain.Rects, marked.Rects);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Thai_line_break_next_to_ActualText_is_preserved(bool markFirstLetter)
    {
        var drawing = markFirstLetter
            ? "BT /F 18 Tf 35 350 Td /Span << /ActualText <FEFF0E01> >> BDC (A) Tj EMC 12 -16 Td (B) Tj ET"
            : "BT /F 18 Tf 35 350 Td (A) Tj 12 -16 Td /Span << /ActualText <FEFF0E04> >> BDC (B) Tj EMC ET";
        await using var document = await _engine.OpenBytesAsync(
            BuildPdf([drawing], ThaiLetters), "thai-cluster-boundary.pdf");

        Assert.Contains("ก\r\nค", await document.GetPageTextAsync(0), StringComparison.Ordinal);
        Assert.Empty(await document.FindTextAsync(0, "กค", PdfSearchOptions.None));
    }

    [Fact]
    public async Task Thai_search_by_position_finds_wrapped_phrase_on_both_lines()
    {
        const string drawing = """
            BT /F 18 Tf 47 350 Td (B) Tj -12 0 Td (A) Tj ET
            BT /F 18 Tf 47 285 Td (D) Tj -12 0 Td (C) Tj ET
            """;
        const string letters = """
            4 beginbfchar
            <41> <0E01>
            <42> <0E04>
            <43> <0E07>
            <44> <0E08>
            endbfchar
            """;
        await using var document = await _engine.OpenBytesAsync(
            BuildPdf([drawing], letters), "thai-position.pdf");

        Assert.DoesNotContain("กค", await document.GetPageTextAsync(0), StringComparison.Ordinal);
        var upper = Assert.Single(await document.FindTextAsync(0, "กค", PdfSearchOptions.None));
        var lower = Assert.Single(await document.FindTextAsync(0, "งจ", PdfSearchOptions.None));
        var wrapped = Assert.Single(await document.FindTextAsync(0, "กค งจ", PdfSearchOptions.None));
        Assert.Equal(upper.Rects.Concat(lower.Rects), wrapped.Rects);
    }

    [Fact]
    public async Task Thai_marks_stay_on_their_lines_in_embedded_text()
    {
        const string upper = "ขบวนรถเที่ยวเช้ามาตรงเวลา";
        const string lower = "กุ้งทอดขายหมด";
        var upperStart = new NormalizedPoint(0.1, 0.1);
        var lowerStart = new NormalizedPoint(0.1 + 10.0 / 300, 0.1 + 12.0 / 400);
        var color = new PdfColor(0, 0, 0);
        var blocks = Sta.Run(() => TextShaper.ToBlocks([
            (0, upperStart, color, TextShaper.Shape(upper, TextShaper.ThaiFallbackFamily, false, false, 18)),
            (0, lowerStart, color, TextShaper.Shape(lower, TextShaper.ThaiFallbackFamily, false, false, 18))]));

        // Shift the lower vowel horizontally so it lines up with a consonant above it.
        var run = Assert.Single(blocks[1].Runs);
        var glyphs = run.Glyphs.Select(g => g.Text == "ุ" ? g with { OffsetX = g.OffsetX + 3 } : g).ToList();
        var lowerBlock = blocks[1] with { Runs = [run with { Glyphs = glyphs }] };
        // An unrelated ActualText span keeps search on the stored-text path.
        var pdf = PdfTextWriter.AddText(BuildPdf([ActualTextNote]), [blocks[0], lowerBlock]);
        await using var document = await _engine.OpenBytesAsync(pdf, "thai-lines.pdf");

        // PDFium emits a space where the lines meet and another before the shifted vowel.
        Assert.Contains(upper + " ก ุ้งทอดขายหมด", await document.GetPageTextAsync(0), StringComparison.Ordinal);
        Assert.Single(await document.FindTextAsync(0, "บวนรถเที่ยว", PdfSearchOptions.None));
        Assert.Single(await document.FindTextAsync(0, "กุ้งทอด", PdfSearchOptions.None));

        var start = new NormalizedPoint(upperStart.X + 2.0 / 300, upperStart.Y + (blocks[0].Runs[0].Baseline - 5) / 400);
        var end = new NormalizedPoint(lowerStart.X + (glyphs.Sum(g => g.Advance) - 2) / 300,
            lowerStart.Y + (run.Baseline - 5) / 400);
        var copied = await document.GetTextSelectionAsync(0, start, end);
        Assert.NotNull(copied);
        Assert.Equal(upper + " " + lower, copied.Text);
    }

    private const string ActualTextNote = " BT /F 18 Tf 35 70 Td /Span << /ActualText (Note) >> BDC (Note) Tj EMC ET";
    private const string ThaiBrokenWord = "BT /F 18 Tf 35 350 Td (A) Tj 12 -16 Td (B) Tj ET";

    internal static byte[] BuildPdf(string[] drawings, string? cmap = null)
    {
        var document = new CosNewDocument();
        var pages = document.Reserve();
        var font = new CosDictionary().Set("Type", new CosName("Font")).Set("Subtype", new CosName("Type1"))
            .Set("BaseFont", new CosName("Helvetica"));
        if (cmap is not null)
        {
            var mapping = "begincmap\n1 begincodespacerange\n<00> <FF>\nendcodespacerange\n" + cmap + "\nendcmap";
            font.Set("ToUnicode", document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(mapping))));
        }
        var fontRef = document.Add(font);
        var kids = drawings.Select(drawing => document.Add(new CosDictionary().Set("Type", new CosName("Page"))
            .Set("Parent", pages).Set("MediaBox", CosArray.FromNumbers(0, 0, 300, 400))
            .Set("Resources", new CosDictionary().Set("Font", new CosDictionary().Set("F", fontRef)))
            .Set("Contents", document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(drawing)))))).ToArray();
        document.Set(pages, new CosDictionary().Set("Type", new CosName("Pages"))
            .Set("Count", new CosInteger(kids.Length)).Set("Kids", new CosArray(kids)));
        return document.Build(document.Add(new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", pages)));
    }

    private static IEnumerable<NormalizedPoint> Ink(PdfBitmap bitmap, int top, int bottom)
    {
        for (var y = top; y < bottom; y++)
        {
            for (var x = 40; x < 300; x++)
            {
                var pixel = y * bitmap.Stride + 4 * x;
                if (bitmap.Pixels[pixel] + bitmap.Pixels[pixel + 1] + bitmap.Pixels[pixel + 2] < 300)
                {
                    yield return new NormalizedPoint((x + .5) / bitmap.Width, (y + .5) / bitmap.Height);
                }
            }
        }
    }
}
