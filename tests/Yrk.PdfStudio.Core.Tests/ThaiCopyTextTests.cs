using Xunit.Abstractions;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ThaiCopyTextTests(ITestOutputHelper output) : IDisposable
{
    private const string RenderReference = "thai-copy-sarabun-before.pdf";
    private static readonly (string Text, string Query)[] Sentences =
    [
        ("กี่ ปั้น ที่นี่ น้ำ", "ปั้น"),
        ("ญี่ปุ่น ฐ์ ฤๅษี", "ปุ่น"),
        ("ปี่ ฝั่น ฟ้า ฬ่", "ฝั่น"),
        ("ญุ ฐุ ฎู ฏุ ธุ", "ฎู"),
        ("สั้น ศักดิ์สิทธิ์ ทั้ง เป็น", "ศักดิ์สิทธิ์"),
        ("กรุงเทพมหานคร อมรรัตนโกสินทร์", "มหานคร"),
        ("ข้าวผัดกุ้ง ๑๒๓ บาท", "ผัดกุ้ง"),
        ("ไฟล์ PDF ของคุณไม่ถูกอัปโหลด", "ของคุณ"),
        ("ป่ำ ปั่ม ฉ่ำ ก้ำ", "ปั่ม"),
        ("พระราชบัญญัติ คุ้มครองข้อมูลส่วนบุคคล", "ครองข้อมูล"),
    ];
    internal static readonly (string Text, string Query)[] SelectionSentences =
    [
        ("ปั้น ทดสอบ", "ปั้น"), ("ปิ่น ทดสอบ", "ปิ่น"), ("ญี่ปุ่น ทดสอบ", "ญี่ปุ่น"),
        ("ฝั่ง ทดสอบ", "ฝั่ง"), ("ป่ำ ทดสอบ", "ป่ำ"),
        ("กี่ ทดสอบ", "กี่"), ("ปี่ ทดสอบ", "ปี่"), ("ทดลอง กี่", "กี่"),
    ];

    private readonly PdfiumEngine _engine = new();

    public void Dispose() => _engine.Dispose();

    [Theory]
    [InlineData("Leelawadee UI", "LeelawadeeUI")]
    [InlineData("Sarabun", "Sarabun")]
    [InlineData("Tahoma", "Tahoma")]
    public async Task Thai_sentences_copy_exactly_and_find_the_inner_word(string family, string postScriptName)
    {
        await using var document = await _engine.OpenBytesAsync(WriteSentences(family, postScriptName), "thai-copy.pdf");
        var lines = (await document.GetPageTextAsync(0)).TrimEnd('\r', '\n', ' ')
            .ReplaceLineEndings("\n").Split('\n');
        Assert.Equal(Sentences.Length, lines.Length);

        var copyFailures = new List<string>();
        var searchFailures = new List<string>();
        for (var i = 0; i < Sentences.Length; i++)
        {
            var (expected, query) = Sentences[i];
            var actual = lines[i].TrimEnd(' ');
            if (actual != expected)
            {
                copyFailures.Add($"'{expected}' was read as '{actual}'");
            }

            var matches = await document.FindTextAsync(0, query, PdfSearchOptions.None);
            if (matches.Count != 1)
            {
                searchFailures.Add($"'{query}' returned {matches.Count} matches");
            }
        }

        var summary = $"{family}: copy {Sentences.Length - copyFailures.Count}/{Sentences.Length}, "
            + $"search {Sentences.Length - searchFailures.Count}/{Sentences.Length}";
        output.WriteLine(summary);
        Assert.True(copyFailures.Count + searchFailures.Count == 0,
            string.Join(Environment.NewLine, new[] { summary }.Concat(copyFailures).Concat(searchFailures)));
    }

    [Fact]
    public async Task Thai_glyphs_render_at_the_same_positions_as_before_the_width_change()
    {
        var pdf = WriteSentences("Sarabun", "Sarabun");
        // Both PDFs are rendered by the same PDFium build. The reference was written before method D.
        var referencePath = Path.Combine(AppContext.BaseDirectory, "Assets", RenderReference);
        await using var reference = await _engine.OpenAsync(referencePath);
        await using var updated = await _engine.OpenBytesAsync(pdf, "thai-copy.pdf");
        var before = await reference.RenderPageAsync(0, 600, 800);
        var after = await updated.RenderPageAsync(0, 600, 800);
        Assert.Equal((before.Width, before.Height, before.Stride), (after.Width, after.Height, after.Stride));

        var inkPixels = 0;
        var changedPixels = 0;
        var largestDifference = 0;
        for (var y = 0; y < before.Height; y++)
        {
            for (var x = 0; x < before.Width; x++)
            {
                // Black text on white: any of the three color channels represents the coverage.
                var pixel = y * before.Stride + 4 * x;
                var difference = Math.Abs(before.Pixels[pixel] - after.Pixels[pixel]);
                inkPixels += before.Pixels[pixel] < 255 ? 1 : 0;
                changedPixels += difference > 0 ? 1 : 0;
                largestDifference = Math.Max(largestDifference, difference);
            }
        }

        Assert.True(inkPixels > 0);
        output.WriteLine($"{changedPixels} changed pixels, maximum channel difference {largestDifference}/255");
        Assert.InRange(largestDifference, 0, 16);
    }

    [Theory]
    [InlineData("Leelawadee UI", "LeelawadeeUI")]
    [InlineData("Sarabun", "Sarabun")]
    [InlineData("Tahoma", "Tahoma")]
    public async Task Thai_lines_select_in_both_directions(string family, string postScriptName)
    {
        await using var document = await _engine.OpenBytesAsync(WriteSentences(family, postScriptName, SelectionSentences), "thai-selection.pdf");
        var failures = new List<string>();
        foreach (var sentence in SelectionSentences)
        {
            await CheckLineSelection(document, sentence.Text, failures);
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    internal static async Task CheckLineSelection(IPdfDocument document, string expected, List<string> failures)
    {
        var match = Assert.Single(await document.FindTextAsync(0, expected, PdfSearchOptions.None));
        var size = document.PageSizes[0];
        var left = match.Rects.Min(r => r.X);
        var right = match.Rects.Max(r => r.X + r.Width);
        var top = match.Rects.Min(r => r.Y);
        var bottom = match.Rects.Max(r => r.Y + r.Height);
        var y = (top + bottom) / 2;
        // Click both close to the ink and out in the margin (the wider PDFium hit test).
        foreach (var offset in new[] { 1d, 5d, 10d })
        {
            var start = new NormalizedPoint(left - offset / size.Width, y);
            var end = new NormalizedPoint(right + offset / size.Width, y);
            var forward = await document.GetTextSelectionAsync(0, start, end);
            var reverse = await document.GetTextSelectionAsync(0, end, start);
            if (forward?.Text != expected || reverse?.Text != expected)
            {
                failures.Add($"'{expected}' (offset {offset}, y {y * size.Height:F2}): '{forward?.Text}', '{reverse?.Text}', start {forward?.StartIndex}, count {forward?.Count}");
            }
        }
    }

    private static byte[] WriteSentences(string family, string postScriptName, (string Text, string Query)[]? sentences = null)
    {
        if (family == BundledFonts.Sarabun)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar;
            family = new Uri(folder).AbsoluteUri + "#" + family;
        }

        var blocks = Sta.Run(() => TextShaper.ToBlocks((sentences ?? Sentences).Select((sentence, i) =>
            (0, new NormalizedPoint(.08, .03 + .095 * i), new PdfColor(0, 0, 0),
                TextShaper.Shape(sentence.Text, family, false, false, 20))).ToArray()));
        Assert.All(blocks, block =>
        {
            Assert.NotEmpty(block.Runs);
            Assert.All(block.Runs, run => Assert.Equal(postScriptName, run.Font.PostScriptName));
        });
        return PdfTextWriter.AddText(ThaiTextSearchTests.BuildPdf([string.Empty]), blocks);
    }
}
