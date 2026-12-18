using Xunit.Abstractions;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Forms;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ThaiFormFieldTextTests(ITestOutputHelper output) : IDisposable
{
    private const string RenderReference = "thai-form-sarabun-before.pdf";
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

    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-thai-form-");

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(recursive: true);
    }

    [Theory]
    [InlineData("Leelawadee UI", "LeelawadeeUI")]
    [InlineData("Sarabun", "Sarabun")]
    [InlineData("Tahoma", "Tahoma")]
    public async Task Thai_field_appearances_copy_exactly_and_find_the_inner_word(string family, string postScriptName)
    {
        var pdf = await FillFields(family, postScriptName);
        var copyFailures = new List<string>();
        var searchFailures = new List<string>();
        await using var form = await _engine.OpenBytesAsync(pdf, "thai-form.pdf");
        var fields = await form.GetFormFieldsAsync(0);
        Assert.Equal(Sentences.Length, fields.Count);
        for (var i = 0; i < Sentences.Length; i++)
        {
            var (expected, query) = Sentences[i];
            var field = fields.Single(f => f.Name == $"Sentence{i}");
            Assert.Equal(expected, field.Value);
            await using var document = await _engine.OpenBytesAsync(PaintAppearanceOnPage(pdf, field.AnnotIndex), "thai-form-text.pdf");
            var actual = (await document.GetPageTextAsync(0)).TrimEnd('\r', '\n', ' ');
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
    public async Task Thai_fields_render_at_the_same_positions_as_before_the_width_change()
    {
        var pdf = await FillFields("Sarabun", "Sarabun");
        var referencePath = Path.Combine(AppContext.BaseDirectory, "Assets", RenderReference);
        await using var reference = await _engine.OpenAsync(referencePath);
        await using var updated = await _engine.OpenBytesAsync(pdf, "thai-form.pdf");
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
                var pixel = y * before.Stride + 4 * x;
                var difference = Math.Max(Math.Abs(before.Pixels[pixel] - after.Pixels[pixel]),
                    Math.Max(Math.Abs(before.Pixels[pixel + 1] - after.Pixels[pixel + 1]),
                        Math.Abs(before.Pixels[pixel + 2] - after.Pixels[pixel + 2])));
                inkPixels += before.Pixels[pixel] < 100 && before.Pixels[pixel + 1] < 100 && before.Pixels[pixel + 2] < 100 ? 1 : 0;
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
    public async Task Thai_field_lines_select_in_both_directions(string family, string postScriptName)
    {
        var sentences = ThaiCopyTextTests.SelectionSentences;
        var pdf = await FillFields(family, postScriptName, sentences);
        await using var form = await _engine.OpenBytesAsync(pdf, "thai-form.pdf");
        var fields = await form.GetFormFieldsAsync(0);
        var failures = new List<string>();
        for (var i = 0; i < sentences.Length; i++)
        {
            var field = fields.Single(f => f.Name == $"Sentence{i}");
            await using var document = await _engine.OpenBytesAsync(PaintAppearanceOnPage(pdf, field.AnnotIndex), "thai-form-text.pdf");
            await ThaiCopyTextTests.CheckLineSelection(document, sentences[i].Text, failures);
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private async Task<byte[]> FillFields(string family, string postScriptName, (string Text, string Query)[]? sentences = null)
    {
        sentences ??= Sentences;
        if (family == BundledFonts.Sarabun)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar;
            family = new Uri(folder).AbsoluteUri + "#" + family;
        }

        var source = CosDocument.Load(ThaiTextSearchTests.BuildPdf([string.Empty]));
        var update = new CosIncrementalUpdate(source);
        var page = source.GetPages()[0];
        update.Replace(page.Id, page.Dictionary.Clone().Set("MediaBox", CosArray.FromNumbers(0, 0, 600, 800)));
        var form = PdfFormBuilder.AddFields(update.Build().Bytes, sentences.Select((_, i) =>
            new PdfNewField(0, new NormalizedRect(.08, .03 + .095 * i, .84, .06), PdfNewFieldKind.Text, $"Sentence{i}")).ToArray());

        var filledPath = Path.Combine(_folder.FullName, "filled.pdf");
        IReadOnlyList<PdfFormField> fields;
        await using (var document = await _engine.OpenBytesAsync(form, "form.pdf"))
        {
            var found = await document.GetFormFieldsAsync(0);
            fields = sentences.Select((_, i) => found.Single(f => f.Name == $"Sentence{i}")).ToArray();
            await document.ApplyFormEditsAsync(fields.Select((field, i) =>
                new PdfFormFieldEdit(0, field.AnnotIndex, Text: sentences[i].Text)).ToArray());
            await document.SaveAsync(filledPath);
        }

        var shaped = Sta.Run(() => TextShaper.ToShapedTexts(sentences.Select(sentence =>
            TextShaper.Shape(sentence.Text, family, false, false, 20)).ToArray()));
        Assert.All(shaped, text =>
        {
            Assert.NotEmpty(text.Runs);
            Assert.All(text.Runs, run => Assert.Equal(postScriptName, run.Font.PostScriptName));
            Assert.True(text.Width < 500);
        });
        return PdfFieldAppearance.Apply(File.ReadAllBytes(filledPath), fields.Select((field, i) =>
            new PdfFieldLook(0, field.AnnotIndex, 20, shaped[i])).ToArray());
    }

    // PDFium's page text API reads page content, so expose the saved widget appearances as page
    // XObjects at their original positions, one per page to read each field independently.
    // This exercises their original /W, ToUnicode and TJ.
    private static byte[] PaintAppearanceOnPage(byte[] pdf, int annotIndex)
    {
        var document = CosDocument.Load(pdf);
        var update = new CosIncrementalUpdate(document);
        var page = document.GetPages()[0];
        var edit = new CosPageEdit(document, page);
        var annots = Assert.IsType<CosArray>(document.Resolve(page.Dictionary["Annots"]));
        var widget = Assert.IsType<CosDictionary>(document.Resolve(annots[annotIndex]));
        var appearance = Assert.IsType<CosDictionary>(document.Resolve(widget["AP"]));
        var normal = Assert.IsType<CosReference>(appearance["N"]);
        var rect = Assert.IsType<CosArray>(document.Resolve(widget["Rect"]));
        var x = PdfMatrix.Number(rect[0]);
        var y = PdfMatrix.Number(rect[1]);
        var name = edit.AddResource("XObject", "Field", normal);
        edit.Append(FormattableString.Invariant($"q 1 0 0 1 {x} {y} cm /{name} Do Q\n"));
        edit.SetEntry("Annots", null);
        edit.Commit(update);
        return update.Build().Bytes;
    }
}
