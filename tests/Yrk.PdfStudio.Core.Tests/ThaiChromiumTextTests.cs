using System.Text;
using System.Text.RegularExpressions;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Export;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ThaiChromiumTextTests : IDisposable
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "Assets", "thai-chromium.pdf");

    private static readonly string[] Phrases =
    [
        "บริษัทตัวอย่าง ดีไซน์ จำกัด",
        "ถนนตัวอย่าง กรุงเทพฯ 10000",
        "เลขประจำตัวผู้เสียภาษี 0000000000000",
        "12 ธันวาคม 2569",
        "ร้านกาแฟตัวอย่าง",
        "ออกแบบและตกแต่งร้านสาขาใหม่",
        "พื้นที่ 85 ตารางเมตร",
        "ออกแบบผังร้านและแบบ 3 มิติ",
        "ชุดโต๊ะเก้าอี้ 4 ที่นั่ง",
        "ป้ายหน้าร้านพร้อมไฟ LED",
        "ภาษีมูลค่าเพิ่ม 7%",
        "ราคานี้มีผล 30 วันนับจากวันที่เสนอราคา",
        "ชำระมัดจำ 50% เมื่อยืนยันสั่งงาน ส่วนที่เหลือชำระเมื่อส่งมอบ",
    ];

    private readonly PdfiumEngine _engine = new();

    public void Dispose() => _engine.Dispose();

    [Fact]
    public async Task Page_text_retains_real_spaces_and_removes_repeats()
    {
        await using var document = await _engine.OpenAsync(SamplePath);

        var text = await document.GetPageTextAsync(0);
        foreach (var phrase in Phrases)
        {
            Assert.Contains(phrase, text, StringComparison.Ordinal);
        }

        string[] broken = ["ก รุงเทพฯ", "ภา ษี", "0000000000000 ษี", "ร้านกาแฟ ร้ ตัวอย่าง", "พื้นพื้ ที่", "ชุดโ ต๊ะ", "ที่นั่ที่ ง", "จำ กัด"];
        foreach (var fragment in broken)
        {
            Assert.DoesNotContain(fragment, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Search_edit_and_copy_read_the_same_phrases()
    {
        await using var document = await _engine.OpenAsync(SamplePath);

        foreach (var phrase in Phrases)
        {
            var area = Union(await FindRects(document, phrase));
            var middle = area.Y + area.Height / 2;
            var line = await document.GetTextLineAtAsync(0, new NormalizedPoint(area.X + area.Width / 2, middle));
            Assert.NotNull(line);
            Assert.Contains(phrase, line.Text, StringComparison.Ordinal);

            var selection = await document.GetTextSelectionAsync(0,
                new NormalizedPoint(line.Bounds.X + 0.001, middle),
                new NormalizedPoint(line.Bounds.X + line.Bounds.Width - 0.001, middle));
            Assert.NotNull(selection);
            Assert.Contains(phrase, selection.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Exported_text_spans_read_the_same_phrases()
    {
        await using var document = await _engine.OpenAsync(SamplePath);

        var page = await document.GetPageTextSpansAsync(0);
        var lines = TextLayout.Lines(page).Select(line => string.Concat(TextLayout.LineRuns(line).Select(run => run.Text))).ToList();
        foreach (var phrase in Phrases)
        {
            Assert.Contains(lines, line => line.Contains(phrase, StringComparison.Ordinal));
        }
    }

    // These windows isolate the printed words on page 1, including their highest marks.
    [Theory]
    [InlineData("จำกัด", 221, 48, 270, 67)]
    [InlineData("ที่นั่ง", 143, 329, 162, 341)]
    public async Task Search_rectangles_cover_the_printed_ink(string word, int left, int top, int right, int bottom)
    {
        await using var document = await _engine.OpenAsync(SamplePath);
        var rects = await FindRects(document, word);
        var (ink, window) = await ReadInk(document, left, top, right, bottom);

        Assert.NotEmpty(ink);
        Assert.All(ink, point => Assert.Contains(rects, rect => Covers(rect, point, tolerance: 0.00025)));
        Assert.All(rects, rect =>
        {
            Assert.True(Covers(window, new NormalizedPoint(rect.X, rect.Y)));
            Assert.True(Covers(window, new NormalizedPoint(rect.X + rect.Width, rect.Y + rect.Height)));
        });
    }

    [Fact]
    public async Task Redacting_the_search_match_removes_the_word_and_its_ink()
    {
        await using var document = await _engine.OpenAsync(SamplePath);
        var area = Union(await FindRects(document, "จำกัด"));
        var result = await PdfRedactor.RedactAsync(File.ReadAllBytes(SamplePath), [new PdfRedactionArea(0, area)], _engine);

        await using var redacted = await _engine.OpenBytesAsync(result.Output, "redacted.pdf");
        var text = await redacted.GetPageTextAsync(0);
        Assert.DoesNotContain("จำกัด", text, StringComparison.Ordinal);
        var (remainingInk, _) = await ReadInk(redacted, 221, 48, 270, 67);
        Assert.NotEmpty(remainingInk);
        Assert.All(remainingInk, point => Assert.True(Covers(area, point, tolerance: 0.00025), $"Ink outside the mark at {point}"));
    }

    [Fact]
    public async Task Long_actual_text_is_read_once_per_transformed_form_instance()
    {
        const string line = "One full line of replacement text";
        var pdf = new CosNewDocument();
        var root = pdf.Reserve();
        var pages = pdf.Reserve();
        var font = pdf.Add(new CosDictionary().Set("Type", new CosName("Font")).Set("Subtype", new CosName("Type1"))
            .Set("BaseFont", new CosName("Helvetica")));
        // PDFium reads X between the two marked objects, so it can emit the replacement twice.
        var drawing = $"BT /F 12 Tf /Span << /ActualText ({line}) >> BDC 5 20 Td (One full line) Tj 95 0 Td (of replacement text) Tj EMC -25 0 Td (X) Tj ET";
        var inner = pdf.Add(new CosStream(Form().Set("Resources", new CosDictionary().Set("Font", new CosDictionary().Set("F", font))),
            Encoding.ASCII.GetBytes(drawing)));
        var outer = pdf.Add(new CosStream(Form().Set("Resources", Forms(inner)), "1 0 0 1 12 8 cm /X Do"u8.ToArray()));
        var contents = pdf.Add(new CosStream(new CosDictionary(),
            "q 1 0 0 1 30 100 cm /X Do Q q 1 0 0 1 60 220 cm /X Do Q"u8.ToArray()));
        var page = pdf.Add(new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", pages)
            .Set("MediaBox", CosArray.FromNumbers(0, 0, 300, 400)).Set("Resources", Forms(outer)).Set("Contents", contents));
        pdf.Set(pages, new CosDictionary().Set("Type", new CosName("Pages")).Set("Count", new CosInteger(1)).Set("Kids", new CosArray([page])));
        pdf.Set(root, new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", pages));

        await using var document = await _engine.OpenBytesAsync(pdf.Build(root), "actual-text-forms.pdf");
        var text = await document.GetPageTextAsync(0);
        Assert.Equal(2, Regex.Count(text, Regex.Escape(line)));
        Assert.Equal(2, text.Count(c => c == 'X'));
        var matches = await document.FindTextAsync(0, line, PdfSearchOptions.None);
        Assert.Equal(2, matches.Count);
        var first = Union(matches[0].Rects);
        var second = Union(matches[1].Rects);
        Assert.Equal(0.1, second.X - first.X, 3);
        Assert.Equal(0.3, first.Y - second.Y, 3);

        static CosDictionary Form() => new CosDictionary().Set("Type", new CosName("XObject")).Set("Subtype", new CosName("Form"))
            .Set("BBox", CosArray.FromNumbers(0, 0, 240, 50));

        static CosDictionary Forms(CosObject form) => new CosDictionary().Set("XObject", new CosDictionary().Set("X", form));
    }

    [Fact]
    public async Task Search_and_page_text_follow_text_that_is_placed_and_removed()
    {
        await using var document = await _engine.OpenAsync(SamplePath);
        var other = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf"));
        Assert.Empty(await document.FindTextAsync(0, "Invoice", PdfSearchOptions.None));

        var mark = new YrkMark(YrkMarkKind.Text, Guid.NewGuid());
        await document.AddPdfPageAsync(0, other, new(0, 0, 1, 1), new(0.1, 0.1, 0.5, 0.5), style: new(Mark: mark));
        Assert.NotEmpty(await document.FindTextAsync(0, "Invoice", PdfSearchOptions.None));

        var item = Assert.Single(await document.GetPageItemsAsync(0), i => i.Group == mark.Group);
        await document.RemovePageItemAsync(item.Reference);
        Assert.Empty(await document.FindTextAsync(0, "Invoice", PdfSearchOptions.None));

        // Placing without a mark keeps the page open, so its text must not come from before.
        await document.AddPdfPageAsync(0, other, new(0, 0, 1, 1), new(0.1, 0.1, 0.5, 0.5));
        Assert.NotEmpty(await document.FindTextAsync(0, "Invoice", PdfSearchOptions.None));
        Assert.Contains(Phrases[0], await document.GetPageTextAsync(0), StringComparison.Ordinal);
    }

    private static async Task<IReadOnlyList<NormalizedRect>> FindRects(IPdfDocument document, string phrase)
    {
        var matches = await document.FindTextAsync(0, phrase, PdfSearchOptions.None);
        var match = Assert.Single(matches);
        Assert.NotEmpty(match.Rects);
        return match.Rects;
    }

    private static NormalizedRect Union(IReadOnlyList<NormalizedRect> rects)
    {
        var left = rects.Min(r => r.X);
        var top = rects.Min(r => r.Y);
        return new NormalizedRect(left, top, rects.Max(r => r.X + r.Width) - left, rects.Max(r => r.Y + r.Height) - top);
    }

    private static bool Covers(NormalizedRect rect, NormalizedPoint point, double tolerance = 0) =>
        point.X >= rect.X - tolerance && point.X <= rect.X + rect.Width + tolerance
        && point.Y >= rect.Y - tolerance && point.Y <= rect.Y + rect.Height + tolerance;

    private static async Task<(List<NormalizedPoint> Ink, NormalizedRect Window)> ReadInk(
        IPdfDocument document, int left, int top, int right, int bottom)
    {
        const int scale = 8;
        var size = document.PageSizes[0];
        var width = (int)Math.Round(size.Width * scale);
        var height = (int)Math.Round(size.Height * scale);
        var region = new PdfPixelRegion(left * scale, top * scale, (right - left) * scale, (bottom - top) * scale);
        var bitmap = await document.RenderPageRegionAsync(0, width, height, region);
        var ink = new List<NormalizedPoint>();
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = (y * bitmap.Stride) + (4 * x);
                if (bitmap.Pixels[pixel] + bitmap.Pixels[pixel + 1] + bitmap.Pixels[pixel + 2] < 384)
                {
                    ink.Add(new NormalizedPoint((left * scale + x + 0.5) / width, (top * scale + y + 0.5) / height));
                }
            }
        }

        return (ink, new NormalizedRect(left * scale / (double)width, top * scale / (double)height,
            (right - left) * scale / (double)width, (bottom - top) * scale / (double)height));
    }
}
