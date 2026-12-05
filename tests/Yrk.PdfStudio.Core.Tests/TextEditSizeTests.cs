using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>Edited text must come out the size it was, however the PDF set that size.</summary>
public sealed class TextEditSizeTests : IDisposable
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");
    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-editsize-");

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(recursive: true);
    }

    [Theory]
    [InlineData(1, 24)]  // Size 1, scaled by the text matrix (browsers, printers, converters).
    [InlineData(24, 1)]  // Size 24, no scaling.
    [InlineData(12, 2)]  // Both.
    public async Task The_size_on_the_page_is_read_whatever_sets_it(double tf, double scale)
    {
        var path = ScaledPdf(Path.Combine(_folder.FullName, "scaled.pdf"), tf, scale);
        await using var document = await _engine.OpenAsync(path);

        var line = await document.GetTextLineAtAsync(0, new NormalizedPoint(0.15, 1 - (705.0 / 842)));

        Assert.NotNull(line);
        Assert.Equal(24, line.FontSize, 1);
    }

    [Fact]
    public async Task Edited_Thai_and_English_lines_keep_their_height()
    {
        await using var document = await _engine.OpenAsync(SamplePath); // Printed from Edge: drawn at 0.75 pt per pixel.
        var pageHeight = document.PageSizes[0].Height;
        foreach (var y in new[] { 0.12, 0.20, 0.24 })
        {
            var line = await document.GetTextLineAtAsync(0, new NormalizedPoint(0.2, y));
            Assert.NotNull(line);

            var family = MainViewModel.ResolveFamily(line.FontName);
            var blocks = Sta.Run(() =>
            {
                var shaped = TextShaper.Shape(line.Text, family, line.IsBold, line.IsItalic, line.FontSize);
                var topLeft = new NormalizedPoint(line.BaselineStart.X, line.BaselineStart.Y - (shaped.Baseline / pageHeight));
                return TextShaper.ToBlocks([(0, topLeft, line.Color, shaped)]);
            });
            var output = Path.Combine(_folder.FullName, $"edited-{y.ToString("0.00", CultureInfo.InvariantCulture)}.pdf");
            File.WriteAllBytes(output, PdfTextEditor.Apply(File.ReadAllBytes(SamplePath), [new PdfTextEdit(0, line.Bounds, blocks[0])]));

            await using var edited = await _engine.OpenAsync(output);
            var after = await edited.GetTextLineAtAsync(0, new NormalizedPoint(line.Bounds.X + 0.01, line.Bounds.Y + (line.Bounds.Height / 2)));
            Assert.NotNull(after);
            Assert.Equal(line.FontSize, after.FontSize, 0);
            Assert.Equal(line.Bounds.Height * pageHeight, after.Bounds.Height * pageHeight, 0); // Within half a point.
        }
    }

    [Theory]
    [InlineData("Tahoma")]
    [InlineData("Courier New")]
    public async Task A_substitute_font_is_sized_to_look_as_tall(string substitute)
    {
        await using var document = await _engine.OpenAsync(SamplePath);
        var pageHeight = document.PageSizes[0].Height;
        foreach (var y in new[] { 0.12, 0.24 }) // An English heading and a Thai line.
        {
            var line = await document.GetTextLineAtAsync(0, new NormalizedPoint(0.2, y));
            Assert.NotNull(line);

            var size = Sta.Run(() => MainViewModel.MatchSize(line, substitute));
            var blocks = Sta.Run(() =>
            {
                var shaped = TextShaper.Shape(line.Text, substitute, line.IsBold, line.IsItalic, size);
                var topLeft = new NormalizedPoint(line.BaselineStart.X, line.BaselineStart.Y - (shaped.Baseline / pageHeight));
                return TextShaper.ToBlocks([(0, topLeft, line.Color, shaped)]);
            });
            var output = Path.Combine(_folder.FullName, $"substitute-{substitute}-{y.ToString("0.00", CultureInfo.InvariantCulture)}.pdf");
            File.WriteAllBytes(output, PdfTextEditor.Apply(File.ReadAllBytes(SamplePath), [new PdfTextEdit(0, line.Bounds, blocks[0])]));

            await using var edited = await _engine.OpenAsync(output);
            var after = await edited.GetTextLineAtAsync(0, new NormalizedPoint(line.Bounds.X + 0.01, line.Bounds.Y + (line.Bounds.Height / 2)));
            Assert.NotNull(after);
            var before = Assert.IsType<double>(line.InkHeightPoints);
            var afterHeight = Assert.IsType<double>(after.InkHeightPoints);
            Assert.InRange(afterHeight, before * 0.85, before * 1.15);
        }
    }

    [Fact]
    public async Task A_subset_TH_Sarabun_line_is_matched_to_rendered_ink()
    {
        const string phrase = "ดาวเหนือ กลางฟ้า";
        const double originalSize = 16;
        const double expectedSize = 10.5;
        var blank = ScaledPdf(Path.Combine(_folder.FullName, "blank.pdf"), 1, 1, text: "");
        var block = Sta.Run(() =>
        {
            var fontFolder = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar;
            var shaped = TextShaper.Shape(phrase, new Uri(fontFolder).AbsoluteUri + "#Sarabun", false, false, expectedSize);
            return Assert.Single(TextShaper.ToBlocks([(0, new NormalizedPoint(.12, .12), new PdfColor(0, 0, 0), shaped)]));
        });
        var run = Assert.Single(block.Runs);
        Assert.StartsWith("Sarabun", run.Font.PostScriptName);
        var ratio = expectedSize / originalSize;
        var embedded = run.Font with
        {
            PostScriptName = "THSarabunNew",
            Data = EnlargeFontEm(run.Font.Data, ratio),
            Widths = run.Font.Widths.ToDictionary(g => g.Key, g => g.Value * ratio),
            Ascent = 1100,
            Descent = -400,
        };
        var source = PdfTextWriter.AddText(File.ReadAllBytes(blank),
            [block with { Runs = [run with { Font = embedded, FontSize = originalSize }] }]);
        await using var document = await _engine.OpenBytesAsync(source, "thai-subset.pdf");
        var line = await document.GetTextLineAtAsync(0, new NormalizedPoint(.125, .124));
        Assert.NotNull(line);
        Assert.Equal(phrase, line.Text);
        Assert.Equal("THSarabunNew", line.FontName);
        Assert.Equal(originalSize, line.FontSize, 3);

        // Read painted pixels independently of PDFium's text boxes.
        const int pixelsPerPoint = 12;
        var bitmap = await document.RenderPageRegionAsync(0, 595 * pixelsPerPoint, 842 * pixelsPerPoint,
            new PdfPixelRegion(65 * pixelsPerPoint, 95 * pixelsPerPoint, 140 * pixelsPerPoint, 30 * pixelsPerPoint));
        var rows = Enumerable.Range(0, bitmap.Height).Where(y => RowHasInk(y)).ToArray();
        bool RowHasInk(int y)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.Pixels[y * bitmap.Stride + x * 4] < 128) return true;
            }
            return false;
        }

        Assert.NotEmpty(rows);
        var paintedHeight = (double)(rows[^1] - rows[0] + 1) / pixelsPerPoint;
        var (family, exact, size, inkHeight) = Sta.Run(() =>
        {
            var family = MainViewModel.ResolveFamily(line.FontName, out var exact, new Dictionary<string, string>());
            var size = MainViewModel.MatchSize(line, family);
            var formatted = new FormattedText(line.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(BundledFonts.Locate(family)), size, Brushes.Black, 1);
            return (family, exact, size, formatted.BuildGeometry(new Point()).Bounds.Height);
        });
        Assert.Equal(BundledFonts.Sarabun, family);
        Assert.False(exact);
        Assert.Equal(expectedSize, size);
        Assert.InRange(Assert.IsType<double>(line.InkHeightPoints), paintedHeight * .90, paintedHeight * 1.10);
        Assert.InRange(inkHeight, paintedHeight * .90, paintedHeight * 1.10);
    }

    [Fact]
    public async Task A_tall_unpainted_space_remains_in_the_edit_box_but_not_in_ink_height()
    {
        const string space = "500 0 0 -500 500 1250 d1";
        var path = SinglePagePdf(Path.Combine(_folder.FullName, "tall-space.pdf"),
            "BT /F1 16 Tf 72 700 Td (H) Tj /Space 16 Tf ( ) Tj /F1 16 Tf (H) Tj ET",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type3 /FontBBox [0 -500 500 1250] /FontMatrix [.001 0 0 .001 0 0] " +
            "/CharProcs << /space 7 0 R >> /Encoding << /Differences [32 /space] >> " +
            "/FirstChar 32 /LastChar 32 /Widths [500] /Resources << >> >>",
            $"<< /Length {space.Length} >>\nstream\n{space}\nendstream");
        await using var document = await _engine.OpenAsync(path);
        var line = await document.GetTextLineAtAsync(0, new NormalizedPoint(76.0 / 595, 1 - 705.0 / 842));
        Assert.NotNull(line);
        Assert.Equal("H H", line.Text);
        var ink = Assert.IsType<double>(line.InkHeightPoints);
        Assert.InRange(ink, 10, 13);
        Assert.True(line.Bounds.Height * document.PageSizes[0].Height > ink * 1.5);
        var size = Sta.Run(() => MainViewModel.MatchSize(line, "Arial"));
        Assert.Equal(16, size);
    }

    [Theory]
    [InlineData("THSarabunNew", "thsarabunnew", "TH Sarabun New")]
    [InlineData("THSarabunPSK", "thsarabunpsk", "TH SarabunPSK")]
    [InlineData("TH SarabunPSK", "thsarabunpsk", "TH SarabunPSK")]
    [InlineData("TH Sarabun New", "thsarabunnew", "TH Sarabun New")]
    [InlineData("ABCDEF+THSarabunNew-Bold", "thsarabunnew", "TH Sarabun New")]
    [InlineData("ZXCVBN+TH SarabunPSK-Italic", "thsarabunpsk", "TH SarabunPSK")]
    public void TH_Sarabun_uses_the_installed_family_or_is_reported_as_a_substitution(string name, string key, string installed)
    {
        Sta.Run(() =>
        {
            var families = new Dictionary<string, string>();
            Assert.Equal(BundledFonts.Sarabun, MainViewModel.ResolveFamily(name, out var exact, families));
            Assert.False(exact);
            families[key] = installed;
            Assert.Equal(installed, MainViewModel.ResolveFamily(name, out exact, families));
            Assert.True(exact);
            return true;
        });
    }

    [Theory]
    [InlineData("TimesNewRomanPSMT", "Times New Roman")]
    [InlineData("ArialMT", "Arial")]
    [InlineData("LeelawadeeUI", "Leelawadee UI")]
    public async Task Installed_fonts_keep_their_font_and_size_when_clicked(string pdfFont, string installed)
    {
        await using var app = new AppTestHarness();
        var path = ScaledPdf(app.PathFor("installed.pdf"), 1, 1, text: "");
        var block = Sta.Run(() =>
        {
            var text = installed == "Leelawadee UI" ? "ดาวเหนือ กลางฟ้า" : "Hello World 123";
            var shaped = TextShaper.Shape(text, installed, false, false, 16);
            return Assert.Single(TextShaper.ToBlocks([(0, new NormalizedPoint(.12, .12), new PdfColor(0, 0, 0), shaped)]));
        });
        // Embed the font so PDFium keeps the PostScript name instead of substituting a built-in Type 1 alias.
        var run = Assert.Single(block.Runs);
        File.WriteAllBytes(path, PdfTextWriter.AddText(File.ReadAllBytes(path),
            [block with { Runs = [run with { Font = run.Font with { PostScriptName = pdfFont } }] }]));
        Assert.True(await app.OpenAsync(path));
        await Sta.Run(async () =>
        {
            var point = new NormalizedPoint(.125, .135);
            app.Model.CurrentTool = AnnotationTool.EditText;
            Assert.True(app.Model.BeginPageGesture(app.Model.Pages[0], point));
            await app.Model.EndPageGesture(point);
            var edit = Assert.IsType<TextEditViewModel>(app.Model.ActiveTextEdit);
            Assert.Equal(installed, edit.FontFamilyName);
            Assert.Equal(16, edit.FontSize);
            Assert.Empty(app.Model.StatusMessage);
        });
    }

    // Keep the same bundled outlines while making them smaller relative to the nominal point size.
    private static byte[] EnlargeFontEm(byte[] subset, double ratio)
    {
        var data = (byte[])subset.Clone();
        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        var headRecord = Enumerable.Range(0, tableCount).Select(i => 12 + 16 * i)
            .Single(i => data.AsSpan(i, 4).SequenceEqual("head"u8));
        var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(headRecord + 8));
        var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(headRecord + 12));
        var unitsPerEm = data.AsSpan(offset + 18, 2);
        BinaryPrimitives.WriteUInt16BigEndian(unitsPerEm, (ushort)Math.Round(BinaryPrimitives.ReadUInt16BigEndian(unitsPerEm) / ratio));

        // Updating unitsPerEm also changes the head table checksum and the font checksum adjustment.
        var adjustment = data.AsSpan(offset + 8, 4);
        adjustment.Clear();
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(headRecord + 4), Checksum(data.AsSpan(offset, (length + 3) & ~3)));
        BinaryPrimitives.WriteUInt32BigEndian(adjustment, unchecked(0xB1B0AFBAu - Checksum(data)));
        return data;

        static uint Checksum(ReadOnlySpan<byte> bytes)
        {
            uint sum = 0;
            for (var i = 0; i < bytes.Length; i += 4)
            {
                sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes[i..]));
            }
            return sum;
        }
    }

    private static string ScaledPdf(string path, double tf, double scale, string text = "Hello World 123")
    {
        var content = FormattableString.Invariant($"BT /F1 {tf} Tf {scale} 0 0 {scale} 72 700 Tm ({text}) Tj ET");
        return SinglePagePdf(path, content, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
    }

    private static string SinglePagePdf(string path, string content, string font, params string[] spacingObjects)
    {
        var resources = spacingObjects.Length == 0 ? "/F1 5 0 R" : "/F1 5 0 R /Space 6 0 R";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << {resources} >> >> /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            font,
            ..spacingObjects,
        ];
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllText(path, pdf.ToString(), Encoding.Latin1);
        return path;
    }
}
