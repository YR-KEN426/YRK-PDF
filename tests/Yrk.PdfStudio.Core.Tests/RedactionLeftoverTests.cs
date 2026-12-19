using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Security;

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

    [Fact]
    public async Task Marked_points_lose_alternate_text_and_keep_their_operator()
    {
        var fixture = new Fixture("BT /F1 8 Tf 40 50 Td (X) Tj ET",
            $"/Point << /Alt ({Secret}) /ActualText ({Secret}) /MCID 3 >> DP\n/Point /Named DP\n0 0 10 10 re f");
        fixture.Resources["Properties"] = new CosDictionary().Set("Named", new CosDictionary()
            .Set("E", CosString.FromText(Secret)).Set("ActualText", CosString.FromText(Secret)));
        var input = fixture.Build();
        var result = await Redact(input);
        AssertAbsent(result.Output, Secret);
        await AssertPageTwoUnchanged(input, result.Output);
        var points = ContentTokenizer.Parse(PageContent(CosDocument.Load(result.Output))).Where(op => op.Operator == "DP").ToArray();
        Assert.Equal(2, points.Length);
        Assert.NotNull(Assert.IsType<CosDictionary>(points[0].Operands[1])["MCID"]);
    }

    [Fact]
    public async Task Unmarked_page_loses_inline_alt_without_changing_its_render()
    {
        const string suffix = " 0 0 10 10 re  f\n% keep this comment\nEMC\n";
        var fixture = new Fixture("BT /F1 8 Tf 40 50 Td (X) Tj ET", $"/Figure << /Alt ({Secret}) >> BDC" + suffix);
        var input = fixture.Build();
        var result = await Redact(input);
        AssertAbsent(result.Output, Secret);
        await AssertPageTwoUnchanged(input, result.Output);
        var output = CosDocument.Load(result.Output);
        Assert.EndsWith(suffix, Encoding.ASCII.GetString(PageContent(output)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, true, false, false)]
    [InlineData(2, true, false, false)]
    [InlineData(2, false, true, false)]
    [InlineData(0, true, true, true)]
    public async Task Kept_widget_loses_appearance_and_values_inherited_from_a_cleared_field(
        int flags, bool onPage, bool nested, bool filterOnly)
    {
        var (fixture, _, widget) = WidgetFixture(flags, onPage, nested, filterOnly);
        widget["T"] = null; // This widget belongs to the same terminal field as the removed widget.
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        var kept = FindWidget(output, null);
        foreach (var key in new[] { "AP", "V", "DV", "RV" }) Assert.Null(kept[key]);

        var form = Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["AcroForm"]));
        var root = Assert.IsType<CosDictionary>(output.Resolve(Assert.Single(
            Assert.IsType<CosArray>(output.Resolve(form["Fields"])).Items)));
        var child = Assert.IsType<CosDictionary>(output.Resolve(Assert.Single(
            Assert.IsType<CosArray>(output.Resolve(root["Kids"])).Items)));
        if (nested)
            child = Assert.IsType<CosDictionary>(output.Resolve(Assert.Single(
                Assert.IsType<CosArray>(output.Resolve(child["Kids"])).Items)));
        Assert.Same(kept, child);

        if (flags == 0 && !nested)
        {
            var path = Path.Combine(_folder.FullName, "refilled.pdf");
            await using (var formDocument = await Open(result.Output))
            {
                var field = Assert.Single(await formDocument.GetFormFieldsAsync(1));
                Assert.Equal(string.Empty, field.Value);
                await formDocument.ApplyFormEditsAsync([new PdfFormFieldEdit(1, field.AnnotIndex, Text: "Refilled")]);
                await formDocument.SaveAsync(path);
            }
            await using var reopened = await _engine.OpenAsync(path);
            Assert.Equal("Refilled", Assert.Single(await reopened.GetFormFieldsAsync(1)).Value);
        }
    }

    [Fact]
    public async Task Password_protected_redaction_removes_the_kept_widget_value()
    {
        const string password = "widget-test-password";
        var (fixture, _, widget) = WidgetFixture(0, true, true, false);
        widget["T"] = null;
        var input = PdfSecurity.Protect(fixture.Build(),
            new PdfProtection(password, "owner", PdfPermissions.All));
        var result = await Redact(input, password);
        AssertAbsent(result.Output, Secret, password);
        await using var opened = await _engine.OpenBytesAsync(result.Output, "protected.pdf", password);
        Assert.Equal(2, opened.PageSizes.Count);
    }

    [Theory]
    [InlineData(0, "Off")]
    [InlineData(32768, "Off")]
    [InlineData(65536, "On")]
    public async Task Kept_button_widget_uses_inherited_flags_and_retains_appearances(int flags, string expectedState)
    {
        var (fixture, root, widget) = WidgetFixture(0, true, true, false);
        root.Set("FT", new CosName("Btn")).Set("Ff", new CosInteger(flags))
            .Set("V", new CosName(Secret));
        var off = fixture.Form("0 0 8 8 re S", new CosDictionary());
        var on = fixture.Form("0 0 8 8 re f", new CosDictionary());
        widget.Set("AS", new CosName("On")).Set("AP", new CosDictionary()
            .Set("N", new CosDictionary().Set("Off", off).Set("On", on)));
        widget["DV"] = null;
        widget["RV"] = null;
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        var kept = FindWidget(output, "kept");
        Assert.Equal(expectedState, Assert.IsType<CosName>(kept["AS"]).Value);
        AssertAppearance(output, kept, "0 0 8 8 re S", "Off");
        AssertAppearance(output, kept, "0 0 8 8 re f", "On");
    }

    [Fact]
    public async Task Kept_sibling_with_its_own_value_retains_value_and_appearance()
    {
        var (fixture, _, widget) = WidgetFixture(0, true, true, false);
        const string appearance = "BT /F1 8 Tf 0 0 Td (Independent) Tj ET";
        widget.Set("V", CosString.FromText("Independent"))
            .Set("DV", CosString.FromText("Independent")).Set("RV", CosString.FromText("Independent"))
            .Set("AP", new CosDictionary().Set("N", fixture.Form(appearance, fixture.Resources)));
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        var kept = FindWidget(output, "kept");
        foreach (var key in new[] { "V", "DV", "RV" })
            Assert.Equal("Independent", Assert.IsType<CosString>(output.Resolve(kept[key])).ToText());
        AssertAppearance(output, kept, appearance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shared_terminal_widget_loses_stale_data_without_a_field_value(bool nested)
    {
        var (fixture, root, widget) = WidgetFixture(0, true, nested, false);
        root["V"] = null;
        widget["T"] = null;

        var output = (await Redact(fixture.Build())).Output;
        var kept = FindWidget(CosDocument.Load(output), null);
        foreach (var key in new[] { "AP", "V", "DV", "RV" }) Assert.Null(kept[key]);
        AssertAbsent(output, Secret);
    }

    [Fact]
    public async Task Sibling_default_and_rich_values_survive_clearing_its_inherited_value()
    {
        var (fixture, _, widget) = WidgetFixture(0, true, true, false);
        widget.Set("DV", CosString.FromText("Independent default")).Set("RV", CosString.FromText("Independent rich text"));

        var output = (await Redact(fixture.Build())).Output;
        var kept = FindWidget(CosDocument.Load(output), "kept");
        Assert.Equal("Independent default", Assert.IsType<CosString>(kept["DV"]).ToText());
        Assert.Equal("Independent rich text", Assert.IsType<CosString>(kept["RV"]).ToText());
        Assert.Null(kept["AP"]);
        AssertAbsent(output, Secret);
    }

    [Theory]
    [InlineData("RunLengthDecode")]
    [InlineData("RL")]
    public async Task Run_length_page_content_loses_alternate_text_without_changing_render(string filter)
    {
        var fixture = new Fixture("q Q", "q Q");
        var content = Encoding.ASCII.GetBytes($"/Figure << /Alt ({Secret}) /E ({Secret}) /ActualText ({Secret}) >> BDC 0 0 10 10 re f EMC");
        byte[] encoded = [(byte)(content.Length - 1), .. content, 128];
        fixture.Pages[1]["Contents"] = fixture.Document.Add(new CosStream(
            new CosDictionary().Set("Filter", new CosName(filter)), encoded));
        var input = fixture.Build();

        var result = await Redact(input);

        AssertAbsent(result.Output, Secret);
        await AssertPageTwoUnchanged(input, result.Output);
    }

    [Theory]
    [InlineData("appearance")]
    [InlineData("pattern")]
    public async Task Marked_content_in_streams_outside_page_resources_loses_alternate_text(string kind)
    {
        var fixture = new Fixture("q Q", "q Q");
        const string actualText = "Unresolved form text";
        if (kind == "appearance")
        {
            var appearance = fixture.Form($"/Span << /Alt ({Secret}) /E ({Secret}) /ActualText ({actualText}) >> BDC /Unknown Do EMC", null);
            var widget = fixture.Document.Add(new CosDictionary().Set("Subtype", new CosName("Widget"))
                .Set("T", CosString.FromText("hidden")).Set("FT", new CosName("Tx"))
                .Set("Rect", CosArray.FromNumbers(5, 5, 15, 15)).Set("AP", new CosDictionary().Set("N", appearance)));
            fixture.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([widget]));
        }
        else
        {
            var properties = new CosDictionary().Set("Shape", new CosDictionary().Set("Alt", CosString.FromText(Secret))
                .Set("E", CosString.FromText(Secret)).Set("ActualText", CosString.FromText(Secret)));
            var pattern = fixture.Document.Add(CosPageEdit.Stream("/Figure /Shape BDC 0 0 10 10 re f EMC"u8.ToArray(),
                new CosDictionary().Set("PatternType", new CosInteger(1))
                    .Set("Resources", new CosDictionary().Set("Properties", properties))));
            fixture.Catalog["ExtraPattern"] = pattern;
        }

        var output = (await Redact(fixture.Build())).Output;

        AssertAbsent(output, Secret);
        if (kind == "appearance") Assert.Contains(actualText, DecodedObjects(output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kept_kid_widget_without_any_field_name_or_value_loses_its_appearance()
    {
        var (fixture, root, kept) = WidgetFixture(0, true, false, false);
        root["T"] = null;
        kept["T"] = null; // A kid widget of the field, not a field of its own.
        root["V"] = null;
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
    }

    [Fact]
    public async Task Appearance_stream_without_form_subtype_loses_alternate_text()
    {
        var fixture = new Fixture("q Q", "q Q");
        var appearance = fixture.Document.Add(CosPageEdit.Stream(
            Encoding.ASCII.GetBytes($"/Span << /Alt ({Secret}) /E ({Secret}) >> BDC 0 0 5 5 re f EMC"),
            new CosDictionary().Set("BBox", CosArray.FromNumbers(0, 0, 10, 10))));
        var widget = fixture.Document.Add(new CosDictionary().Set("Subtype", new CosName("Widget"))
            .Set("T", CosString.FromText("hidden")).Set("FT", new CosName("Tx"))
            .Set("Rect", CosArray.FromNumbers(5, 5, 15, 15)).Set("AP", new CosDictionary().Set("N", appearance)));
        fixture.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([widget]));
        AssertAbsent((await Redact(fixture.Build())).Output, Secret);
    }

    [Fact]
    public async Task Text_shown_by_the_last_of_extra_operands_keeps_its_actual_text()
    {
        const string actualText = "Searchable text";
        var fixture = new Fixture("q Q", $"BT /F1 8 Tf 40 50 Td /Span << /ActualText ({actualText}) >> BDC () (ABC) Tj EMC ET");
        var output = (await Redact(fixture.Build())).Output;
        Assert.Contains(actualText, DecodedObjects(output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Form_drawing_only_an_image_from_page_resources_loses_actual_text()
    {
        var fixture = new Fixture("q Q", "/Fig Do");
        AddImage(fixture, secret: false);
        fixture.XObjects["Fig"] = fixture.Form($"/Figure << /ActualText ({Secret}) >> BDC /Im Do EMC", null);
        AssertAbsent((await Redact(fixture.Build())).Output, Secret);
    }

    [Fact]
    public async Task Inline_field_widget_with_appearance_without_form_subtype_loses_alternate_text()
    {
        var fixture = new Fixture("q Q", "q Q");
        var appearance = fixture.Document.Add(CosPageEdit.Stream(
            Encoding.ASCII.GetBytes($"/Span << /Alt ({Secret}) /E ({Secret}) >> BDC 0 0 5 5 re f EMC"),
            new CosDictionary().Set("BBox", CosArray.FromNumbers(0, 0, 10, 10))));
        var widget = new CosDictionary().Set("Subtype", new CosName("Widget"))
            .Set("T", CosString.FromText("hidden")).Set("FT", new CosName("Tx"))
            .Set("Rect", CosArray.FromNumbers(5, 5, 15, 15)).Set("AP", new CosDictionary().Set("N", appearance));
        fixture.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([widget]));
        AssertAbsent((await Redact(fixture.Build())).Output, Secret);
    }

    [Fact]
    public async Task Nameless_neighbour_field_with_its_own_value_keeps_value_and_appearance()
    {
        var (fixture, root, kept) = WidgetFixture(0, true, false, false);
        const string appearance = "BT /F1 8 Tf 0 0 Td (Independent) Tj ET";
        root["T"] = null;
        kept["T"] = null;
        kept.Set("FT", new CosName("Tx")).Set("V", CosString.FromText("Independent"))
            .Set("DV", CosString.FromText("Independent")).Set("RV", CosString.FromText("Independent"))
            .Set("AP", new CosDictionary().Set("N", fixture.Form(appearance, fixture.Resources)));
        var result = await Redact(fixture.Build());
        var output = CosDocument.Load(result.Output);
        var widget = Assert.Single(output.ObjectIds.Select(output.GetObject).OfType<CosDictionary>(), d =>
            (d["Subtype"] as CosName)?.Value == "Widget" && (output.Resolve(d["V"]) as CosString)?.ToText() == "Independent");
        AssertAppearance(output, widget, appearance);
    }

    [Fact]
    public void Run_length_decoder_honors_packet_boundaries_end_marker_and_output_limit()
    {
        byte[] literals = Enumerable.Range(0, 128).Select(number => (byte)number).ToArray();
        byte[] encoded = [0, 42, 127, .. literals, 129, 8, 255, 9, 128, 129, 1];
        byte[] expected = [42, .. literals, .. Enumerable.Repeat((byte)8, 128), 9, 9];
        var dictionary = new CosDictionary().Set("Filter", new CosName("RunLengthDecode"));
        var stream = new CosStream(dictionary, encoded);

        Assert.Equal(expected, CosFilters.Decode(stream, value => value, expected.Length));
        var tooLarge = Assert.Throws<PdfException>(() => CosFilters.Decode(stream, value => value, expected.Length - 1));
        Assert.Equal("A stream is too large to decode.", tooLarge.Message);
        Assert.Throws<PdfException>(() => CosFilters.Decode(new CosStream(dictionary, new byte[] { 2, 42 }), value => value));
        Assert.Throws<PdfException>(() => CosFilters.Decode(new CosStream(dictionary, new byte[] { 255 }), value => value));
    }

    [Theory]
    [InlineData("() Tj", "(X) Tj")]
    [InlineData("[() 120 -50 <>] TJ", "[() 120 (X)] TJ")]
    [InlineData("[120 -50] TJ", "[(X) 120] TJ")]
    [InlineData("() '", "(X) '")]
    [InlineData("1 2 <> \"", "1 2 (X) \"")]
    public async Task Actual_text_requires_a_nonempty_text_operand(string empty, string nonempty)
    {
        const string actualText = "Searchable text";
        var fixture = new Fixture("q Q", "BT /F1 8 Tf 10 TL 40 50 Td\n"
            + $"/Span << /ActualText ({Secret}) >> BDC {empty} EMC\n"
            + $"/Span << /ActualText ({actualText}) >> BDC {nonempty} EMC ET");

        var output = (await Redact(fixture.Build())).Output;

        AssertAbsent(output, Secret);
        Assert.Contains(actualText, DecodedObjects(output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shared_named_marked_properties_keep_actual_text_only_for_text()
    {
        var fixture = new Fixture("q Q",
            "/Figure /Shared BDC 0 0 10 10 re f EMC\nBT /F1 8 Tf 15 25 Td /Span /Shared BDC (ABC) Tj EMC ET");
        fixture.Resources["Properties"] = new CosDictionary().Set("Shared", new CosDictionary()
            .Set("Alt", CosString.FromText(Secret)).Set("E", CosString.FromText(Secret + "-EXPANDED"))
            .Set("ActualText", CosString.FromText("RetainedText")));
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        var spans = ContentTokenizer.Parse(PageContent(output)).Where(op => op.Operator == "BDC").ToArray();
        Assert.Null(Assert.IsType<CosDictionary>(spans[0].Operands[1])["ActualText"]);
        Assert.Equal("Shared", Assert.IsType<CosName>(spans[1].Operands[1]).Value);
        Assert.Contains("RetainedText", DecodedObjects(result.Output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Named_properties_used_only_for_shapes_lose_all_alternate_text()
    {
        var fixture = new Fixture("q Q", "/Figure /Shape BDC 0 0 10 10 re f EMC");
        fixture.Resources["Properties"] = new CosDictionary().Set("Shape", fixture.Document.Add(new CosDictionary()
            .Set("Alt", CosString.FromText(Secret)).Set("E", CosString.FromText(Secret))
            .Set("ActualText", CosString.FromText(Secret))));
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        Assert.Equal("/Figure /Shape BDC 0 0 10 10 re f EMC", Encoding.ASCII.GetString(PageContent(output)));
    }

    [Theory]
    [InlineData("form")]
    [InlineData("pattern")]
    [InlineData("type3")]
    [InlineData("mask")]
    [InlineData("appearance")]
    public async Task Marked_content_metadata_is_removed_from_nested_streams(string kind)
    {
        const string shape = "0 0 10 10 re f";
        var marked = $"/Figure << /Alt ({Secret}) /E ({Secret}-EXPANDED) >> BDC {shape} EMC";
        var invoking = kind switch
        {
            "form" => "/Outer Do",
            "pattern" => "/Pattern cs /P scn 0 0 20 20 re f",
            "type3" => "BT /Glyph 10 Tf 10 20 Td (A) Tj ET",
            "mask" => "q /Mask gs 0 0 20 20 re f Q",
            _ => shape,
        };
        var fixture = new Fixture("q Q", invoking);
        switch (kind)
        {
            case "form":
                fixture.XObjects["Outer"] = fixture.Form("/Inner Do", new CosDictionary().Set("XObject",
                    new CosDictionary().Set("Inner", fixture.Form(marked, new CosDictionary()))));
                break;
            case "pattern":
                fixture.Resources["Pattern"] = new CosDictionary().Set("P", fixture.Document.Add(
                    CosPageEdit.Stream(Encoding.ASCII.GetBytes(marked), new CosDictionary()
                        .Set("Type", new CosName("Pattern")).Set("PatternType", new CosInteger(1))
                        .Set("PaintType", new CosInteger(1)).Set("TilingType", new CosInteger(1))
                        .Set("BBox", CosArray.FromNumbers(0, 0, 10, 10)).Set("XStep", new CosInteger(10))
                        .Set("YStep", new CosInteger(10)).Set("Resources", new CosDictionary()))));
                break;
            case "type3":
                ((CosDictionary)fixture.Resources["Font"]!)["Glyph"] = new CosDictionary()
                    .Set("Type", new CosName("Font")).Set("Subtype", new CosName("Type3"))
                    .Set("FontBBox", CosArray.FromNumbers(0, 0, 10, 10))
                    .Set("FontMatrix", CosArray.FromNumbers(.1, 0, 0, .1, 0, 0))
                    .Set("FirstChar", new CosInteger(65)).Set("LastChar", new CosInteger(65))
                    .Set("Widths", CosArray.FromNumbers(10))
                    .Set("Encoding", new CosDictionary().Set("Differences", new CosArray([new CosInteger(65), new CosName("A")])))
                    .Set("CharProcs", new CosDictionary().Set("A", fixture.Document.Add(
                        CosPageEdit.Stream(Encoding.ASCII.GetBytes("10 0 d0 " + marked)))));
                break;
            case "mask":
                var group = fixture.Form(marked, new CosDictionary(),
                    new CosDictionary().Set("S", new CosName("Transparency")).Set("CS", new CosName("DeviceGray")));
                fixture.Resources["ExtGState"] = new CosDictionary().Set("Mask", new CosDictionary()
                    .Set("SMask", new CosDictionary().Set("S", new CosName("Alpha")).Set("G", group)));
                break;
            case "appearance":
                fixture.Pages[1]["Annots"] = new CosArray([fixture.Document.Add(new CosDictionary()
                    .Set("Subtype", new CosName("Stamp")).Set("Rect", CosArray.FromNumbers(20, 20, 50, 50))
                    .Set("AP", new CosDictionary().Set("N", fixture.Form(marked, new CosDictionary()))
                        .Set("D", fixture.Form(marked, new CosDictionary()))
                        .Set("R", new CosDictionary().Set("On", fixture.Form(marked, new CosDictionary())))))]);
                break;
        }
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_marked_content_retains_actual_text_for_spans_that_show_text(bool textInInner)
    {
        const string drawing = "BT /F1 8 Tf 5 20 Td (ABC) Tj ET";
        var inner = textInInner ? drawing : "0 0 5 5 re f";
        var outer = textInInner ? "0 0 5 5 re f" : drawing;
        var innerValue = textInInner ? "InnerText" : Secret;
        var fixture = new Fixture("q Q", $"/Span << /ActualText (OuterText) /Alt ({Secret}) >> BDC {outer} " +
            $"/Span << /ActualText ({innerValue}) >> BDC {inner} EMC EMC");
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        var output = CosDocument.Load(result.Output);
        var spans = ContentTokenizer.Parse(PageContent(output)).Where(op => op.Operator == "BDC").ToArray();
        Assert.Equal("OuterText", Assert.IsType<CosString>(Assert.IsType<CosDictionary>(spans[0].Operands[1])["ActualText"]).ToText());
        var innerActual = Assert.IsType<CosDictionary>(spans[1].Operands[1])["ActualText"];
        if (textInInner) Assert.Equal("InnerText", Assert.IsType<CosString>(innerActual).ToText());
        else Assert.Null(innerActual);
    }

    [Fact]
    public async Task Actual_text_for_Thai_text_stays_searchable_after_redaction()
    {
        const string thai = "\u0E01\u0E02";
        var input = ThaiTextSearchTests.BuildPdf(["q Q",
            $"BT /F 18 Tf 35 350 Td /Span << /ActualText <FEFF0E010E02> /E ({Secret}) >> BDC (AB) Tj EMC ET"]);
        var result = await Redact(input);
        AssertAbsent(result.Output, Secret);
        await using var before = await Open(input);
        await using var after = await Open(result.Output);
        var expected = Assert.Single(await before.FindTextAsync(1, thai, PdfSearchOptions.None));
        Assert.Equal(expected.Rects, Assert.Single(await after.FindTextAsync(1, thai, PdfSearchOptions.None)).Rects);
    }

    [Fact]
    public async Task Actual_text_is_removed_for_shapes_and_images_but_retained_for_form_text()
    {
        var fixture = new Fixture("q Q", $"/Figure << /ActualText ({Secret}-IMAGE) >> BDC /Im Do EMC " +
            $"/Figure << /ActualText ({Secret}-LINE) >> BDC 0 0 m 10 10 l S EMC " +
            "/Span << /ActualText (FormText) >> BDC /Outer Do EMC");
        AddImage(fixture, secret: false);
        fixture.XObjects["Outer"] = fixture.Form("/Inner Do", new CosDictionary().Set("XObject",
            new CosDictionary().Set("Inner", fixture.Form("BT /F1 8 Tf 10 20 Td (ABC) Tj ET",
                new CosDictionary().Set("Font", fixture.Resources["Font"]!)))));
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        Assert.Contains("FormText", DecodedObjects(result.Output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Page_content_array_tracks_marked_spans_across_stream_boundaries()
    {
        var fixture = new Fixture("q Q", $"/Figure << /ActualText ({Secret}) >> BDC");
        const string suffix = "0 0 10 10 re f EMC\n% exact suffix\n";
        fixture.Pages[1]["Contents"] = new CosArray([fixture.Pages[1]["Contents"]!,
            fixture.Document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(suffix)))]);
        var result = await Redact(fixture.Build());
        AssertAbsent(result.Output, Secret);
        Assert.EndsWith(suffix + "\n", Encoding.ASCII.GetString(PageContent(CosDocument.Load(result.Output))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unreadable_stream_on_unmarked_page_rasterizes_when_inline_image_is_uncertain(bool unsupportedFilter)
    {
        var fixture = new Fixture("q Q", "q Q", $"/Figure << /Alt ({Secret}) >> BDC 0 0 10 10 re f EMC");
        // A malformed BI header has an unprovable boundary, even on an unmarked page.
        var original = Encoding.ASCII.GetBytes(unsupportedFilter ? "opaque encoded data"
            : $"q BI /W ] /Span << /ActualText ({Secret}) >> BDC");
        var dictionary = new CosDictionary();
        if (unsupportedFilter) dictionary.Set("Filter", new CosName("UnsupportedFilter"));
        fixture.Pages[1]["Contents"] = fixture.Document.Add(new CosStream(dictionary, original));
        var result = await Redact(fixture.Build());
        var output = CosDocument.Load(result.Output);
        if (unsupportedFilter)
        {
            var stream = Assert.IsType<CosStream>(output.Resolve(output.GetPages()[1].Dictionary["Contents"]));
            Assert.Equal(original, stream.Data.ToArray());
            Assert.Equal("UnsupportedFilter", (stream.Dictionary["Filter"] as CosName)?.Value);
        }
        else
        {
            Assert.Equal([1], result.ImagePages);
        }
        AssertAbsent(result.Output, Secret, unreadableStream: unsupportedFilter ? original : null);
    }

    private static (Fixture Fixture, CosDictionary Root, CosDictionary Kept) WidgetFixture(
        int flags, bool onPage, bool nested, bool filterOnly)
    {
        var fixture = new Fixture("q Q", "q Q");
        var root = fixture.Document.Reserve();
        var parent = nested ? fixture.Document.Reserve() : root;
        CosDictionary Widget(string title, CosArray rect) => new CosDictionary().Set("Subtype", new CosName("Widget"))
            .Set("T", CosString.FromText(title)).Set("F", new CosInteger(flags)).Set("Rect", rect)
            .Set("AP", new CosDictionary().Set("N", fixture.Form(
                $"BT /F1 8 Tf 0 0 Td ({Secret}) Tj ET", fixture.Resources)));
        var removed = Widget("removed", CosArray.FromNumbers(40, 40, 70, 60));
        if (!filterOnly) removed.Set("Parent", parent);
        var kept = Widget("kept", CosArray.FromNumbers(5, 5, 15, 15)).Set("Parent", parent)
            .Set("DV", CosString.FromText(Secret)).Set("RV", CosString.FromText(Secret));
        var removedRef = fixture.Document.Add(removed);
        var keptRef = fixture.Document.Add(kept);
        var field = new CosDictionary().Set("T", CosString.FromText("shared"))
            .Set("Kids", new CosArray([removedRef, keptRef]));
        var top = nested ? new CosDictionary().Set("Kids", new CosArray([parent])) : field;
        top.Set("FT", new CosName("Tx")).Set("V", CosString.FromText(Secret))
            .Set("DV", CosString.FromText(Secret)).Set("RV", CosString.FromText(Secret));
        if (nested) fixture.Document.Set(parent, field.Set("Parent", root));
        fixture.Document.Set(root, top);
        fixture.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([root]))
            .Set("DA", CosString.FromText("/F1 8 Tf 0 g"))
            .Set("DR", new CosDictionary().Set("Font", fixture.Resources["Font"]!));
        fixture.Pages[0]["Annots"] = new CosArray([removedRef]);
        if (onPage) fixture.Pages[1]["Annots"] = new CosArray([keptRef]);
        return (fixture, top, kept);
    }

    private static CosDictionary FindWidget(CosDocument document, string? title) =>
        Assert.Single(document.ObjectIds.Select(document.GetObject).OfType<CosDictionary>(), d =>
            (d["Subtype"] as CosName)?.Value == "Widget" && (d["T"] as CosString)?.ToText() == title);

    private static void AssertAppearance(CosDocument document, CosDictionary widget, string expected, string? state = null)
    {
        var normal = document.Resolve(Assert.IsType<CosDictionary>(document.Resolve(widget["AP"]))["N"]);
        if (state is not null) normal = document.Resolve(Assert.IsType<CosDictionary>(normal)[state]);
        Assert.Equal(expected, Encoding.ASCII.GetString(CosFilters.Decode(Assert.IsType<CosStream>(normal), document.Resolve)));
    }

    private static byte[] PageContent(CosDocument document) => CosFilters.Decode(
        Assert.IsType<CosStream>(document.Resolve(document.GetPages()[1].Dictionary["Contents"])), document.Resolve);

    private Task<PdfRedactionResult> Redact(byte[] bytes, string? password = null) => PdfRedactor.RedactAsync(bytes,
        [new PdfRedactionArea(0, new NormalizedRect(.35, .3, .6, .4))], _engine, password: password);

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

    private static void AssertAbsent(byte[] output, string secret, string? password = null, byte[]? unreadableStream = null)
    {
        Assert.DoesNotContain(secret, Encoding.Latin1.GetString(output), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, DecodedObjects(output, password, unreadableStream), StringComparison.Ordinal);
        // A compact output must not retain the earlier revisions, even as compressed objects.
        Assert.Equal(1, Encoding.Latin1.GetString(output).Split("startxref", StringSplitOptions.None).Length - 1);
        Assert.Null(CosDocument.Load(output, password).Trailer["Prev"]);
    }

    private static string DecodedObjects(byte[] bytes, string? password = null, byte[]? unreadableStream = null)
    {
        var doc = CosDocument.Load(bytes, password);
        Assert.False(doc.IsLocked);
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
                    if (unreadableStream is null || !s.Data.Span.SequenceEqual(unreadableStream))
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

        public CosReference Form(string content, CosDictionary? resources, CosDictionary? group = null)
        {
            var dictionary = new CosDictionary().Set("Type", new CosName("XObject"))
                .Set("Subtype", new CosName("Form")).Set("BBox", CosArray.FromNumbers(0, 0, 100, 100));
            dictionary["Resources"] = resources;
            dictionary["Group"] = group;
            return Document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content), dictionary));
        }

        public byte[] Build() => Document.Build(_root);
    }
}
