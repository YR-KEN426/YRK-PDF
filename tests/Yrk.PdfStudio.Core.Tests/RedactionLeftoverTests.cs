using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class RedactionLeftoverTests : IDisposable
{
    private const string Secret = "PRIVATE-10B-73921";
    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-redaction-leftovers-");

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rich_text_is_cleared_from_shared_parent_chains(bool inFieldTree)
    {
        var fixture = new Fixture("q Q", "q Q");
        var parent = fixture.Document.Reserve();
        var root = fixture.Document.Reserve();
        var removed = fixture.Document.Add(new CosDictionary().Set("Subtype", new CosName("Widget"))
            .Set("Parent", parent).Set("Rect", CosArray.FromNumbers(40, 40, 70, 60))
            .Set("V", CosString.FromText(Secret)).Set("RV", CosString.FromText(Secret)));
        var kept = fixture.Document.Add(new CosDictionary().Set("Subtype", new CosName("Widget"))
            .Set("Parent", parent).Set("Rect", CosArray.FromNumbers(5, 5, 15, 15)));
        CosDictionary Values() => new CosDictionary().Set("V", CosString.FromText(Secret))
            .Set("DV", CosString.FromText(Secret)).Set("RV", CosString.FromText($"<p>{Secret}</p>"));
        fixture.Document.Set(parent, Values().Set("Parent", root).Set("FT", new CosName("Tx"))
            .Set("T", CosString.FromText("shared")).Set("Kids", new CosArray([removed, kept])));
        fixture.Document.Set(root, Values().Set("Kids", new CosArray([parent])));
        fixture.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([inFieldTree ? root : kept]));
        fixture.Pages[0]["Annots"] = new CosArray([removed]);
        fixture.Pages[1]["Annots"] = new CosArray([kept]);
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        Assert.Single(Assert.IsType<CosArray>(output.Resolve(output.GetPages()[1].Dictionary["Annots"])).Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unpainted_shared_original_form_is_absent_from_every_output_object(bool nested)
    {
        var fixture = new Fixture("/Secret Do", "BT /F1 10 Tf 5 10 Td (KEEP-PAGE-TWO) Tj ET");
        var form = fixture.Form($"BT /F1 4 Tf 42 50 Td ({Secret}) Tj ET", fixture.Resources.Clone());
        fixture.XObjects["Secret"] = nested ? fixture.Form("/Inner Do", new CosDictionary()
            .Set("Font", fixture.Resources["Font"]!).Set("XObject", new CosDictionary().Set("Inner", form))) : form;
        var input = fixture.Build();
        var result = await Redact(input);
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        var resources = Assert.IsType<CosDictionary>(output.Resolve(output.GetPages()[1].Resources));
        Assert.Null(Assert.IsType<CosDictionary>(output.Resolve(resources["XObject"]))["Secret"]);
        await AssertPageTwoUnchanged(input, result.Output);
    }

    [Fact]
    public async Task Unpainted_shared_image_is_removed_after_raster_redaction()
    {
        var fixture = ImageFixture("BT /F1 10 Tf 5 10 Td (KEEP-PAGE-TWO) Tj ET");
        var input = fixture.Build();
        var result = await Redact(input);
        Assert.Equal([0], result.ImagePages);
        AssertAbsent(result.Output, Secret);
        await AssertPageTwoUnchanged(input, result.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Verification_rejects_a_listed_but_unpainted_image(bool nested)
    {
        var fixture = ImageFixture("q Q");
        if (nested)
            fixture.XObjects["Unused"] = fixture.Form("/Im Do", fixture.Resources.Clone());
        var bytes = fixture.Build();
        Assert.Throws<PdfException>(() => PdfRedactor.VerifyImages(CosDocument.Load(bytes), CosDocument.Load(bytes), [0], [0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Genuinely_painted_shared_image_is_allowed_and_keeps_its_render(bool nested)
    {
        var fixture = ImageFixture(nested ? "/Outer Do" : "q 100 0 0 100 0 0 cm /Im Do Q");
        if (nested)
        {
            var inner = fixture.Form("q 100 0 0 100 0 0 cm /Im Do Q", new CosDictionary()
                .Set("XObject", new CosDictionary().Set("Im", fixture.XObjects["Im"]!)));
            fixture.XObjects["Outer"] = fixture.Form("/Inner Do", new CosDictionary()
                .Set("XObject", new CosDictionary().Set("Inner", inner)));
        }
        var input = fixture.Build();
        PdfRedactor.VerifyImages(CosDocument.Load(input), CosDocument.Load(input), [0], [0]);
        var result = await Redact(input);
        Assert.Contains(Secret, DecodedObjects(result.Output), StringComparison.Ordinal);
        await AssertPageTwoUnchanged(input, result.Output);
    }

    [Theory]
    [InlineData("decode")]
    [InlineData("operand")]
    [InlineData("pattern")]
    [InlineData("type3")]
    public async Task Shared_original_form_with_unprovable_use_fails_closed(string uncertainty)
    {
        var fixture = new Fixture("/Secret Do", uncertainty == "operand" ? "42 Do" : "q Q");
        fixture.XObjects["Secret"] = fixture.Form($"BT /F1 4 Tf 42 50 Td ({Secret}) Tj ET", fixture.Resources.Clone());
        var resources = fixture.Resources.Clone();
        if (uncertainty == "decode")
            fixture.Pages[1]["Contents"] = fixture.Document.Add(new CosStream(new CosDictionary()
                .Set("Filter", new CosName("UnknownDecode")), "q Q"u8.ToArray()));
        if (uncertainty == "pattern") resources["Pattern"] = new CosDictionary().Set("P", new CosDictionary());
        if (uncertainty == "type3") resources["Font"] = new CosDictionary().Set("F3", new CosDictionary()
            .Set("Subtype", new CosName("Type3"))); // No decodable CharProcs.
        fixture.Pages[1]["Resources"] = fixture.Document.Add(resources);
        await Assert.ThrowsAsync<PdfException>(() => Redact(fixture.Build()));
    }

    [Theory]
    [InlineData("42 Do")]
    [InlineData("/Missing Do")]
    public void Image_verification_fails_closed_when_paint_cannot_be_proven(string content)
    {
        var fixture = ImageFixture(content);
        var bytes = fixture.Build();
        Assert.Throws<PdfException>(() => PdfRedactor.VerifyImages(CosDocument.Load(bytes), CosDocument.Load(bytes), [0], [0]));
    }

    private static Fixture ImageFixture(string pageTwo)
    {
        var fixture = new Fixture("q 100 0 0 100 0 0 cm /Im Do Q", pageTwo);
        fixture.XObjects["Im"] = fixture.Document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(Secret.PadRight(18, 'x')),
            new CosDictionary().Set("Subtype", new CosName("Image")).Set("Width", new CosInteger(3))
                .Set("Height", new CosInteger(2)).Set("ColorSpace", new CosName("DeviceRGB"))
                .Set("BitsPerComponent", new CosInteger(8))));
        return fixture;
    }

    private Task<PdfRedactionResult> Redact(byte[] bytes) => PdfRedactor.RedactAsync(bytes,
        [new PdfRedactionArea(0, new NormalizedRect(.35, .3, .6, .4))], _engine);

    private async Task<IPdfDocument> Open(byte[] bytes)
    {
        var path = Path.Combine(_folder.FullName, Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, bytes);
        return await _engine.OpenAsync(path);
    }

    private async Task AssertPageTwoUnchanged(byte[] input, byte[] output)
    {
        await using var before = await Open(input);
        await using var after = await Open(output);
        Assert.Equal(2, after.PageSizes.Count);
        Assert.Equal((await before.RenderPageAsync(1, 200, 200)).Pixels, (await after.RenderPageAsync(1, 200, 200)).Pixels);
        Assert.Equal(await before.GetTextInAreaAsync(1, new NormalizedRect(0, 0, 1, 1)),
            await after.GetTextInAreaAsync(1, new NormalizedRect(0, 0, 1, 1)));
    }

    private static void AssertAbsent(byte[] output, string secret)
    {
        Assert.DoesNotContain(secret, Encoding.Latin1.GetString(output), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, DecodedObjects(output), StringComparison.Ordinal);
        // A compact output must not retain the earlier revisions, even as compressed objects.
        Assert.Equal(1, Encoding.Latin1.GetString(output).Split("startxref", StringSplitOptions.None).Length - 1);
        Assert.Null(CosDocument.Load(output).Trailer["Prev"]);
    }

    private static string DecodedObjects(byte[] bytes)
    {
        var doc = CosDocument.Load(bytes);
        var text = new StringBuilder();
        var seen = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
        void Read(CosObject? value)
        {
            value = doc.Resolve(value);
            if (value is null || !seen.Add(value)) return;
            switch (value)
            {
                case CosString s: text.AppendLine(s.ToText()); break;
                case CosArray a: foreach (var child in a.Items) Read(child); break;
                case CosStream s:
                    text.AppendLine(Encoding.Latin1.GetString(CosFilters.Decode(s, doc.Resolve)));
                    Read(s.Dictionary);
                    break;
                case CosDictionary d: foreach (var child in d.Entries.Values) Read(child); break;
            }
        }
        foreach (var id in doc.ObjectIds) Read(doc.GetObject(id));
        return text.ToString();
    }

    private sealed class Fixture
    {
        public CosNewDocument Document { get; } = new();
        public CosDictionary Catalog { get; } = new CosDictionary().Set("Type", new CosName("Catalog"));
        public CosDictionary Resources { get; } = new();
        public CosDictionary XObjects { get; } = new();
        public List<CosDictionary> Pages { get; } = [];
        private readonly CosReference _root;

        public Fixture(params string[] contents)
        {
            _root = Document.Add(Catalog);
            var pages = new CosDictionary().Set("Type", new CosName("Pages"))
                .Set("Count", new CosInteger(contents.Length)).Set("MediaBox", CosArray.FromNumbers(0, 0, 100, 100));
            var parent = Document.Add(pages);
            Catalog["Pages"] = parent;
            Resources["Font"] = new CosDictionary().Set("F1", new CosDictionary().Set("Type", new CosName("Font"))
                .Set("Subtype", new CosName("Type1")).Set("BaseFont", new CosName("Helvetica"))
                .Set("FirstChar", new CosInteger(32)).Set("LastChar", new CosInteger(126))
                .Set("Widths", new CosArray(Enumerable.Range(32, 95).Select(_ => new CosInteger(600)))));
            Resources["XObject"] = XObjects;
            var shared = Document.Add(Resources);
            var kids = new CosArray();
            foreach (var content in contents)
            {
                var page = new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", parent)
                    .Set("Resources", shared).Set("Contents", Document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content))));
                Pages.Add(page);
                kids.Items.Add(Document.Add(page));
            }
            pages["Kids"] = kids;
        }

        public CosReference Form(string content, CosDictionary resources) => Document.Add(CosPageEdit.Stream(
            Encoding.ASCII.GetBytes(content), new CosDictionary().Set("Type", new CosName("XObject"))
                .Set("Subtype", new CosName("Form")).Set("BBox", CosArray.FromNumbers(0, 0, 100, 100))
                .Set("Resources", resources)));

        public byte[] Build() => Document.Build(_root);
    }
}
