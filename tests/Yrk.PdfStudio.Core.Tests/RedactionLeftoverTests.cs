using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("Corpus")]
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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Word_graphics_state_allows_text_redaction_and_preserves_painted_images(int pageCount)
    {
        const string image = "q /GS7 gs 20 0 0 20 5 5 cm /Im Do Q";
        var fixture = new Fixture(Enumerable.Range(0, pageCount).Select(i => i == 0
            ? $"BT /F1 4 Tf 42 50 Td ({Secret}) Tj ET {image}" : image).ToArray());
        AddImage(fixture, secret: false);
        fixture.Resources["ExtGState"] = new CosDictionary().Set("GS7", new CosDictionary()
            .Set("CA", new CosInteger(1)).Set("ca", new CosInteger(1)));
        var input = fixture.Build();
        var result = await Redact(input);
        AssertAbsent(result.Output, Secret);
        Assert.Empty(result.ImagePages);
        await using var before = await Open(input);
        await using var after = await Open(result.Output);
        for (var page = 0; page < pageCount; page++)
        {
            var a = await before.RenderPageAsync(page, 100, 100);
            var b = await after.RenderPageAsync(page, 100, 100);
            for (var y = 75; y < 95; y++)
                Assert.Equal(a.Pixels.AsSpan(y * a.Stride + 5 * 4, 20 * 4).ToArray(),
                    b.Pixels.AsSpan(y * b.Stride + 5 * 4, 20 * 4).ToArray());
        }
        if (pageCount == 2) await AssertPageTwoUnchanged(input, result.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unused_shared_soft_mask_cannot_keep_secret_form_text(bool ownResources)
    {
        var fixture = new Fixture("/GS gs 0 0 100 100 re f", "BT /F1 10 Tf 5 10 Td (KEEP-PAGE-TWO) Tj ET");
        var group = SoftMaskGroup(fixture, $"BT /F1 4 Tf 42 50 Td ({Secret}) Tj ET", ownResources);
        fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", new CosDictionary().Set("SMask",
            new CosDictionary().Set("S", new CosName("Alpha")).Set("G", group)));
        var input = fixture.Build();
        var result = await Redact(input);
        Assert.Equal([0], result.ImagePages);
        AssertAbsent(result.Output, Secret);
        await AssertPageTwoUnchanged(input, result.Output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shared_tiling_pattern_redacts_without_retaining_unused_content(bool usedOnPageTwo)
    {
        const string paint = "/Pattern cs /P scn 0 0 100 100 re f";
        var fixture = ImageFixture(usedOnPageTwo ? paint : "q Q");
        fixture.Resources["Pattern"] = new CosDictionary().Set("P", TilingPattern(fixture, "/Im Do"));
        var input = fixture.Build();
        var result = await Redact(input);
        Assert.Equal([0], result.ImagePages);
        if (usedOnPageTwo) Assert.Contains(Secret, DecodedObjects(result.Output), StringComparison.Ordinal);
        else AssertAbsent(result.Output, Secret);
        await AssertPageTwoUnchanged(input, result.Output);
    }

    [Theory]
    [InlineData("mask-own")]
    [InlineData("mask-inherited")]
    [InlineData("state-font-own")]
    [InlineData("state-font-inherited")]
    [InlineData("pattern")]
    [InlineData("pattern-ambiguous")]
    public void Indirect_painted_images_use_the_same_proof_in_pruning_and_verification(string consumer)
    {
        var fixture = ImageFixture(consumer.StartsWith("mask", StringComparison.Ordinal) ? "/GS gs"
            : consumer.StartsWith("state-font", StringComparison.Ordinal) ? "BT /GS gs (A) Tj ET"
            : consumer == "pattern" ? "/P scn" : "0 scn");
        if (consumer.StartsWith("mask", StringComparison.Ordinal))
            fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", new CosDictionary().Set("SMask",
                new CosDictionary().Set("S", new CosName("Alpha"))
                    .Set("G", SoftMaskGroup(fixture, "/Im Do", consumer == "mask-own"))));
        else if (consumer.StartsWith("state-font", StringComparison.Ordinal))
        {
            var font = new CosDictionary().Set("Subtype", new CosName("Type3"))
                .Set("Encoding", new CosDictionary().Set("Differences", new CosArray([new CosInteger(65), new CosName("A")])))
                .Set("CharProcs", new CosDictionary().Set("A", fixture.Document.Add(CosPageEdit.Stream("/Im Do"u8.ToArray()))));
            if (consumer == "state-font-own") font["Resources"] = fixture.Resources.Clone();
            fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", new CosDictionary()
                .Set("Font", new CosArray([font, new CosInteger(10)])));
        }
        else fixture.Resources["Pattern"] = new CosDictionary().Set("P", TilingPattern(fixture, "/Im Do"));
        var bytes = fixture.Build();
        var document = CosDocument.Load(bytes);
        var page = document.GetPages()[1];
        var edit = new CosPageEdit(document, page);
        var resources = PdfRedactor.PruneResources(document, edit.ReadContent(), edit.Resources, requireProof: true);
        Assert.NotNull(Assert.IsType<CosDictionary>(document.Resolve(resources["XObject"]))["Im"]);
        PdfRedactor.VerifyImages(CosDocument.Load(bytes), document, [0], [0]);
    }

    [Fact]
    public void Shadings_and_shading_patterns_do_not_execute_function_streams_as_xobjects()
    {
        var fixture = ImageFixture("/GS gs /P scn /Sh sh /Im Do");
        var function = fixture.Document.Add(CosPageEdit.Stream("not PDF content"u8.ToArray(),
            new CosDictionary().Set("FunctionType", new CosInteger(4))));
        var shading = new CosDictionary().Set("ShadingType", new CosInteger(2)).Set("Function", function);
        fixture.Resources["Shading"] = new CosDictionary().Set("Sh", shading);
        fixture.Resources["Pattern"] = new CosDictionary().Set("P", new CosDictionary()
            .Set("PatternType", new CosInteger(2)).Set("Shading", shading));
        fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", new CosDictionary().Set("SMask", new CosName("None")));
        var bytes = fixture.Build();
        var document = CosDocument.Load(bytes);
        var edit = new CosPageEdit(document, document.GetPages()[1]);
        PdfRedactor.PruneResources(document, edit.ReadContent(), edit.Resources, requireProof: true);
        PdfRedactor.VerifyImages(CosDocument.Load(bytes), document, [0], [0]);
    }

    [Theory]
    [InlineData("missing-group")]
    [InlineData("invalid-mask")]
    [InlineData("invalid-font")]
    public void Malformed_graphics_states_still_fail_closed(string malformed)
    {
        var fixture = ImageFixture("/GS gs /Im Do");
        var state = new CosDictionary();
        if (malformed == "missing-group") state["SMask"] = new CosDictionary().Set("S", new CosName("Alpha"));
        if (malformed == "invalid-mask") state["SMask"] = new CosName("Invalid");
        if (malformed == "invalid-font") state["Font"] = new CosArray([new CosInteger(42)]);
        fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", state);
        var bytes = fixture.Build();
        var document = CosDocument.Load(bytes);
        var edit = new CosPageEdit(document, document.GetPages()[1]);
        Assert.Throws<PdfException>(() => PdfRedactor.PruneResources(document, edit.ReadContent(), edit.Resources, requireProof: true));
        Assert.Throws<PdfException>(() => PdfRedactor.VerifyImages(CosDocument.Load(bytes), document, [0], [0]));
    }

    public static IEnumerable<object[]> CorpusNames => CorpusPdfFactory.Names.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(CorpusNames))]
    public async Task Every_corpus_document_can_redact_a_small_area(string name)
    {
        var sample = await CorpusPdfFactory.CreateAsync(name, _folder.FullName, _engine);
        var bytes = await File.ReadAllBytesAsync(sample.Path);
        Task<PdfRedactionResult> Run() => PdfRedactor.RedactAsync(bytes,
            [new PdfRedactionArea(0, new NormalizedRect(.01, .01, .02, .02))], _engine);
        if (sample.Password is not null)
        {
            await Assert.ThrowsAsync<PdfPasswordRequiredException>(Run);
            return;
        }
        var error = await Record.ExceptionAsync(async () =>
        {
            var result = await Run();
            Assert.NotEmpty(result.Output);
            await using var output = await Open(result.Output);
            Assert.Equal(sample.Pages, output.PageSizes.Count);
        });
        Assert.DoesNotContain("could not be verified", error?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("unused-font")]
    [InlineData("used-font")]
    [InlineData("unused-glyph")]
    [InlineData("state-font")]
    [InlineData("cyclic-font")]
    public async Task Type3_font_resources_cannot_retain_a_redacted_secret_form(string route)
    {
        var fixture = new Fixture("/Secret Do", route == "unused-font" ? "q Q" : "BT /F3 10 Tf 5 10 Td (A) Tj ET");
        var secret = fixture.Form($"BT /F1 4 Tf 42 50 Td ({Secret}) Tj ET", fixture.Resources.Clone());
        fixture.XObjects["Secret"] = secret;
        var glyphs = new CosDictionary().Set("A", fixture.Document.Add(CosPageEdit.Stream("600 0 d0 0 0 600 600 re f"u8.ToArray())));
        if (route == "unused-glyph") glyphs["B"] = fixture.Document.Add(CosPageEdit.Stream("600 0 d0 /Secret Do"u8.ToArray()));
        var font = new CosDictionary().Set("Type", new CosName("Font")).Set("Subtype", new CosName("Type3"))
            .Set("FontBBox", CosArray.FromNumbers(0, 0, 600, 600)).Set("FontMatrix", CosArray.FromNumbers(.001, 0, 0, .001, 0, 0))
            .Set("FirstChar", new CosInteger(65)).Set("LastChar", new CosInteger(66)).Set("Widths", CosArray.FromNumbers(600, 600))
            .Set("Encoding", new CosDictionary().Set("Differences", new CosArray([new CosInteger(65), new CosName("A"), new CosName("B")])))
            .Set("CharProcs", glyphs).Set("Resources", new CosDictionary().Set("XObject", new CosDictionary().Set("Secret", secret)));
        var fontReference = fixture.Document.Add(font);
        Assert.IsType<CosDictionary>(fixture.Resources["Font"])["F3"] = fontReference;
        if (route == "cyclic-font")
            Assert.IsType<CosDictionary>(font["Resources"])["Font"] = new CosDictionary().Set("F3", fontReference);
        if (route == "state-font")
        {
            fixture.Resources["ExtGState"] = new CosDictionary().Set("GS", new CosDictionary().Set("Type", new CosName("ExtGState"))
                .Set("Font", new CosArray([fontReference, new CosInteger(10)])));
            fixture.Pages[1]["Contents"] = fixture.Document.Add(CosPageEdit.Stream("BT /F1 10 Tf /GS gs 5 10 Td (A) Tj ET"u8.ToArray()));
        }
        var input = fixture.Build();
        Assert.Contains(Secret, DecodedObjects(input), StringComparison.Ordinal);
        await using var before = await Open(input);
        Assert.Contains(Secret, await before.GetTextInAreaAsync(0, new NormalizedRect(.35, .3, .6, .4)), StringComparison.Ordinal);
        if (route is "used-font" or "unused-glyph" or "cyclic-font")
        {
            var painted = await before.RenderPageAsync(1, 200, 200);
            Assert.Contains(Enumerable.Range(168, 12), y => painted.Pixels.AsSpan(y * painted.Stride + 10 * 4, 12 * 4).Contains((byte)0));
        }
        if (route == "cyclic-font")
        {
            var error = await Assert.ThrowsAsync<PdfException>(() => Redact(input));
            Assert.Contains("could not be verified", error.Message, StringComparison.Ordinal);
            Assert.Same(Yrk.PdfStudio.App.Services.ErrorCatalog.EditTransform,
                Yrk.PdfStudio.App.ViewModels.MainViewModel.TransformError(error));
            return;
        }
        var result = await Redact(input);
        AssertAbsent(result.Output, Secret);
        Assert.Empty(result.ImagePages);
        if (route == "state-font")
        {
            var output = CosDocument.Load(result.Output);
            var pageResources = Assert.IsType<CosDictionary>(output.Resolve(output.GetPages()[1].Resources));
            var states = Assert.IsType<CosDictionary>(output.Resolve(pageResources["ExtGState"]));
            var state = Assert.IsType<CosDictionary>(output.Resolve(states["GS"]));
            var pair = Assert.IsType<CosArray>(output.Resolve(state["Font"]));
            var keptFont = Assert.IsType<CosDictionary>(output.Resolve(pair[0]));
            var procs = Assert.IsType<CosDictionary>(output.Resolve(keptFont["CharProcs"]));
            Assert.IsType<CosStream>(output.Resolve(procs["A"]));
            var resources = Assert.IsType<CosDictionary>(output.Resolve(keptFont["Resources"]));
            Assert.Null(Assert.IsType<CosDictionary>(output.Resolve(resources["XObject"]))["Secret"]);
        }
        await AssertPageTwoUnchanged(input, result.Output);
    }

    private static CosReference SoftMaskGroup(Fixture fixture, string content, bool ownResources)
    {
        var dictionary = new CosDictionary().Set("Type", new CosName("XObject")).Set("Subtype", new CosName("Form"))
            .Set("BBox", CosArray.FromNumbers(0, 0, 100, 100))
            .Set("Group", new CosDictionary().Set("S", new CosName("Transparency")));
        if (ownResources) dictionary["Resources"] = fixture.Resources.Clone();
        return fixture.Document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content), dictionary));
    }

    private static CosReference TilingPattern(Fixture fixture, string content) => fixture.Document.Add(CosPageEdit.Stream(
        Encoding.ASCII.GetBytes(content), new CosDictionary().Set("Type", new CosName("Pattern"))
            .Set("PatternType", new CosInteger(1)).Set("PaintType", new CosInteger(1)).Set("TilingType", new CosInteger(1))
            .Set("BBox", CosArray.FromNumbers(0, 0, 1, 1)).Set("XStep", new CosInteger(1)).Set("YStep", new CosInteger(1))
            .Set("Resources", new CosDictionary().Set("XObject", fixture.XObjects.Clone()))));

    private static Fixture ImageFixture(string pageTwo)
    {
        var fixture = new Fixture("q 100 0 0 100 0 0 cm /Im Do Q", pageTwo);
        AddImage(fixture);
        return fixture;
    }

    private static void AddImage(Fixture fixture, bool secret = true)
    {
        fixture.XObjects["Im"] = fixture.Document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes((secret ? Secret : "image").PadRight(18, 'x')),
            new CosDictionary().Set("Subtype", new CosName("Image")).Set("Width", new CosInteger(3))
                .Set("Height", new CosInteger(2)).Set("ColorSpace", new CosName("DeviceRGB"))
                .Set("BitsPerComponent", new CosInteger(8))));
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
