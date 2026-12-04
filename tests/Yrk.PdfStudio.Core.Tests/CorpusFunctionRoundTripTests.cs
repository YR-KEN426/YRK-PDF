using System.Security.Cryptography.X509Certificates;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Compression;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Signatures;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>
/// Step 4 (1.2.7) layer 2: the editing functions of Core run against every synthetic corpus shape.
/// Each test opens a corpus file, applies one function, saves, reopens and compares the result.
/// Anything placed on a page is judged from the rendered picture, not only from the PDF structure.
/// </summary>
/// <remarks>
/// Tests skipped with a B-xxx code mark a program bug found here; see docs/audit/findings.md.
/// All documents are generated at run time by <see cref="CorpusPdfFactory"/>; nothing is committed.
/// </remarks>
[Collection("Corpus")]
public sealed class CorpusFunctionRoundTripTests : IDisposable
{
    private static readonly string FontFamily = new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + System.IO.Path.DirectorySeparatorChar).AbsoluteUri + "#Sarabun";
    private static readonly DateTime Today = new(2026, 12, 1);
    private static readonly Lazy<X509Certificate2> Signer = new(() => X509CertificateLoader.LoadPkcs12(
        DigitalIdFactory.CreateSelfSigned("Corpus Function Signer", null, null, "corpus-fn"), "corpus-fn", X509KeyStorageFlags.EphemeralKeySet));
    private static readonly PdfVerifyOptions Offline = new(CheckRevocation: false);

    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-corpus-fn-");
    private int _counter;

    public void Dispose()
    {
        _engine.Dispose();
        // Interop check (plan step 12): YRK_CORPUS_KEEP_DIR keeps the output PDFs for qpdf/veraPDF.
        if (Environment.GetEnvironmentVariable("YRK_CORPUS_KEEP_DIR") is { Length: > 0 } keep && System.IO.Path.IsPathRooted(keep))
        {
            var target = Directory.CreateDirectory(System.IO.Path.Combine(keep, _folder.Name));
            foreach (var pdf in _folder.EnumerateFiles("*.pdf", SearchOption.AllDirectories))
                pdf.CopyTo(System.IO.Path.Combine(target.FullName, pdf.Name), overwrite: true);
        }
        _folder.Delete(recursive: true);
    }

    // ---------------------------------------------------------------- helpers

    private Task<CorpusSample> Make(string name) => CorpusPdfFactory.CreateAsync(name, _folder.FullName, _engine);

    private string Next(string stem) => System.IO.Path.Combine(_folder.FullName, $"{stem}-{++_counter}.pdf");

    private Task<IPdfDocument> Open(string path, string? password = null) => _engine.OpenAsync(path, password);

    private static async Task<PdfBitmap> Render(IPdfDocument document, int page)
    {
        var size = document.PageSizes[page];
        return await document.RenderPageAsync(page, (int)Math.Round(size.Width), (int)Math.Round(size.Height));
    }

    private static (int R, int G, int B) Px(PdfBitmap bitmap, int x, int y)
    {
        var i = (y * bitmap.Stride) + (x * 4);
        return (bitmap.Pixels[i + 2], bitmap.Pixels[i + 1], bitmap.Pixels[i]);
    }

    private sealed record Changed(int Count, int MinX, int MinY, int MaxX, int MaxY);

    /// <summary>The pixels whose colour moved by more than <paramref name="threshold"/> (sum of channels), and their bounding box.</summary>
    private static Changed Diff(PdfBitmap a, PdfBitmap b, int threshold = 90)
    {
        Assert.Equal((a.Width, a.Height), (b.Width, b.Height));
        int count = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (var y = 0; y < a.Height; y++)
        for (var x = 0; x < a.Width; x++)
        {
            var (r1, g1, b1) = Px(a, x, y);
            var (r2, g2, b2) = Px(b, x, y);
            if (Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2) <= threshold) continue;
            count++;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        return new(count, minX, minY, maxX, maxY);
    }

    private static void AssertInside(Changed changed, double left, double top, double right, double bottom, double margin, string what)
    {
        Assert.True(changed.Count > 0, $"{what}: nothing changed in the picture.");
        Assert.True(changed.MinX >= left - margin && changed.MaxX <= right + margin && changed.MinY >= top - margin && changed.MaxY <= bottom + margin,
            $"{what}: changed pixels ({changed.MinX},{changed.MinY})-({changed.MaxX},{changed.MaxY}) are not inside ({left:0},{top:0})-({right:0},{bottom:0}).");
    }

    private static (double L, double T, double R, double B) Pixels(NormalizedRect rect, PdfBitmap bitmap) =>
        (rect.X * bitmap.Width, rect.Y * bitmap.Height, (rect.X + rect.Width) * bitmap.Width, (rect.Y + rect.Height) * bitmap.Height);

    private static (IReadOnlyList<PdfTextBlock> Blocks, TextShaper.ShapedLine Line) Shape(int page, NormalizedPoint at, string text, PdfColor color, double size = 18)
    {
        var shaped = Sta.Run(() => TextShaper.Shape(text, FontFamily, false, false, size));
        return (Sta.Run(() => TextShaper.ToBlocks([(page, at, color, shaped)])), shaped);
    }

    private static PdfImage Solid(int width, int height, byte b, byte g, byte r)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = b; pixels[i + 1] = g; pixels[i + 2] = r; pixels[i + 3] = 255; }
        return new(width, height, pixels);
    }

    private static bool IsRed((int R, int G, int B) p) => p.R > 200 && p.G < 70 && p.B < 70;

    private static (int Rotation, double X0, double Y0, double X1, double Y1)[] Geometry(string path, string? password) =>
        CosDocument.Load(File.ReadAllBytes(path), password).GetPages().Select(page =>
            (page.Rotate, page.CropBox.X0, page.CropBox.Y0, page.CropBox.X1, page.CropBox.Y1)).ToArray();

    private static async Task<string[]> Texts(IPdfDocument document)
    {
        var texts = new List<string>();
        for (var page = 0; page < document.PageCount; page++) texts.Add(await document.GetPageTextAsync(page));
        return [.. texts];
    }

    /// <summary>The words of a page, sorted, so two readings of the same page compare equal whatever their order.</summary>
    private static string Words(string text) =>
        string.Join(' ', text.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));

    private static NormalizedRect Union(IReadOnlyList<NormalizedRect> rects)
    {
        var x = rects.Min(r => r.X); var y = rects.Min(r => r.Y);
        return new(x, y, rects.Max(r => r.X + r.Width) - x, rects.Max(r => r.Y + r.Height) - y);
    }

    public static IEnumerable<object[]> PlainShapes => [["scan"], ["word-like"], ["mixed-pages"], ["thai"], ["form"], ["password"]];

    public static IEnumerable<object[]> UnprotectedShapes => [["scan"], ["word-like"], ["mixed-pages"], ["thai"], ["form"]];

    // ---------------------------------------------------------------- F-EDIT-006: add text (Thai included)

    [Theory]
    [MemberData(nameof(PlainShapes))]
    public async Task Added_text_appears_in_the_picture_where_it_was_placed_and_in_the_text_layer(string name)
    {
        var sample = await Make(name);
        const string words = "ทดสอบ YRK น้ำใจ 123";
        var at = new NormalizedPoint(.15, .45);
        var (blocks, line) = Shape(0, at, words, new PdfColor(0, 0, 0));
        var all = Enumerable.Range(0, sample.Pages).SelectMany(p => Shape(p, at, words, new PdfColor(0, 0, 0)).Blocks).ToArray();
        var before = new List<PdfBitmap>();
        string[] textsBefore;
        PdfPageSize[] sizes;
        await using (var original = await Open(sample.Path, sample.Password))
        {
            sizes = original.PageSizes.ToArray();
            textsBefore = await Texts(original);
            for (var p = 0; p < sample.Pages; p++) before.Add(await Render(original, p));
        }

        var saved = Next(name + "-text");
        File.WriteAllBytes(saved, PdfTextWriter.AddText(File.ReadAllBytes(sample.Path), all, sample.Password));

        await using var reopened = await Open(saved, sample.Password);
        Assert.Equal(sample.Pages, reopened.PageCount);
        Assert.Equal(sizes, reopened.PageSizes.ToArray());
        Assert.Equal(Geometry(sample.Path, sample.Password), Geometry(saved, sample.Password));
        Assert.Equal(sample.Password is not null, reopened.IsEncrypted);
        for (var p = 0; p < sample.Pages; p++)
        {
            var text = await reopened.GetPageTextAsync(p);
            Assert.Contains("ทดสอบ", text, StringComparison.Ordinal);
            Assert.Contains("YRK", text, StringComparison.Ordinal);
            Assert.Contains("น้ำใจ", text, StringComparison.Ordinal);
            Assert.Contains(textsBefore[p].Trim(), text, StringComparison.Ordinal); // The old words survive.
            var after = await Render(reopened, p);
            var x = at.X * after.Width; var y = at.Y * after.Height;
            AssertInside(Diff(before[p], after), x, y, x + line.Width, y + line.Height, 10, $"{name} page {p + 1}");
        }
    }

    // ---------------------------------------------------------------- F-PAGE-014/015: watermark, header/footer, page numbers

    [Theory]
    [MemberData(nameof(PlainShapes))]
    public async Task Watermark_tints_the_middle_of_every_page_and_page_numbers_are_text(string name)
    {
        var sample = await Make(name);
        var settings = new PageMarkSettings
        {
            Watermark = "DRAFT",
            WatermarkAngle = 0,
            WatermarkColor = new PdfColor(220, 0, 0),
            WatermarkOpacity = 0.25,
            FooterCenter = "Page {page} of {pages}",
        };
        PdfPageSize[] sizes;
        var before = new List<PdfBitmap>();
        await using (var original = await Open(sample.Path, sample.Password))
        {
            sizes = original.PageSizes.ToArray();
            for (var p = 0; p < sample.Pages; p++) before.Add(await Render(original, p));
        }

        var blocks = Sta.Run(() => PageMarks.ToBlocks(settings, sizes, Enumerable.Range(0, sample.Pages).ToArray(), "corpus.pdf", Today));
        var saved = Next(name + "-mark");
        File.WriteAllBytes(saved, PdfTextWriter.AddText(File.ReadAllBytes(sample.Path), blocks, sample.Password));

        await using var reopened = await Open(saved, sample.Password);
        Assert.Equal(sizes, reopened.PageSizes.ToArray());
        for (var p = 0; p < sample.Pages; p++)
        {
            var text = await reopened.GetPageTextAsync(p);
            Assert.Contains("DRAFT", text, StringComparison.Ordinal);
            Assert.Contains($"Page {p + 1} of {sample.Pages}", text, StringComparison.Ordinal);
            var after = await Render(reopened, p);
            long sx = 0, sy = 0; var tint = 0;
            for (var y = 0; y < after.Height; y++)
            for (var x = 0; x < after.Width; x++)
            {
                var (r, g, b) = Px(after, x, y);
                var (r0, g0, b0) = Px(before[p], x, y);
                if (r - g > 30 && r - b > 30 && !(r0 - g0 > 30 && r0 - b0 > 30)) { tint++; sx += x; sy += y; }
            }
            Assert.True(tint > 200, $"{name} page {p + 1}: expected a see-through red watermark, found {tint} tinted pixels.");
            Assert.InRange(sx / (double)tint / after.Width, .35, .65); // Centred.
            Assert.InRange(sy / (double)tint / after.Height, .35, .65);
        }
    }

    // ---------------------------------------------------------------- F-SIGN-008/009, F-EDIT-012: picture / stamp life cycle

    [Theory]
    [MemberData(nameof(PlainShapes))]
    public async Task A_placed_picture_shows_at_its_place_moves_and_goes_away_again(string name)
    {
        var sample = await Make(name);
        var group = Guid.NewGuid();
        var rect = new NormalizedRect(.30, .30, .20, .10);
        int[] pages = sample.Pages > 1 ? [0, sample.Pages - 1] : [0];
        var before = new Dictionary<int, PdfBitmap>();
        string[] textsBefore;
        await using (var original = await Open(sample.Path, sample.Password))
        {
            textsBefore = await Texts(original);
            foreach (var p in pages) before[p] = await Render(original, p);
        }

        var step1 = Next(name + "-placed");
        await using (var document = await Open(sample.Path, sample.Password))
        {
            foreach (var p in pages)
                await document.AddImageAsync(p, Solid(40, 40, 0, 0, 255), rect, style: new(Mark: new(YrkMarkKind.Stamp, group)));
            await document.SaveAsync(step1);
        }

        var step2 = Next(name + "-moved");
        await using (var placed = await Open(step1, sample.Password))
        {
            Assert.Equal(textsBefore, await Texts(placed));
            foreach (var p in pages)
            {
                var item = Assert.Single(await placed.GetPageItemsAsync(p), i => i.Group == group.ToString("N"));
                Assert.Equal(YrkMarkKind.Stamp, item.Kind);
                var after = await Render(placed, p);
                var (l, t, r, b) = Pixels(rect, after);
                AssertInside(Diff(before[p], after), l, t, r, b, 3, $"{name} page {p + 1} placed");
                Assert.True(IsRed(Px(after, (int)((l + r) / 2), (int)((t + b) / 2))), "The middle of the picture is not red.");
            }

            foreach (var p in pages)
            {
                var item = Assert.Single(await placed.GetPageItemsAsync(p), i => i.Group == group.ToString("N"));
                await placed.MovePageItemAsync(item.Reference, new(.20, .10));
            }

            await placed.SaveAsync(step2);
        }

        var step3 = Next(name + "-removed");
        await using (var moved = await Open(step2, sample.Password))
        {
            foreach (var p in pages)
            {
                var after = await Render(moved, p);
                var (l, t, r, b) = Pixels(rect with { X = .50, Y = .40 }, after);
                AssertInside(Diff(before[p], after), l, t, r, b, 3, $"{name} page {p + 1} moved");
                Assert.True(IsRed(Px(after, (int)((l + r) / 2), (int)((t + b) / 2))));
            }

            foreach (var p in pages)
            {
                var item = Assert.Single(await moved.GetPageItemsAsync(p), i => i.Group == group.ToString("N"));
                await moved.RemovePageItemAsync(item.Reference);
            }

            await moved.SaveAsync(step3);
        }

        await using var removed = await Open(step3, sample.Password);
        foreach (var p in pages)
        {
            Assert.DoesNotContain(await removed.GetPageItemsAsync(p), i => i.Group == group.ToString("N"));
            Assert.True(Diff(before[p], await Render(removed, p)).Count < 20, $"{name} page {p + 1}: the removed picture left marks.");
        }
        Assert.Equal(textsBefore, await Texts(removed));
    }

    // ---------------------------------------------------------------- F-SEC-006/007: redaction

    [Theory]
    [InlineData("word-like", "report")]
    [InlineData("thai", "ภาษาไทย")]
    [InlineData("password", "report")]
    [InlineData("form", "Application")]
    [InlineData("mixed-pages", "Corpus")]
    public async Task Redacted_words_cannot_be_found_any_more_and_the_box_is_black(string name, string query)
    {
        var sample = await Make(name);
        NormalizedRect[] areas;
        await using (var original = await Open(sample.Path, sample.Password))
            areas = (await original.FindTextAsync(0, query, PdfSearchOptions.None)).Select(m => Union(m.Rects)).ToArray();
        Assert.NotEmpty(areas);

        var result = await PdfRedactor.RedactAsync(File.ReadAllBytes(sample.Path), areas.Select(a => new PdfRedactionArea(0, a)).ToArray(), _engine, password: sample.Password);

        var saved = Next(name + "-redacted");
        File.WriteAllBytes(saved, result.Output);
        await using var redacted = await Open(saved, sample.Password);
        Assert.Equal(sample.Pages, redacted.PageCount);
        Assert.Equal(sample.Password is not null, redacted.IsEncrypted); // A protected file is protected again.
        Assert.Empty(await redacted.FindTextAsync(0, query, PdfSearchOptions.None));
        Assert.DoesNotContain(query, await redacted.GetPageTextAsync(0), StringComparison.Ordinal);
        var picture = await Render(redacted, 0);
        foreach (var area in areas)
        {
            Assert.Equal(string.Empty, (await redacted.GetTextInAreaAsync(0, area)).Trim());
            var (l, t, r, b) = Pixels(area, picture);
            var (red, green, blue) = Px(picture, (int)((l + r) / 2), (int)((t + b) / 2));
            Assert.True(red < 40 && green < 40 && blue < 40, $"{name}: the redacted box is not black.");
        }
        if (name == "mixed-pages") // Other pages keep their own words.
            Assert.Contains("page 2", await redacted.GetPageTextAsync(1), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Redacting_a_scan_blackens_the_area_in_the_picture_and_keeps_the_rest()
    {
        var sample = await Make("scan");
        var input = File.ReadAllBytes(sample.Path);
        var structure = CosDocument.Load(input);
        var originalImage = Assert.Single(structure.ObjectIds.Select(structure.GetObject).OfType<CosStream>(),
            stream => structure.Resolve(stream.Dictionary["Subtype"]) is CosName { Value: "Image" });
        Assert.False(originalImage.Data.IsEmpty);
        Assert.True(input.AsSpan().IndexOf(originalImage.Data.Span) >= 0);
        var area = new NormalizedRect(.17, .14, .50, .02);
        PdfBitmap before;
        await using (var original = await Open(sample.Path))
            before = await Render(original, 0);
        var (l, t, r, b) = Pixels(area, before);
        Assert.True(Enumerable.Range((int)l + 5, (int)(r - l) - 10).Any(x => Px(before, x, (int)((t + b) / 2) - 2) is { R: < 100 } || Px(before, x, (int)((t + b) / 2) + 2) is { R: < 100 } || Px(before, x, (int)t + 4) is { R: < 100 }),
            "The corpus scan has no dark line under the box.");

        var result = await PdfRedactor.RedactAsync(input, [new PdfRedactionArea(0, area)], _engine, new WpfImageCodec());

        Assert.Equal([0], result.ImagePages);
        var saved = Next("scan-redacted");
        File.WriteAllBytes(saved, result.Output);
        // Scan the entire saved file, including any bytes no longer referenced by a page or xref.
        Assert.True(File.ReadAllBytes(saved).AsSpan().IndexOf(originalImage.Data.Span) < 0,
            "The original scan image stream is still recoverable from the saved PDF.");
        await using var redacted = await Open(saved);
        var after = await Render(redacted, 0);
        for (var y = (int)t + 2; y < (int)b - 2; y += 3)
        for (var x = (int)l + 2; x < (int)r - 2; x += 7)
            Assert.True(Px(after, x, y).R < 40, $"({x},{y}) under the box is not black.");
        AssertInside(Diff(before, after), l, t, r, b, 4, "scan redaction");
    }

    // ---------------------------------------------------------------- F-PAGE-001..007: page tools

    [Theory]
    [MemberData(nameof(PlainShapes))]
    public async Task Rotating_the_first_page_a_quarter_turn_changes_only_that_page(string name)
    {
        var sample = await Make(name);
        PdfPageSize[] sizes; string[] texts; PdfBitmap first;
        await using (var original = await Open(sample.Path, sample.Password))
        {
            sizes = original.PageSizes.ToArray(); texts = await Texts(original); first = await Render(original, 0);
        }

        var saved = Next(name + "-rotated");
        await using (var document = await Open(sample.Path, sample.Password))
        {
            await document.RotatePagesAsync([0], 1);
            await document.SaveAsync(saved);
        }

        await using var reopened = await Open(saved, sample.Password);
        Assert.Equal(sample.Pages, reopened.PageCount);
        Assert.Equal(sizes[0].Height, reopened.PageSizes[0].Width, 1);
        Assert.Equal(sizes[0].Width, reopened.PageSizes[0].Height, 1);
        for (var p = 1; p < sample.Pages; p++) Assert.Equal(sizes[p], reopened.PageSizes[p]);
        // Pdfium lists a turned page's words in a new reading order, so compare the words, not their order.
        Assert.Equal(texts.Select(Words), (await Texts(reopened)).Select(Words));
        Assert.Equal(sample.Password is not null, reopened.IsEncrypted);
        var geometry = Geometry(saved, sample.Password);
        Assert.Equal((Geometry(sample.Path, sample.Password)[0].Rotation + 90) % 360, geometry[0].Rotation);

        // The picture turned clockwise: old (x, y) is now (H - 1 - y, x).
        var turned = await Render(reopened, 0);
        int match = 0, total = 0;
        for (var y = 8; y < first.Height - 8; y += 9)
        for (var x = 8; x < first.Width - 8; x += 9)
        {
            total++;
            var (r1, g1, b1) = Px(first, x, y);
            var (r2, g2, b2) = Px(turned, first.Height - 1 - y, x);
            if (Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2) < 120) match++;
        }
        Assert.True(match > total * .93, $"{name}: only {match} of {total} sample points moved where a clockwise turn puts them.");
    }

    [Fact]
    public async Task Delete_move_and_insert_pages_keep_each_page_with_its_size_rotation_and_words()
    {
        var sample = await Make("mixed-pages");
        var word = await Make("word-like");
        var thai = await Make("thai");
        PdfPageSize[] sizes; string[] texts; (int Rotation, double X0, double Y0, double X1, double Y1)[] geometry;
        await using (var original = await Open(sample.Path)) { sizes = original.PageSizes.ToArray(); texts = await Texts(original); geometry = Geometry(sample.Path, null); }
        await using var source = await Open(word.Path);
        var sourceTexts = await Texts(source);
        var sourceGeometry = Geometry(word.Path, null);
        var allTexts = texts.Concat(sourceTexts).ToArray();
        Assert.All(allTexts, text => Assert.False(string.IsNullOrWhiteSpace(text)));
        Assert.Equal(allTexts.Length, allTexts.Distinct(StringComparer.Ordinal).Count());

        var saved = Next("mixed-edited");
        await using (var document = await Open(sample.Path))
        {
            await document.DeletePagesAsync([1]);                 // pages 1,3,4 remain
            await document.MovePagesAsync([2], 0);                 // order: 4,1,3
            await document.InsertPagesAsync(source, 1, [0, 2]);    // 4, report 1, report 3, 1, 3
            await document.SaveAsync(saved);
        }

        await using var reopened = await Open(saved);
        Assert.Equal(5, reopened.PageCount);
        var texts2 = await Texts(reopened);
        Assert.Equal([texts[3], sourceTexts[0], sourceTexts[2], texts[0], texts[2]], texts2);
        Assert.Equal([sizes[3], source.PageSizes[0], source.PageSizes[2], sizes[0], sizes[2]], reopened.PageSizes.ToArray());
        Assert.Equal([geometry[3], sourceGeometry[0], sourceGeometry[2], geometry[0], geometry[2]], Geometry(saved, null));

        // Extract two of them and join the pieces with the Thai page.
        var piece = Next("piece");
        await reopened.ExtractPagesAsync([0, 4], piece);
        await using (var extracted = await Open(piece))
        {
            Assert.Equal(2, extracted.PageCount);
            Assert.Equal(reopened.PageSizes[0], extracted.PageSizes[0]);
            Assert.Equal(reopened.PageSizes[4], extracted.PageSizes[1]);
            Assert.Equal(texts2[0], await extracted.GetPageTextAsync(0));
            Assert.Equal(texts2[4], await extracted.GetPageTextAsync(1));
            var joined = Next("joined");
            await using var thaiDoc = await Open(thai.Path);
            await _engine.CombineAsync([extracted, thaiDoc], joined);
            await using var combined = await Open(joined);
            Assert.Equal(3, combined.PageCount);
            Assert.Contains(CorpusPdfFactory.ThaiText, await combined.GetPageTextAsync(2), StringComparison.Ordinal);
            Assert.Equal(reopened.PageSizes[0], combined.PageSizes[0]);
        }
    }

    [Fact]
    public async Task Combining_every_shape_and_splitting_it_again_returns_the_same_pages()
    {
        string[] names = ["scan", "word-like", "mixed-pages", "thai", "form"];
        var samples = new List<CorpusSample>();
        foreach (var name in names) samples.Add(await Make(name));
        var sources = new List<IPdfDocument>();
        try
        {
            foreach (var s in samples) sources.Add(await Open(s.Path));
            var joined = Next("everything");
            await _engine.CombineAsync(sources, joined);
            await using var combined = await Open(joined);
            Assert.Equal(samples.Sum(s => s.Pages), combined.PageCount);

            var offset = 0;
            for (var i = 0; i < samples.Count; i++)
            {
                var piece = Next(names[i] + "-piece");
                await combined.ExtractPagesAsync(Enumerable.Range(offset, samples[i].Pages).ToArray(), piece);
                await using var back = await Open(piece);
                Assert.Equal(sources[i].PageCount, back.PageCount);
                Assert.Equal(sources[i].PageSizes.ToArray(), back.PageSizes.ToArray());
                Assert.Equal(await Texts(sources[i]), await Texts(back));
                var a = await Render(sources[i], 0); var b = await Render(back, 0);
                Assert.True(Diff(a, b).Count < a.Width * a.Height / 200, $"{names[i]}: first page looks different after combine and split.");
                offset += samples[i].Pages;
            }
        }
        finally
        {
            foreach (var source in sources) await source.DisposeAsync();
        }
    }

    // ---------------------------------------------------------------- F-FORM-001: fill a form

    [Fact]
    public async Task Filled_form_values_survive_saving_twice_and_show_in_the_picture()
    {
        var sample = await Make("form");
        PdfBitmap before;
        PdfFormField name, agree, province, id;
        await using (var original = await Open(sample.Path))
        {
            before = await Render(original, 0);
            var fields = await original.GetFormFieldsAsync(0);
            name = fields.Single(f => f.Name == "name"); agree = fields.Single(f => f.Name == "agree");
            province = fields.Single(f => f.Name == "province"); id = fields.Single(f => f.Name == "id");
        }

        var first = Next("form-filled");
        await using (var document = await Open(sample.Path))
        {
            await document.ApplyFormEditsAsync(
            [
                new(0, name.AnnotIndex, Text: "สมชาย ใจดี"),
                new(0, agree.AnnotIndex, IsChecked: true),
                new(0, province.AnnotIndex, SelectedIndex: 2),
                new(0, id.AnnotIndex, Text: "CHANGED"), // Read-only: must be ignored.
            ]);
            await document.SaveAsync(first);
        }

        var second = Next("form-filled-again");
        await using (var reopened = await Open(first))
        {
            var fields = await reopened.GetFormFieldsAsync(0);
            Assert.Equal("สมชาย ใจดี", fields.Single(f => f.Name == "name").Value);
            Assert.True(fields.Single(f => f.Name == "agree").IsChecked);
            Assert.Equal("Phuket", fields.Single(f => f.Name == "province").Value);
            Assert.Equal("A-001", fields.Single(f => f.Name == "id").Value);
            var after = await Render(reopened, 0);
            var (l, t, r, b) = Pixels(name.Bounds, after);
            Assert.True(Diff(before, after).Count > 100);
            Assert.True(Diff(Crop(before, l, t, r, b), Crop(after, l, t, r, b)).Count > 50, "The name field looks unchanged.");
            await reopened.SaveAsync(second);
        }

        await using var final = await Open(second);
        var values = (await final.GetFormFieldsAsync(0)).ToDictionary(f => f.Name, f => (f.Value, f.IsChecked));
        Assert.Equal(("สมชาย ใจดี", false), (values["name"].Value, false));
        Assert.True(values["agree"].IsChecked);
        Assert.Equal("Phuket", values["province"].Value);
    }

    private static PdfBitmap Crop(PdfBitmap source, double l, double t, double r, double b)
    {
        int x0 = (int)l, y0 = (int)t, w = (int)(r - l), h = (int)(b - t);
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++) Buffer.BlockCopy(source.Pixels, ((y0 + y) * source.Stride) + (x0 * 4), pixels, y * w * 4, w * 4);
        return new(w, h, w * 4, pixels);
    }

    // ---------------------------------------------------------------- F-SIGN-013/017/018: digital signatures

    [Theory]
    [InlineData("scan")]
    [InlineData("word-like")]
    [InlineData("mixed-pages")]
    [InlineData("thai")]
    [InlineData("form")]
    [InlineData("password")]
    public async Task A_visible_signature_is_drawn_where_asked_and_a_second_signer_keeps_the_first(string name)
    {
        var sample = await Make(name);
        var bounds = new NormalizedRect(.10, .78, .30, .08);
        PdfPageSize[] sizes; string[] texts; PdfBitmap before;
        await using (var original = await Open(sample.Path, sample.Password))
        {
            sizes = original.PageSizes.ToArray(); texts = await Texts(original); before = await Render(original, 0);
        }

        var input = File.ReadAllBytes(sample.Path);
        var signed = await PdfSigner.SignAsync(input, new PdfSignRequest(Signer.Value, new PdfSignatureAppearance(0, bounds, Solid(60, 20, 255, 0, 0)), Reason: "ทดสอบ", Password: sample.Password));
        Assert.True(signed.AsSpan(0, input.Length).SequenceEqual(input), "Signing must only append.");
        var one = Assert.Single(PdfSignatureVerifier.Verify(signed, Offline));
        Assert.True(one.IsIntact);
        Assert.False(one.ModifiedAfterSigning);

        var path = Next(name + "-signed"); File.WriteAllBytes(path, signed);
        await using (var reopened = await Open(path, sample.Password))
        {
            Assert.Equal(sizes, reopened.PageSizes.ToArray());
            Assert.Equal(texts, await Texts(reopened));
            Assert.Equal(sample.Password is not null, reopened.IsEncrypted);
            var after = await Render(reopened, 0);
            var (l, t, r, b) = Pixels(bounds, after);
            AssertInside(Diff(before, after), l, t, r, b, 3, $"{name} signature appearance");
            Assert.True(Px(after, (int)((l + r) / 2), (int)((t + b) / 2)) is { B: > 200, R: < 60 });
        }

        var cosigned = await PdfSigner.SignAsync(signed, new PdfSignRequest(Signer.Value, Reason: "ลงนามร่วม", Password: sample.Password));
        Assert.True(cosigned.AsSpan(0, signed.Length).SequenceEqual(signed));
        var both = PdfSignatureVerifier.Verify(cosigned, Offline);
        Assert.Equal(2, both.Count);
        Assert.All(both, s => Assert.True(s.IsIntact));
    }

    [Fact]
    public async Task Editing_a_signed_file_never_rewrites_the_signed_bytes_and_the_signature_reports_the_change()
    {
        var sample = await Make("signed");
        var original = File.ReadAllBytes(sample.Path);
        PdfBitmap before;
        await using (var document = await Open(sample.Path)) before = await Render(document, 0);

        // 1. Text through the writer.
        var (blocks, _) = Shape(0, new NormalizedPoint(.15, .60), "ทดสอบหลังเซ็น", new PdfColor(0, 0, 0));
        var withText = PdfTextWriter.AddText(original, blocks);
        AssertSignedPrefix(original, withText);

        // 2. Page rotation, a picture and a comment through the engine's own save.
        var saved = Next("signed-engine");
        await using (var document = await Open(sample.Path))
        {
            await document.AddImageAsync(0, Solid(20, 20, 0, 0, 255), new NormalizedRect(.3, .3, .1, .05), style: new(Mark: new(YrkMarkKind.Stamp, Guid.NewGuid())));
            await document.AddAnnotationAsync(0, new PdfNoteSpec(new NormalizedPoint(.5, .5), new PdfColor(255, 200, 0), "หมายเหตุ", "ทดสอบ"));
            await document.RotatePagesAsync([0], 1);
            await document.SaveAsync(saved);
        }
        var engineSaved = File.ReadAllBytes(saved);
        AssertSignedPrefix(original, engineSaved);

        await using (var reopened = await Open(saved))
        {
            Assert.Equal(sample.Pages, reopened.PageCount);
            Assert.Contains("report", (await Texts(reopened))[0], StringComparison.OrdinalIgnoreCase);
            Assert.Contains(await reopened.GetAnnotationsAsync(0), a => a.Contents == "หมายเหตุ");
        }

        await using var withTextDocument = await Open(RewritePath(withText));
        Assert.True(Diff(before, await Render(withTextDocument, 0)).Count > 20, "The text added after signing is not visible.");
        Assert.Contains("ทดสอบหลังเซ็น", await withTextDocument.GetPageTextAsync(0), StringComparison.Ordinal);
    }

    private string RewritePath(byte[] bytes)
    {
        var path = Next("bytes"); File.WriteAllBytes(path, bytes); return path;
    }

    private static void AssertSignedPrefix(byte[] original, byte[] edited)
    {
        Assert.True(edited.Length > original.Length);
        Assert.True(edited.AsSpan(0, original.Length).SequenceEqual(original), "The signed bytes were rewritten.");
        var signature = Assert.Single(PdfSignatureVerifier.Verify(edited, Offline));
        Assert.True(signature.IsIntact, "The earlier signature was broken silently.");
        Assert.True(signature.ModifiedAfterSigning, "The change after signing is not reported.");
    }

    // ---------------------------------------------------------------- F-SEC-001..005: passwords

    [Theory]
    [InlineData("scan", "open-1", "owner-1")]
    [InlineData("word-like", "open-2", "owner-2")]
    [InlineData("mixed-pages", "open-3", "owner-3")]
    [InlineData("thai", "เปิด123", "เจ้าของ456")]
    [InlineData("form", "open-5", "owner-5")]
    public async Task Protecting_then_opening_and_unprotecting_keeps_pages_words_and_picture(string name, string open, string owner)
    {
        var sample = await Make(name);
        PdfPageSize[] sizes; string[] texts; PdfBitmap first;
        await using (var original = await Open(sample.Path)) { sizes = original.PageSizes.ToArray(); texts = await Texts(original); first = await Render(original, 0); }

        var protectedPath = Next(name + "-protected");
        File.WriteAllBytes(protectedPath, PdfSecurity.Protect(File.ReadAllBytes(sample.Path), new PdfProtection(open, owner, PdfPermissions.All)));
        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(protectedPath));
        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(protectedPath, "wrong"));
        await using (var locked = await Open(protectedPath, open))
        {
            Assert.True(locked.IsEncrypted);
            Assert.Equal(sizes, locked.PageSizes.ToArray());
            Assert.Equal(texts, await Texts(locked));
            Assert.True(Diff(first, await Render(locked, 0)).Count < first.Width * first.Height / 500);
            var saved = Next(name + "-protected-saved");
            await locked.SaveAsync(saved);
            await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(saved));
            await using var again = await Open(saved, open);
            Assert.Equal(texts, await Texts(again));
        }

        var plain = Next(name + "-unprotected");
        File.WriteAllBytes(plain, PdfSecurity.RemoveProtection(File.ReadAllBytes(protectedPath), open));
        await using var unlocked = await Open(plain);
        Assert.False(unlocked.IsEncrypted);
        Assert.Equal(sizes, unlocked.PageSizes.ToArray());
        Assert.Equal(texts, await Texts(unlocked));
        Assert.True(Diff(first, await Render(unlocked, 0)).Count < first.Width * first.Height / 500);
    }

    [Fact]
    public async Task A_restricted_file_opens_for_reading_and_the_owner_password_unlocks_editing()
    {
        var sample = await Make("word-like");
        var restricted = Next("restricted");
        File.WriteAllBytes(restricted, PdfSecurity.Protect(File.ReadAllBytes(sample.Path), new PdfProtection(null, "owner-r", PdfPermissions.Print)));
        await using (var reader = await Open(restricted))
        {
            Assert.True(reader.Permissions.HasFlag(PdfPermissions.Print));
            Assert.False(reader.Permissions.HasFlag(PdfPermissions.Modify));
            Assert.Contains("report", (await reader.GetPageTextAsync(0)), StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(PdfUnlockResult.Restricted, PdfSecurity.CheckPassword(File.ReadAllBytes(restricted), null, PdfPermissions.Modify));
        Assert.Equal(PdfUnlockResult.Unlocked, PdfSecurity.CheckPassword(File.ReadAllBytes(restricted), "owner-r", PdfPermissions.Modify));
        await using var owner = await Open(restricted, "owner-r");
        Assert.Equal(PdfPermissions.All, owner.Permissions);
    }

    // ---------------------------------------------------------------- F-CONV-006: compression

    [Theory]
    [MemberData(nameof(UnprotectedShapes))]
    public async Task Compression_keeps_pages_words_and_the_look_of_every_shape(string name)
    {
        var sample = await Make(name);
        PdfPageSize[] sizes; string[] texts; PdfBitmap first;
        await using (var original = await Open(sample.Path, sample.Password)) { sizes = original.PageSizes.ToArray(); texts = await Texts(original); first = await Render(original, 0); }

        var output = Next(name + "-compressed");
        // Changing a protected file needs its owner password (the corpus open password is the user one).
        var password = sample.Password is null ? null : "corpus-owner";
        var result = await PdfCompressor.CompressAsync(sample.Path, password, output, new PdfCompressionOptions(150, 75, RecompressLosslessImages: true), new WpfImageCodec());

        Assert.Equal(new FileInfo(output).Length, result.CompressedSize);
        await using var compressed = await Open(output, sample.Password);
        Assert.Equal(sizes, compressed.PageSizes.ToArray());
        Assert.Equal(texts, await Texts(compressed));
        Assert.Equal(sample.Password is not null, compressed.IsEncrypted);
        Assert.Equal(Geometry(sample.Path, sample.Password), Geometry(output, sample.Password));
        var after = await Render(compressed, 0);
        Assert.True(Diff(first, after, 150).Count < first.Width * first.Height / 100, $"{name}: the compressed first page looks different.");
    }

    [Fact]
    public async Task Compression_of_a_protected_file_keeps_its_password()
    {
        var sample = await Make("password");
        string[] texts;
        PdfPermissions permissions;
        await using (var original = await Open(sample.Path, sample.Password))
        {
            texts = await Texts(original);
            permissions = original.Permissions;
        }

        var output = Next("password-compressed");
        var result = await PdfCompressor.CompressAsync(sample.Path, "corpus-owner", output, new PdfCompressionOptions(), new WpfImageCodec());

        Assert.Equal(new FileInfo(output).Length, result.CompressedSize);
        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(output));
        await using var compressed = await Open(output, sample.Password);
        Assert.True(compressed.IsEncrypted);
        Assert.Equal(permissions, compressed.Permissions);
        Assert.Equal(texts, await Texts(compressed));
        await using var owner = await Open(output, "corpus-owner");
        Assert.Equal(PdfPermissions.All, owner.Permissions);
        Assert.Equal(texts, await Texts(owner));
    }

    [Theory]
    [InlineData(PdfPermissions.All)]
    [InlineData(PdfPermissions.Print)]
    public async Task Compression_rejects_a_user_password_without_writing_files(PdfPermissions permissions)
    {
        var sample = await Make("mixed-pages");
        var source = Next("protected");
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(sample.Path), new PdfProtection("reader", "owner", permissions)));
        var outputFolder = _folder.CreateSubdirectory("compression-output");
        var output = Path.Combine(outputFolder.FullName, "compressed.pdf");

        await Assert.ThrowsAsync<PdfRestrictedException>(() =>
            PdfCompressor.CompressAsync(source, "reader", output, new PdfCompressionOptions(), new WpfImageCodec()));

        Assert.Empty(outputFolder.EnumerateFileSystemInfos());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("wrong", true)]
    public async Task Compression_rejects_a_missing_or_wrong_password_without_writing_files(string? password, bool wasWrong)
    {
        var sample = await Make("password");
        var outputFolder = _folder.CreateSubdirectory("compression-output");
        var output = Path.Combine(outputFolder.FullName, "compressed.pdf");

        var error = await Assert.ThrowsAsync<PdfPasswordRequiredException>(() =>
            PdfCompressor.CompressAsync(sample.Path, password, output, new PdfCompressionOptions(), new WpfImageCodec()));

        Assert.Equal(wasWrong, error.PasswordWasWrong);
        Assert.Empty(outputFolder.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task Compression_preserves_Thai_user_and_owner_passwords()
    {
        var sample = await Make("mixed-pages");
        var source = Next("thai-passwords");
        const string userPassword = "รหัสเปิดเอกสาร";
        const string ownerPassword = "รหัสเจ้าของ";
        var permissions = PdfPermissions.Print | PdfPermissions.Copy;
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(sample.Path), new PdfProtection(userPassword, ownerPassword, permissions)));
        var output = Next("thai-compressed");

        await PdfCompressor.CompressAsync(source, ownerPassword, output, new PdfCompressionOptions(), new WpfImageCodec());

        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => _engine.OpenAsync(output));
        await using var user = await Open(output, userPassword);
        Assert.True(user.IsEncrypted);
        Assert.Equal(permissions, user.Permissions);
        await using var owner = await Open(output, ownerPassword);
        Assert.Equal(PdfPermissions.All, owner.Permissions);
    }

    [Fact]
    public async Task Compression_removes_the_staged_file_when_the_final_move_fails()
    {
        var sample = await Make("password");
        var outputFolder = _folder.CreateSubdirectory("compression-output");
        var blockingDirectory = outputFolder.CreateSubdirectory("compressed.pdf");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            PdfCompressor.CompressAsync(sample.Path, "corpus-owner", blockingDirectory.FullName, new PdfCompressionOptions(), new WpfImageCodec()));

        Assert.Equal(blockingDirectory.FullName, Assert.Single(outputFolder.EnumerateFileSystemInfos()).FullName);
    }

    [Fact]
    public async Task Compression_cancelled_while_recompressing_a_protected_image_leaves_no_files()
    {
        const int side = 512;
        var source = Next("protected-image");
        var bitmap = new PdfBitmapInput(new PdfImage(side, side, new byte[side * side * 4]));
        await _engine.CreateFromImagesAsync([bitmap], new ImagesToPdfOptions(PdfPageSizeMode.A4), source);
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", PdfPermissions.Print)));
        var outputFolder = _folder.CreateSubdirectory("compression-output");
        var output = Path.Combine(outputFolder.FullName, "compressed.pdf");
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfCompressor.CompressAsync(source, "owner", output,
            new PdfCompressionOptions(10, 75, RecompressLosslessImages: true), new CancelOnEncodeCodec(cancellation), cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Empty(outputFolder.EnumerateFileSystemInfos());
    }

    private sealed class CancelOnEncodeCodec(CancellationTokenSource cancellation) : IPdfImageCodec
    {
        public PdfRawPixels? DecodeJpeg(byte[] data) => null;

        public byte[] EncodeJpeg(PdfRawPixels pixels, int targetWidth, int targetHeight, int quality)
        {
            cancellation.Cancel();
            return [];
        }
    }

    [Fact]
    public async Task Compression_shrinks_a_real_scan_and_keeps_its_picture()
    {
        // The corpus scan is stored raw; a scanner's file is a lossless (Flate) image at a higher resolution, so build one the app's way.
        var pixels = new byte[3000 * 4000 * 4];
        for (var y = 0; y < 4000; y++)
        for (var x = 0; x < 3000; x++)
        {
            var i = ((y * 3000) + x) * 4;
            var dark = y > 400 && y < 3800 && y % 200 < 25 && x > 225 && x < 2775;
            pixels[i] = (byte)(dark ? 45 : 255 * x / 3000);
            pixels[i + 1] = (byte)(dark ? 45 : 255 * y / 4000);
            pixels[i + 2] = (byte)(dark ? 45 : 128);
            pixels[i + 3] = 255;
        }
        var source = Next("scan-real");
        await _engine.CreateFromImagesAsync([new PdfBitmapInput(new PdfImage(3000, 4000, pixels))], new ImagesToPdfOptions(PdfPageSizeMode.A4), source);
        PdfBitmap first;
        await using (var original = await Open(source)) first = await Render(original, 0);

        var output = Next("scan-real-compressed");
        var result = await PdfCompressor.CompressAsync(source, null, output, new PdfCompressionOptions(150, 75), new WpfImageCodec());

        Assert.Equal(1, result.ImagesRecompressed);
        Assert.True(result.CompressedSize < result.OriginalSize / 2, $"{result.OriginalSize} -> {result.CompressedSize}");
        await using var compressed = await Open(output);
        Assert.Equal(1, compressed.PageCount);
        var after = await Render(compressed, 0);
        Assert.True(Diff(first, after, 150).Count < first.Width * first.Height / 100, "The compressed scan looks different.");
    }

    // ---------------------------------------------------------------- F-EDIT-001: comments

    [Theory]
    [MemberData(nameof(PlainShapes))]
    public async Task Comments_survive_a_save_show_in_the_picture_and_can_be_removed(string name)
    {
        var sample = await Make(name);
        var box = new NormalizedRect(.20, .20, .30, .10);
        PdfBitmap before;
        await using (var original = await Open(sample.Path, sample.Password)) before = await Render(original, 0);

        var first = Next(name + "-comments");
        await using (var document = await Open(sample.Path, sample.Password))
        {
            await document.AddAnnotationAsync(0, new PdfShapeSpec(PdfAnnotationKind.Square, box, 3, new PdfColor(255, 0, 0), "กรอบ"));
            await document.AddAnnotationAsync(0, new PdfNoteSpec(new NormalizedPoint(.7, .7), new PdfColor(255, 200, 0), "บันทึกภาษาไทย", "ผู้ทดสอบ"));
            await document.SaveAsync(first);
        }

        var second = Next(name + "-comments-removed");
        await using (var reopened = await Open(first, sample.Password))
        {
            var comments = await reopened.GetAnnotationsAsync(0);
            Assert.Contains(comments, a => a.Kind == PdfAnnotationKind.Square && a.Contents == "กรอบ");
            var note = Assert.Single(comments, a => a.Kind == PdfAnnotationKind.Note);
            Assert.Equal("บันทึกภาษาไทย", note.Contents);
            var after = await Render(reopened, 0);
            var (l, t, r, b) = Pixels(box, after);
            Assert.True(Diff(before, after).Count > 100);
            var onEdge = Enumerable.Range((int)l, (int)(r - l)).Any(x => Enumerable.Range((int)t - 3, 7).Any(y => IsRed(Px(after, x, y))));
            Assert.True(onEdge, $"{name}: the red frame is not drawn on the page.");
            await reopened.RemoveAnnotationAsync(new PdfAnnotationRef(0, comments.First(a => a.Kind == PdfAnnotationKind.Square).Index, comments.First(a => a.Kind == PdfAnnotationKind.Square).Id));
            await reopened.SaveAsync(second);
        }

        await using var final = await Open(second, sample.Password);
        var left = await final.GetAnnotationsAsync(0);
        Assert.DoesNotContain(left, a => a.Kind == PdfAnnotationKind.Square);
        Assert.Contains(left, a => a.Kind == PdfAnnotationKind.Note);
    }

    // ---------------------------------------------------------------- F-EDIT-007: change existing words

    [Fact]
    public async Task Words_in_a_font_without_exact_measurements_are_refused_not_damaged()
    {
        // The office-like corpus page uses standard fonts the editor cannot measure; it must say so and write nothing.
        var sample = await Make("word-like");
        NormalizedRect area;
        await using (var original = await Open(sample.Path))
            area = Union((await original.FindTextAsync(0, "Monthly report", PdfSearchOptions.None))[0].Rects);
        var (blocks, _) = Shape(0, new NormalizedPoint(area.X, area.Y), "แก้ไข", new PdfColor(0, 0, 0), 14);

        Assert.Throws<PdfException>(() => PdfTextEditor.Apply(File.ReadAllBytes(sample.Path), [new PdfTextEdit(0, area, blocks[0])]));
    }

    [Theory]
    [InlineData("thai", "ภาษาไทย")]
    public async Task Changed_existing_words_replace_the_old_ones_in_text_and_picture(string name, string existing)
    {
        var sample = await Make(name);
        NormalizedRect area; PdfBitmap before;
        await using (var original = await Open(sample.Path))
        {
            var match = (await original.FindTextAsync(0, existing, PdfSearchOptions.None))[0];
            area = Union(match.Rects); before = await Render(original, 0);
        }

        var topLeft = new NormalizedPoint(area.X, area.Y);
        var (blocks, _) = Shape(0, topLeft, "แก้ไขแล้ว Edited", new PdfColor(0, 0, 0), 14);
        var edited = Next(name + "-edited");
        File.WriteAllBytes(edited, PdfTextEditor.Apply(File.ReadAllBytes(sample.Path), [new PdfTextEdit(0, area, blocks[0])]));

        await using var reopened = await Open(edited);
        var text = await reopened.GetPageTextAsync(0);
        Assert.Contains("แก้ไขแล้ว", text, StringComparison.Ordinal);
        Assert.Contains("Edited", text, StringComparison.Ordinal);
        Assert.Empty(await reopened.FindTextAsync(0, existing, PdfSearchOptions.None));
        var after = await Render(reopened, 0);
        var (l, t, r, b) = Pixels(area, after);
        Assert.True(Diff(Crop(before, l, t, r, b), Crop(after, l, t, r, b)).Count > 30, "The changed words did not change in the picture.");

        var removed = Next(name + "-deleted");
        File.WriteAllBytes(removed, PdfTextEditor.Apply(File.ReadAllBytes(sample.Path), [new PdfTextEdit(0, area, null)]));
        await using var gone = await Open(removed);
        Assert.Empty(await gone.FindTextAsync(0, existing, PdfSearchOptions.None));
        Assert.Equal(sample.Pages, gone.PageCount);
    }
}
