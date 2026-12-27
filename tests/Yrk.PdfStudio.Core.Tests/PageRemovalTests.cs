using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Archive;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class PageRemovalTests(ITestOutputHelper output) : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yrk-remove-pages-");

    public void Dispose()
    {
        _engine.Dispose();
        _folder.Delete(recursive: true);
    }

    private static CosDictionary D(string text) => (CosDictionary)new CosParser(Encoding.ASCII.GetBytes(text)).ParseObject();
    private static CosReference R(int number) => new(number, 0);

    // The objects are numbered explicitly to make the cross references easy to inspect.
    internal static byte[] CreatePdf(bool extras = true)
    {
        var builder = new CosNewDocument();
        var catalog = builder.Add(D("<< /Type /Catalog /Pages 2 0 R >>"));
        builder.Add(D("<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>"));
        builder.Add(D("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources 5 0 R /Contents [6 0 R 7 0 R] >>"));
        builder.Add(D("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources 5 0 R /Contents [6 0 R 8 0 R] >>"));
        builder.Add(D("<< /Font << /F 9 0 R >> /XObject << /Im 10 0 R >> >>"));
        builder.Add(new CosStream(new(), "q 8 0 0 8 1 1 cm /Im Do Q\nBT /F 8 Tf 5 90 Td (SHARED) Tj ET"u8.ToArray()));
        builder.Add(new CosStream(new(), "BT /F 8 Tf 5 50 Td (KEEP_PAGE) Tj ET"u8.ToArray()));
        builder.Add(Compressed("BT /F 8 Tf 5 50 Td (GONE_CONTENT) Tj ET"));
        builder.Add(D("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"));
        builder.Add(new CosStream(D("<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 >>"), new byte[] { 255, 0, 0 }));
        if (extras)
        {
            builder.Set(catalog, D("<< /Type /Catalog /Pages 2 0 R /Dests << /GONE_DEST [4 0 R /Fit] >> /Names << /Dests 11 0 R /EmbeddedFiles << /Names [(attachment) 26 0 R] >> >> /Outlines 12 0 R /AcroForm 17 0 R /StructTreeRoot 21 0 R /OpenAction [4 0 R /Fit] /OCProperties << /OCGs [27 0 R] /D << /Order [27 0 R] >> >> /Metadata 28 0 R /OutputIntents [29 0 R] /AF [26 0 R] >>"));
            builder.Set(R(3), D("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources 5 0 R /Contents [6 0 R 7 0 R] /Annots [15 0 R 19 0 R] /StructParents 0 >>"));
            builder.Set(R(4), D("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources 34 0 R /Contents [6 0 R 8 0 R] /Annots [16 0 R 20 0 R] /StructParents 1 >>"));
            builder.Add(D("<< /Kids [30 0 R] >>")); // 11
            builder.Add(D("<< /Type /Outlines /First 13 0 R /Last 13 0 R /Count 2 >>"));
            builder.Add(D("<< /Title (GONE_OUTLINE) /Parent 12 0 R /First 14 0 R /Last 14 0 R /Count 1 /Dest (GONE_NAME) >>"));
            builder.Add(D("<< /Title (KEEP_OUTLINE) /Parent 13 0 R /Dest [3 0 R /Fit] >>"));
            builder.Add(D("<< /Type /Annot /Subtype /Link /P 3 0 R /Rect [0 0 5 5] /Dest /GONE_DEST /A << /S /URI /URI (https://example.test) /Next << /S /GoTo /D (GONE_NAME) >> >> /AA << /E << /S /GoTo /D (GONE_NAME) >> >> /IRT 16 0 R >>"));
            builder.Add(D("<< /Type /Annot /Subtype /Text /P 4 0 R /Rect [1 1 5 5] /Contents (GONE_ANNOTATION) >>"));
            builder.Add(D("<< /Fields [18 0 R 24 0 R 25 0 R] /CO [18 0 R 24 0 R] >>"));
            builder.Add(D("<< /FT /Tx /T (KEEP_FIELD) /V (KEEP_VALUE) /Kids [19 0 R 20 0 R] >>"));
            builder.Add(D("<< /Type /Annot /Subtype /Widget /Parent 18 0 R /P 3 0 R /Rect [0 10 10 20] >>"));
            builder.Add(D("<< /Type /Annot /Subtype /Widget /Parent 18 0 R /P 4 0 R /Rect [0 10 10 20] /AP << /N 31 0 R >> >>"));
            builder.Add(D("<< /Type /StructTreeRoot /K [22 0 R 23 0 R] /ParentTree << /Nums [0 [22 0 R] 1 [23 0 R]] >> /IDTree << /Names [(GONE_ID) 23 0 R (KEEP_ID) 22 0 R] >> >>"));
            builder.Add(D("<< /Type /StructElem /S /P /P 21 0 R /Pg 3 0 R /K 0 /ActualText (KEEP_ACTUAL) >>"));
            var goneStruct = D("<< /Type /StructElem /S /P /P 21 0 R /Pg 4 0 R /K 0 >>");
            goneStruct["ActualText"] = new CosString([0xfe, 0xff, .. Encoding.BigEndianUnicode.GetBytes("GONE_ACTUAL")], true);
            builder.Add(goneStruct);
            builder.Add(D("<< /Type /Annot /Subtype /Widget /FT /Tx /P 4 0 R /T (GONE_FIELD) /V (GONE_VALUE) /DV (GONE_DEFAULT) /RV (GONE_RICH) /Rect [0 0 5 5] >>"));
            builder.Add(D("<< /FT /Tx /T (KEEP_NO_WIDGET) /V (KEEP_STANDALONE) >>"));
            builder.Add(D("<< /Type /Filespec /F (attachment.txt) /AFRelationship /Data /EF << /F 32 0 R >> >>"));
            builder.Add(D("<< /Type /OCG /Name (KEEP_LAYER) >>"));
            builder.Add(new CosStream(D("<< /Type /Metadata /Subtype /XML >>"), "<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><rdf:Description xmlns:pdfaid='http://www.aiim.org/pdfa/ns/id/' pdfaid:part='3' pdfaid:conformance='B'><!--KEEP_METADATA--></rdf:Description></rdf:RDF>"u8.ToArray()));
            builder.Add(D("<< /Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (KEEP_PROFILE) /DestOutputProfile 33 0 R >>"));
            builder.Add(D("<< /Limits [(GONE_NAME) (KEEP_NAME)] /Names [(GONE_NAME) [4 0 R /Fit] (KEEP_NAME) [3 0 R /Fit]] >>"));
            builder.Add(Compressed("% GONE_APPEARANCE"));
            builder.Add(new CosStream(D("<< /Type /EmbeddedFile >>"), "KEEP_ATTACHMENT"u8.ToArray()));
            builder.Add(new CosStream(D("<< /N 3 /Extra (KEEP_ICC) >>"), SrgbProfile.Bytes));
            builder.Add(D("<< /Font << /F 9 0 R /Gone 35 0 R >> /XObject << /Im 10 0 R /GoneImage 36 0 R >> >>"));
            builder.Add(D("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Extra (GONE_FONT) >>"));
            builder.Add(new CosStream(D("<< /Type /XObject /Subtype /Image /Width 4 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 >>"), "GONE_IMAGE!!"u8.ToArray()));
        }
        return builder.Build(catalog);
    }

    internal static CosStream Compressed(string text)
    {
        using var memory = new MemoryStream();
        using (var zlib = new ZLibStream(memory, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(Encoding.ASCII.GetBytes(text));
        return new CosStream(D("<< /Filter /FlateDecode >>"), memory.ToArray());
    }

    internal static byte[] DeleteInCos(byte[] source, bool nullPage = false, string? password = null)
    {
        var document = CosDocument.Load(source, password);
        var pages = document.GetPages();
        var parent = (CosReference)pages[0].Dictionary["Parent"]!;
        var tree = (CosDictionary)document.Resolve(parent)!;
        tree["Kids"] = new CosArray([new CosReference(pages[0].Id)]);
        tree["Count"] = new CosInteger(1);
        var update = new CosIncrementalUpdate(document);
        update.Replace(parent.Id, tree);
        if (nullPage) update.Replace(pages[1].Id, CosNull.Instance);
        return update.Build().Bytes;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deletes_all_page_only_data_and_keeps_shared_content_and_document_features(bool nullPage)
    {
        var source = CreatePdf();
        var edited = DeleteInCos(source, nullPage);
        Assert.Contains("GONE_CONTENT", RawText(edited));
        Assert.Contains("GONE_ACTUAL", RawText(edited));
        var result = PdfPageRemoval.Finish(edited);
        AssertClean(result);
        var doc = CosDocument.Load(result);
        Assert.Single(doc.GetPages());
        var catalog = doc.Catalog;
        Assert.Null(catalog["OpenAction"]);
        var link = (CosDictionary)doc.Resolve(((CosArray)doc.GetPages()[0].Dictionary["Annots"]!)[0])!;
        Assert.Null(link["Dest"]);
        Assert.Null(link["AA"]);
        Assert.Null(link["IRT"]);
        Assert.Null(((CosDictionary)doc.Resolve(link["A"])!)["Next"]);
        var outlines = (CosDictionary)doc.Resolve(catalog["Outlines"])!;
        var child = (CosDictionary)doc.Resolve(outlines["First"])!;
        Assert.Equal("KEEP_OUTLINE", ((CosString)child["Title"]!).ToText());
        Assert.Equal(((CosReference)catalog["Outlines"]!).Id, ((CosReference)child["Parent"]!).Id);
        Assert.Equal(1, ((CosInteger)outlines["Count"]!).Value);
        var names = (CosDictionary)doc.Resolve(catalog["Names"])!;
        var dests = (CosDictionary)doc.Resolve(names["Dests"])!;
        var leaf = (CosDictionary)doc.Resolve(((CosArray)dests["Kids"]!)[0])!;
        Assert.Equal(2, ((CosArray)leaf["Names"]!).Count);
        Assert.All(((CosArray)leaf["Limits"]!).Items, item => Assert.Equal("KEEP_NAME", ((CosString)item).ToText()));
        await using var before = await _engine.OpenBytesAsync(source, "before.pdf");
        await using var after = await _engine.OpenBytesAsync(result, "after.pdf");
        Assert.Equal((await before.RenderPageAsync(0, 100, 100)).Pixels, (await after.RenderPageAsync(0, 100, 100)).Pixels);
        await CheckPdf(result);
        AssertClean(PdfPageRemoval.Finish(result));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task Keeps_encryption_and_passwords(int revision)
    {
        var fixture = new StandardSecurityFixture(revision);
        var crypt = CosCrypt.Open(fixture.Encrypt, fixture.Trailer, "owner")!;
        var plain = CosDocument.Load(CreatePdf());
        plain.Trailer["ID"] = fixture.Trailer["ID"];
        var encrypted = CosCompactWriter.Write(plain, crypt);
        var edited = DeleteInCos(encrypted, nullPage: true, password: "owner");
        var result = PdfPageRemoval.Finish(edited, "reader");
        foreach (var password in new[] { "reader", "owner" })
        {
            var output = CosDocument.Load(result, password);
            Assert.Equal(CosDocument.Load(encrypted, password).Crypt!.Permissions, output.Crypt!.Permissions);
            Assert.Equal(revision, ((CosInteger)output.Crypt.Dictionary["R"]!).Value);
            AssertClean(result, password);
            await using var native = await _engine.OpenBytesAsync(result, "encrypted.pdf", password);
            Assert.Equal(1, native.PageCount);
        }
        await CheckPdf(result, "owner");
    }

    [Fact]
    public void Refuses_signatures_but_drops_usage_rights()
    {
        var doc = CosDocument.Load(CreatePdf());
        doc.Catalog["Perms"] = D("<< /UR3 << /Type /Sig /Contents (USAGE_RIGHTS) >> >>");
        var bytes = CosCompactWriter.Write(doc);
        Assert.False(PdfPageRemoval.HasSignatures(bytes));
        Assert.DoesNotContain("USAGE_RIGHTS", RawText(PdfPageRemoval.Finish(bytes)));
        doc.Catalog["Perms"] = D("<< /DocMDP << /Type /Sig /Contents (SIGNATURE) >> >>");
        bytes = CosCompactWriter.Write(doc);
        Assert.True(PdfPageRemoval.HasSignatures(bytes));
        Assert.Throws<PdfException>(() => PdfPageRemoval.Finish(bytes));
        doc.Catalog["Perms"] = null;
        doc.Catalog["AcroForm"] = D("<< /Fields [<< /FT /Sig /Kids [<< /V << /Type /Sig /Contents (SIGNED) >> >>] >>] >>");
        bytes = CosCompactWriter.Write(doc);
        Assert.True(PdfPageRemoval.HasSignatures(bytes));
        Assert.Throws<PdfException>(() => PdfPageRemoval.Finish(bytes));
    }

    [Fact]
    public async Task Redaction_also_removes_the_old_deleted_pages()
    {
        var edited = DeleteInCos(CreatePdf());
        var result = await PdfRedactor.RedactAsync(edited, [new PdfRedactionArea(0, new(.01, .40, .7, .2))], _engine);
        Assert.DoesNotContain("GONE_", RawText(result.Output));
        Assert.Equal(1, PdfPageRemoval.CountRevisions(result.Output));
    }

    [Fact]
    public async Task Redaction_removes_widgets_with_deleted_page_evidence_but_preserves_unlisted_widgets()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var deletedWidget = doc.AddObject(D("<< /Type /Annot /Subtype /Widget /FT /Tx /P 4 0 R /Rect [0 0 20 10] /T (DELETED_WIDGET) /V (DELETED_WIDGET_VALUE) >>"));
        var unlistedWidget = doc.AddObject(D("<< /Type /Annot /Subtype /Widget /FT /Tx /Rect [0 0 20 10] /T (UNLISTED_WIDGET) /V (UNLISTED_WIDGET_VALUE) >>"));
        doc.GetPages()[1].Dictionary["Annots"] = new CosArray([deletedWidget]);
        doc.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([deletedWidget, unlistedWidget]));
        doc.Catalog["OpenAction"] = D("<< /S /GoTo /Extra (KEEP_GOTO) >>");
        var edited = DeleteInCos(CosCompactWriter.Write(doc), nullPage: true);

        var redacted = await PdfRedactor.RedactAsync(edited, [new PdfRedactionArea(0, new(.70, .70, .10, .10))], _engine);
        var raw = RawText(redacted.Output);
        Assert.DoesNotContain("DELETED_WIDGET_VALUE", raw);
        Assert.Contains("UNLISTED_WIDGET_VALUE", raw);
        Assert.Contains("KEEP_GOTO", raw);

        var finished = PdfPageRemoval.Finish(edited, pagesRemoved: true);
        raw = RawText(finished);
        Assert.DoesNotContain("DELETED_WIDGET_VALUE", raw);
        Assert.DoesNotContain("UNLISTED_WIDGET_VALUE", raw);
        Assert.Contains("KEEP_GOTO", raw);
    }

    [Fact]
    public void Revision_count_ignores_markers_in_streams()
    {
        var document = CosDocument.Load(CreatePdf(false));
        document.Catalog["Test"] = document.AddObject(new CosStream(new(), "startxref\n1\n%%EOF\n"u8.ToArray()));
        var bytes = CosCompactWriter.Write(document);
        Assert.Equal(1, PdfPageRemoval.CountRevisions(bytes));
        Assert.Equal(2, PdfPageRemoval.CountRevisions(DeleteInCos(bytes)));
    }

    [Fact]
    public async Task Damaged_startxref_can_be_saved_after_native_page_deletion()
    {
        var original = CreatePdf(false);
        var marker = original.AsSpan().LastIndexOf("startxref"u8);
        var damaged = original[..marker].Concat("startxref\n1\n%%EOF\n"u8.ToArray()).ToArray();
        Assert.True(CosDocument.Load(damaged).WasReconstructed);
        Assert.False(PdfPageRemoval.HasSignatures(damaged));
        await using var native = await _engine.OpenBytesAsync(damaged, "damaged.pdf");
        await native.DeletePagesAsync([1]);
        var saved = await ((PdfiumDocument)native).SaveToBytesAsync();
        var cleaned = PdfPageRemoval.Finish(saved);
        Assert.Single(CosDocument.Load(cleaned).GetPages());
        Assert.Equal(1, PdfPageRemoval.CountRevisions(cleaned));
        Assert.DoesNotContain("GONE_CONTENT", RawText(cleaned));
        Assert.Contains("KEEP_PAGE", RawText(cleaned));
        await CheckPdf(cleaned);

        // Also exercise Finish's reconstruction path if PDFium produced a fresh, valid xref.
        var savedMarker = saved.AsSpan().LastIndexOf("startxref"u8);
        var reconstructed = saved[..savedMarker].Concat("startxref\n1\n%%EOF\n"u8.ToArray()).ToArray();
        Assert.True(CosDocument.Load(reconstructed).WasReconstructed);
        var recovered = PdfPageRemoval.Finish(reconstructed);
        Assert.Single(CosDocument.Load(recovered).GetPages());
        Assert.Equal(1, PdfPageRemoval.CountRevisions(recovered));
        Assert.DoesNotContain("GONE_CONTENT", RawText(recovered));
        await CheckPdf(recovered);
    }

    [Fact]
    public void Finish_without_page_removal_preserves_unlisted_widgets_and_structure()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var widget = doc.AddObject(D("<< /Type /Annot /Subtype /Widget /FT /Tx /T (UNLISTED_WIDGET) /V (PRESERVED_VALUE) /Rect [0 0 5 5] >>"));
        var standalone = doc.AddObject(D("<< /FT /Tx /T (STANDALONE_FIELD) /V (STANDALONE_VALUE) >>"));
        doc.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([widget, standalone]));
        var element = doc.AddObject(D("<< /Type /StructElem /S /P /ActualText (PRESERVED_STRUCTURE) /K 0 >>"));
        var root = doc.AddObject(new CosDictionary().Set("Type", new CosName("StructTreeRoot"))
            .Set("K", new CosArray([element]))
            .Set("ParentTree", new CosDictionary().Set("Nums", new CosArray([new CosInteger(77), new CosArray([CosNull.Instance, element])]))));
        doc.Catalog["StructTreeRoot"] = root;
        doc.Catalog["Perms"] = D("<< /UR << /Type /Sig /Contents (USAGE_RIGHTS) >> >>");
        var result = PdfPageRemoval.Finish(CosCompactWriter.Write(doc), pagesRemoved: false);
        var raw = RawText(result);
        Assert.Contains("PRESERVED_VALUE", raw);
        Assert.Contains("STANDALONE_VALUE", raw);
        Assert.Contains("PRESERVED_STRUCTURE", raw);
        Assert.DoesNotContain("USAGE_RIGHTS", raw);
        var output = CosDocument.Load(result);
        var form = Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["AcroForm"]));
        Assert.Equal(2, Assert.IsType<CosArray>(output.Resolve(form["Fields"])).Count);
        var structure = Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["StructTreeRoot"]));
        var tree = Assert.IsType<CosDictionary>(output.Resolve(structure["ParentTree"]));
        var nums = Assert.IsType<CosArray>(output.Resolve(tree["Nums"]));
        Assert.Equal(77, Assert.IsType<CosInteger>(nums[0]).Value);
        var parents = Assert.IsType<CosArray>(output.Resolve(nums[1]));
        Assert.IsType<CosNull>(parents[0]);
        Assert.Equal(Assert.IsType<CosReference>(Assert.IsType<CosArray>(structure["K"])[0]).Id,
            Assert.IsType<CosReference>(parents[1]).Id);
    }

    [Fact]
    public void Parent_tree_keeps_retained_elements_even_without_a_page_structparents_key()
    {
        var doc = CosDocument.Load(CreatePdf());
        var structure = Assert.IsType<CosDictionary>(doc.Resolve(doc.Catalog["StructTreeRoot"]));
        structure["ParentTree"] = D("<< /Nums [77 [23 0 R null 22 0 R] 78 [23 0 R]] >>");
        var cleaned = PdfPageRemoval.Finish(DeleteInCos(CosCompactWriter.Write(doc)));
        var output = CosDocument.Load(cleaned);
        var root = Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["StructTreeRoot"]));
        var tree = Assert.IsType<CosDictionary>(output.Resolve(root["ParentTree"]));
        var nums = Assert.IsType<CosArray>(output.Resolve(tree["Nums"]));
        Assert.Equal(2, nums.Count);
        Assert.Equal(77, Assert.IsType<CosInteger>(nums[0]).Value);
        var parents = Assert.IsType<CosArray>(output.Resolve(nums[1]));
        Assert.Equal(3, parents.Count);
        Assert.IsType<CosNull>(parents[0]);
        Assert.IsType<CosNull>(parents[1]);
        Assert.Equal("KEEP_ACTUAL", Assert.IsType<CosString>(Assert.IsType<CosDictionary>(output.Resolve(parents[2]))["ActualText"]).ToText());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Shared_page_and_form_resources_are_pruned_without_changing_kept_pixels(bool direct, bool pagesRemoved)
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var pages = Assert.IsType<CosDictionary>(doc.Resolve(doc.Catalog["Pages"]));
        var kids = new CosArray();
        pages["Kids"] = kids;
        pages["Count"] = new CosInteger(3);
        var pageXObjects = new CosDictionary();
        var sharedPageResources = new CosDictionary().Set("XObject", pageXObjects);
        var formXObjects = new CosDictionary();
        var sharedFormResources = doc.AddObject(new CosDictionary().Set("XObject", formXObjects));
        pages["Resources"] = direct ? sharedPageResources : doc.AddObject(sharedPageResources);
        for (var i = 0; i < 3; i++)
        {
            var name = i == 1 ? "GONE" : "KEEP" + i;
            pageXObjects["Image" + i] = Image(name + "_PIXELS");
            formXObjects["Nested" + i] = Image(name + "_NESTED_PIXELS");
            var form = D("<< /Type /XObject /Subtype /Form /BBox [0 0 20 20] >>");
            form["Resources"] = sharedFormResources;
            pageXObjects["Form" + i] = doc.AddObject(new CosStream(form, Encoding.ASCII.GetBytes($"% {name}_FORM\nq 20 0 0 20 0 0 cm /Nested{i} Do Q")));
            var page = new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", doc.Catalog["Pages"]!)
                .Set("MediaBox", CosArray.FromNumbers(0, 0, 100, 100))
                .Set("Contents", doc.AddObject(new CosStream(new(), Encoding.ASCII.GetBytes($"q 50 0 0 50 5 5 cm /Image{i} Do Q q 1 0 0 1 65 65 cm /Form{i} Do Q"))));
            kids.Items.Add(doc.AddObject(page));
        }
        var original = CosCompactWriter.Write(doc);
        await using var before = await _engine.OpenBytesAsync(original, "shared.pdf");
        var firstPixels = (await before.RenderPageAsync(0, 100, 100)).Pixels;
        var lastPixels = (await before.RenderPageAsync(2, 100, 100)).Pixels;
        await before.DeletePagesAsync([1]);
        var edited = await ((PdfiumDocument)before).SaveToBytesAsync();
        Assert.Contains("GONE_PIXELS", RawText(edited));
        var cleaned = PdfPageRemoval.Finish(edited, pagesRemoved: pagesRemoved);
        var raw = RawText(cleaned);
        Assert.DoesNotContain("GONE_", raw);
        Assert.Contains("KEEP0_PIXELS", raw);
        Assert.Contains("KEEP2_NESTED_PIXELS", raw);
        var output = CosDocument.Load(cleaned);
        Assert.Null(Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["Pages"]))["Resources"]);
        Assert.All(output.GetPages(), page => Assert.NotNull(page.Dictionary["Resources"]));
        await using var after = await _engine.OpenBytesAsync(cleaned, "pruned.pdf");
        Assert.Equal(firstPixels, (await after.RenderPageAsync(0, 100, 100)).Pixels);
        Assert.Equal(lastPixels, (await after.RenderPageAsync(1, 100, 100)).Pixels);
        await CheckPdf(cleaned);

        CosReference Image(string marker)
        {
            var pixels = Encoding.ASCII.GetBytes(marker);
            var dictionary = D("<< /Type /XObject /Subtype /Image /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 >>");
            dictionary["Width"] = new CosInteger(pixels.Length);
            return doc.AddObject(new CosStream(dictionary, pixels));
        }
    }

    [Fact]
    public void Artifact_property_list_is_preserved()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var resources = Assert.IsType<CosDictionary>(doc.Resolve(doc.GetPages()[0].Resources));
        resources["Properties"] = D("<< /Watermark << /Type /Pagination /Subtype /Watermark /Extra (ARTIFACT_PROPERTY) >> >>");
        var first = doc.GetPages()[0].Dictionary;
        first["Contents"] = doc.AddObject(new CosStream(new(), "/Artifact /Watermark BDC q 0 0 10 10 re f Q EMC"u8.ToArray()));
        var cleaned = PdfPageRemoval.Finish(DeleteInCos(CosCompactWriter.Write(doc)));
        Assert.Contains("ARTIFACT_PROPERTY", RawText(cleaned));
        var output = CosDocument.Load(cleaned);
        var properties = Assert.IsType<CosDictionary>(Assert.IsType<CosDictionary>(output.Resolve(output.GetPages()[0].Resources))["Properties"]);
        Assert.Equal("Watermark", Assert.IsType<CosName>(Assert.IsType<CosDictionary>(properties["Watermark"])["Subtype"]).Value);
    }

    [Theory]
    [InlineData("XObject")]
    [InlineData("Pattern")]
    [InlineData("ExtGState")]
    public void Step5_Uncertain_resource_use_refuses_rewrite(string category)
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var page = doc.GetPages()[0];
        var resources = new CosDictionary();
        var hidden = doc.AddObject(new CosStream(D("<< /Type /XObject /Subtype /Form /BBox [0 0 10 10] >>"), "% OLD_CONTENT"u8.ToArray()));
        CosObject entry = category switch
        {
            "ExtGState" => new CosDictionary().Set("SMask", new CosDictionary().Set("G", hidden)),
            "Pattern" => doc.AddObject(new CosStream(D("<< /PatternType 1 /BBox [0 0 10 10] /PaintType 1 /TilingType 1 /XStep 10 /YStep 10 >>"), "% OLD_CONTENT"u8.ToArray())),
            _ => hidden,
        };
        resources[category] = new CosDictionary().Set("Old", entry);
        page.Dictionary["Resources"] = resources;
        page.Dictionary["Contents"] = doc.AddObject(new CosStream(new(), "/Missing Do"u8.ToArray()));
        var bytes = CosCompactWriter.Write(doc);
        var failure = Assert.Throws<PdfUnverifiedResourcesException>(() => PdfPageRemoval.Finish(bytes, pagesRemoved: false));
        Assert.Equal(1, failure.PageCount);
        var allowed = PdfPageRemoval.Finish(bytes, pagesRemoved: false, allowUnverifiedResources: true);
        Assert.Contains("OLD_CONTENT", RawText(allowed));
    }

    [Fact]
    public void Step5_Uncertain_scope_with_no_content_bearing_resources_does_not_refuse_rewrite()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var page = doc.GetPages()[0];
        page.Dictionary["Resources"] = new CosDictionary().Set("ExtGState", new CosDictionary()
            .Set("Alpha", new CosDictionary().Set("ca", new CosReal(.5)).Set("SMask", new CosName("None"))));
        page.Dictionary["Contents"] = doc.AddObject(new CosStream(new(), "/Missing Do"u8.ToArray()));
        Assert.NotEmpty(PdfPageRemoval.Finish(CosCompactWriter.Write(doc), pagesRemoved: false));
    }

    [Fact]
    public void Uncertain_resource_use_keeps_that_pages_resources()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var page = doc.GetPages()[0];
        var resources = Assert.IsType<CosDictionary>(doc.Resolve(page.Resources));
        var xobjects = Assert.IsType<CosDictionary>(doc.Resolve(resources["XObject"]));
        xobjects["Uncertain"] = doc.AddObject(new CosStream(D("<< /Type /XObject /Subtype /Image /Width 15 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 >>"), "UNCERTAIN_IMAGE"u8.ToArray()));
        // An unresolved Do operand prevents the proof from discarding any entries in the scope.
        page.Dictionary["Contents"] = doc.AddObject(new CosStream(new(), "/Missing Do"u8.ToArray()));
        var cleaned = PdfPageRemoval.Finish(CosCompactWriter.Write(doc), pagesRemoved: false, allowUnverifiedResources: true);
        Assert.Contains("UNCERTAIN_IMAGE", RawText(cleaned));
        var output = CosDocument.Load(cleaned);
        var retained = Assert.IsType<CosDictionary>(output.Resolve(output.GetPages()[0].Resources));
        Assert.NotNull(Assert.IsType<CosDictionary>(output.Resolve(retained["XObject"]))["Uncertain"]);
    }

    [Fact]
    public async Task Step5_Corpus_resource_proof_count()
    {
        var files = 0;
        var pages = 0;
        var unverifiedFiles = 0;
        var unverifiedPages = 0;
        // tests/Corpus documents are generated by this factory in a private temp directory.
        foreach (var name in CorpusPdfFactory.Names)
        {
            var sample = await CorpusPdfFactory.CreateAsync(name, _folder.FullName, _engine);
            var document = CosDocument.Load(File.ReadAllBytes(sample.Path), sample.Password);
            files++;
            pages += document.GetPages().Count;
            try { PdfRedactor.PrunePageResources(document); }
            catch (PdfUnverifiedResourcesException ex)
            {
                unverifiedFiles++;
                unverifiedPages += ex.PageCount;
                output.WriteLine($"{name}: {ex.PageCount} unverified pages");
            }
        }
        output.WriteLine($"Corpus: {unverifiedFiles}/{files} files, {unverifiedPages}/{pages} pages with unverified resources.");
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    public void Step5_Replaced_form_value_cleanup_checks_members_of_arrays(bool currentContainsOld, bool defaultContainsOld, bool arrayDefault)
    {
        const string old = "OBSOLETE_SELECTION";
        var doc = CosDocument.Load(CreatePdf(false));
        var oldValue = doc.AddObject(CosString.FromText(old));
        var current = doc.AddObject(new CosArray([CosString.FromText("CURRENT_SELECTION"),
            currentContainsOld ? oldValue : CosString.FromText("ANOTHER_CURRENT")]));
        var defaultValue = arrayDefault ? doc.AddObject(new CosArray([CosString.FromText("OTHER_DEFAULT"),
            defaultContainsOld ? oldValue : CosString.FromText("ANOTHER_DEFAULT")])) : oldValue;
        var field = new CosDictionary().Set("FT", new CosName("Ch")).Set("T", CosString.FromText("Choice"))
            .Set("V", current).Set("DV", defaultValue).Set("I", new CosArray([new CosInteger(0), new CosInteger(1)]));
        doc.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([doc.AddObject(field)]));

        var result = PdfPageRemoval.Finish(CosCompactWriter.Write(doc), pagesRemoved: false,
            replacedFormValues: new Dictionary<string, string> { ["Choice"] = old });
        var output = CosDocument.Load(result);
        var form = Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["AcroForm"]));
        var fields = Assert.IsType<CosArray>(output.Resolve(form["Fields"]));
        var saved = Assert.IsType<CosDictionary>(output.Resolve(Assert.Single(fields.Items)));
        Assert.IsType<CosArray>(output.Resolve(saved["V"]));
        Assert.IsType<CosArray>(output.Resolve(saved["I"]));
        if (!currentContainsOld && defaultContainsOld)
        {
            Assert.Null(saved["DV"]);
            Assert.DoesNotContain(old, RawText(result));
        }
        else
        {
            if (arrayDefault)
            {
                Assert.IsType<CosArray>(output.Resolve(saved["DV"]));
                Assert.Contains("OTHER_DEFAULT", RawText(result));
            }
            else Assert.Equal(old, Assert.IsType<CosString>(output.Resolve(saved["DV"])).ToText());
        }
    }

    [Fact]
    public void Empty_and_unresolvable_signatures_are_not_populated()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var missing = new CosReference(999, 0);
        doc.Catalog["Perms"] = new CosDictionary().Set("DocMDP", missing);
        doc.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([
            new CosDictionary().Set("FT", new CosName("Sig")).Set("V", CosNull.Instance),
            new CosDictionary().Set("FT", new CosName("Sig")).Set("V", missing)]));
        var update = new CosIncrementalUpdate(doc);
        update.Add(new CosDictionary().Set("FT", new CosName("Sig")).Set("V", missing));
        update.Replace(Assert.IsType<CosReference>(doc.Trailer["Root"]).Id, doc.Catalog);
        var bytes = update.Build().Bytes;
        Assert.False(PdfPageRemoval.HasSignatures(bytes));
        Assert.Equal(1, PdfPageRemoval.CountRevisions(PdfPageRemoval.Finish(bytes)));
    }

    [Fact]
    public void Two_hundred_levels_of_structure_elements_are_supported()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var root = new CosDictionary().Set("Type", new CosName("StructTreeRoot"));
        var rootRef = doc.AddObject(root);
        doc.Catalog["StructTreeRoot"] = rootRef;
        CosDictionary parent = root;
        CosReference parentRef = rootRef;
        for (var i = 0; i < 200; i++)
        {
            var child = new CosDictionary().Set("Type", new CosName("StructElem")).Set("S", new CosName("Div")).Set("P", parentRef);
            var reference = doc.AddObject(child);
            parent["K"] = new CosArray([reference]);
            parent = child;
            parentRef = reference;
        }
        parent.Set("Pg", R(3)).Set("K", new CosInteger(0)).Set("ActualText", CosString.FromText("KEEP_DEEP"));
        var cleaned = PdfPageRemoval.Finish(DeleteInCos(CosCompactWriter.Write(doc)));
        var output = CosDocument.Load(cleaned);
        var level = Assert.IsType<CosDictionary>(output.Resolve(output.Catalog["StructTreeRoot"]));
        for (var i = 0; i < 200; i++)
            level = Assert.IsType<CosDictionary>(output.Resolve(Assert.IsType<CosArray>(level["K"])[0]));
        Assert.Equal("KEEP_DEEP", Assert.IsType<CosString>(level["ActualText"]).ToText());
    }

    [Fact]
    public void Cyclic_trees_and_missing_page_references_do_not_retain_deleted_data()
    {
        var doc = CosDocument.Load(CreatePdf());
        var outline = (CosDictionary)doc.Resolve(R(13))!;
        outline["Next"] = R(13);
        var field = (CosDictionary)doc.Resolve(R(18))!;
        ((CosArray)field["Kids"]!).Items.Add(R(18));
        var nameTree = (CosDictionary)doc.Resolve(R(11))!;
        ((CosArray)nameTree["Kids"]!).Items.Add(R(11));
        var structure = (CosDictionary)doc.Resolve(R(21))!;
        ((CosArray)structure["K"]!).Items.Add(R(21));
        var goneWidget = (CosDictionary)doc.Resolve(R(24))!;
        goneWidget["P"] = null;
        var form = (CosDictionary)doc.Resolve(R(17))!;
        var merged = doc.AddObject(D("<< /Subtype /Widget /Type /Annot /FT /Tx /P 3 0 R /T (KEEP_MERGED) /V (KEEP_MERGED_VALUE) /Rect [0 0 2 2] >>"));
        ((CosArray)form["Fields"]!).Items.Add(merged);
        var result = PdfPageRemoval.Finish(DeleteInCos(CosCompactWriter.Write(doc), nullPage: true));
        AssertClean(result);
        Assert.Contains("KEEP_MERGED_VALUE", RawText(result));
    }

    [Fact]
    public void Direct_tree_nodes_can_be_relinked_without_creating_object_cycles()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        doc.Catalog["Outlines"] = D("<< /First << /Title (GONE_DIRECT) /Dest [4 0 R /Fit] /First << /Title (KEEP_DIRECT) /Dest [3 0 R /Fit] >> >> >>");
        doc.Catalog["AcroForm"] = D("<< /Fields [<< /FT /Tx /T (KEEP_DIRECT_FIELD) /Kids [<< /Subtype /Widget /P 3 0 R >> << /Subtype /Widget /P 4 0 R /AP (GONE_DIRECT_WIDGET) >>] >>] >>");
        var cleaned = PdfPageRemoval.Finish(DeleteInCos(CosCompactWriter.Write(doc)));
        var raw = RawText(cleaned);
        Assert.DoesNotContain("GONE_", raw);
        Assert.Contains("KEEP_DIRECT", raw);
        Assert.Contains("KEEP_DIRECT_FIELD", raw);
    }

    [Fact]
    public void Threads_annotation_references_and_structure_objects_are_detached()
    {
        var doc = CosDocument.Load(CreatePdf());
        var thread = new CosDictionary();
        var kept = D("<< /P 3 0 R /R [0 0 10 10] >>");
        var removed = D("<< /P 4 0 R /R [0 0 10 10] /Extra (GONE_BEAD) >>");
        var threadRef = doc.AddObject(thread);
        var keptRef = doc.AddObject(kept);
        var removedRef = doc.AddObject(removed);
        thread["F"] = removedRef;
        kept.Set("T", threadRef).Set("N", removedRef).Set("V", removedRef);
        removed.Set("T", threadRef).Set("N", keptRef).Set("V", keptRef);
        doc.Catalog["Threads"] = new CosArray([threadRef]);
        doc.GetPages()[0].Dictionary["B"] = new CosArray([keptRef]);
        doc.GetPages()[1].Dictionary["B"] = new CosArray([removedRef]);
        doc.Catalog["ExtensionPage"] = R(4);
        var element = (CosDictionary)doc.Resolve(R(23))!;
        element["K"] = D("<< /Type /OBJR /Obj 16 0 R >>");
        var result = PdfPageRemoval.Finish(DeleteInCos(CosCompactWriter.Write(doc), nullPage: true));
        AssertClean(result);
        var output = CosDocument.Load(result);
        var survivingThread = (CosDictionary)output.Resolve(((CosArray)output.Catalog["Threads"]!)[0])!;
        var first = (CosReference)survivingThread["F"]!;
        var survivingBead = (CosDictionary)output.Resolve(first)!;
        Assert.Equal(first.Id, ((CosReference)survivingBead["N"]!).Id);
        Assert.Equal(first.Id, ((CosReference)survivingBead["V"]!).Id);
        Assert.Null(output.Catalog["ExtensionPage"]);
    }

    [Fact]
    public async Task Repeated_native_deletions_remove_each_previous_revision()
    {
        var doc = CosDocument.Load(CreatePdf(false));
        var page = doc.GetPages()[1].Dictionary.Clone();
        page["Contents"] = doc.AddObject(Compressed("% GONE_SECOND"));
        var third = doc.AddObject(page);
        var pages = (CosDictionary)doc.Resolve(doc.Catalog["Pages"])!;
        ((CosArray)pages["Kids"]!).Items.Add(third);
        pages["Count"] = new CosInteger(3);
        var bytes = CosCompactWriter.Write(doc);
        foreach (var pageIndex in new[] { 1, 1 })
        {
            await using var native = await _engine.OpenBytesAsync(bytes, "repeat.pdf");
            await native.DeletePagesAsync([pageIndex]);
            bytes = PdfPageRemoval.Finish(await ((PdfiumDocument)native).SaveToBytesAsync());
            Assert.Equal(1, PdfPageRemoval.CountRevisions(bytes));
            Assert.DoesNotContain("GONE_CONTENT", RawText(bytes));
        }
        Assert.DoesNotContain("GONE_SECOND", RawText(bytes));
        Assert.Contains("KEEP_PAGE", RawText(bytes));
        await CheckPdf(bytes);
    }

    [Fact]
    public async Task Xref_and_object_stream_input_is_rewritten_without_deleted_data()
    {
        var original = WithXrefStream(CreatePdf(), compressObject: 13);
        var document = CosDocument.Load(original);
        Assert.True(document.UsesXrefStream);
        Assert.False(document.WasReconstructed);
        Assert.DoesNotContain("GONE_OUTLINE", Encoding.Latin1.GetString(original));
        var edited = DeleteInCos(original);
        Assert.Contains("GONE_OUTLINE", RawText(edited));
        var result = PdfPageRemoval.Finish(edited);
        AssertClean(result);
        await CheckPdf(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_incremental_xref_tail_is_valid_and_prefix_is_preserved(bool encrypted)
    {
        var source = CreatePdf(false);
        var password = encrypted ? "owner" : null;
        if (encrypted)
        {
            var security = new StandardSecurityFixture(6);
            var doc = CosDocument.Load(source);
            doc.Trailer["ID"] = security.Trailer["ID"];
            source = CosCompactWriter.Write(doc, CosCrypt.Open(security.Encrypt, security.Trailer, password));
        }
        var compressedPage = CosDocument.Load(source, password).GetPages()[0].Id.Number;
        source = WithXrefStream(source, compressObject: compressedPage, password: password);
        await using var native = await _engine.OpenBytesAsync(source, "xref.pdf", password);
        await native.DeletePagesAsync([1]);
        var path = Path.Combine(_folder.FullName, "saved.pdf");
        await native.SaveAsync(path);
        var saved = File.ReadAllBytes(path);
        Assert.Equal(source, saved[..source.Length]);
        var parsed = CosDocument.Load(saved, password);
        Assert.True(parsed.UsesXrefStream);
        Assert.Equal("XRef", ((CosName)parsed.Trailer["Type"]!).Value);
        var parser = new CosParser(saved) { Position = (int)parsed.StartXref };
        _ = parser.ParseIndirectObject();
        parser.SkipWhitespace();
        Assert.True(parser.PeekKeyword("endobj"));
        await CheckPdf(saved, password);
        var savedBytes = await ((PdfiumDocument)native).SaveToBytesAsync();
        Assert.Equal(source, savedBytes[..source.Length]);
        Assert.Equal("XRef", ((CosName)CosDocument.Load(savedBytes, password).Trailer["Type"]!).Value);
        await CheckPdf(savedBytes, password);
        var result = PdfPageRemoval.Finish(saved, password);
        Assert.DoesNotContain("GONE_CONTENT", RawText(result, password));
        Assert.Contains("KEEP_PAGE", RawText(result, password));
        await CheckPdf(result, password);
    }

    [Fact]
    public void Tail_repair_adds_the_missing_self_entry_and_tokens()
    {
        const string prefix = "%PDF-1.7\r\n";
        var broken = prefix + "12 0 obj <</Root 2 0 R /Size 13/Prev 1/W[0 4 1]/Index[2 1]/Length 5>>stream\r\nABCDE\r\nendstream\r\nstartxref\r\n"
            + prefix.Length + "\r\n%%EOF\r\n";
        var repaired = PdfiumIo.RepairIncrementalXrefTail(Encoding.ASCII.GetBytes(broken));
        Assert.Equal(prefix, Encoding.ASCII.GetString(repaired[..prefix.Length]));
        var parser = new CosParser(repaired) { Position = prefix.Length };
        var stream = Assert.IsType<CosStream>(parser.ParseIndirectObject().Value);
        Assert.Equal("XRef", ((CosName)stream.Dictionary["Type"]!).Value);
        Assert.Equal(new long[] { 2, 1, 12, 1 }, ((CosArray)stream.Dictionary["Index"]!).Items.Cast<CosInteger>().Select(i => i.Value));
        Assert.Equal(10, ((CosInteger)stream.Dictionary["Length"]!).Value);
        Assert.Equal(new byte[] { 65, 66, 67, 68, 69, 0, 0, 0, (byte)prefix.Length, 0 }, stream.Data.ToArray());
        Assert.EndsWith("endobj\r\nstartxref\r\n" + prefix.Length + "\r\n%%EOF\r\n", Encoding.ASCII.GetString(repaired));
        foreach (var invalid in new[] { broken.Replace("/Length 5", "/Length 4", StringComparison.Ordinal), "startxref\r\n%%EOF\r\n", broken.Replace("/W[", "/Other[", StringComparison.Ordinal) })
        {
            var bytes = Encoding.ASCII.GetBytes(invalid);
            Assert.Same(bytes, PdfiumIo.RepairIncrementalXrefTail(bytes));
        }
        Assert.Same(repaired, PdfiumIo.RepairIncrementalXrefTail(repaired));

        var alreadyCovered = broken.Replace("/Index[2 1]", "/Index[12 1]", StringComparison.Ordinal);
        var expected = alreadyCovered.Replace("<</Root", "<</Type/XRef /Root", StringComparison.Ordinal)
            .Replace("endstream\r\nstartxref", "endstream\r\nendobj\r\nstartxref", StringComparison.Ordinal);
        Assert.Equal(expected, Encoding.ASCII.GetString(PdfiumIo.RepairIncrementalXrefTail(Encoding.ASCII.GetBytes(alreadyCovered))));
    }

    internal static byte[] WithXrefStream(byte[] bytes, int? compressObject = null, string? password = null)
    {
        var doc = CosDocument.Load(bytes, password);
        var offsets = Regex.Matches(Encoding.Latin1.GetString(bytes), @"(?m)^(\d+) 0 obj\b")
            .ToDictionary(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), match => match.Index);
        using var output = new MemoryStream();
        if (compressObject is int removedNumber)
        {
            var start = offsets[removedNumber];
            var end = offsets.Values.Where(offset => offset > start).DefaultIfEmpty((int)doc.StartXref).Min();
            output.Write(bytes.AsSpan(0, start));
            output.Write(bytes.AsSpan(end, (int)doc.StartXref - end));
            offsets.Remove(removedNumber);
            foreach (var id in offsets.Keys.ToArray())
                if (offsets[id] > start) offsets[id] -= end - start;
        }
        else output.Write(bytes.AsSpan(0, (int)doc.StartXref));
        var writer = new CosWriter(output);
        var objectStreamNumber = doc.Size;
        if (compressObject is int compressedNumber)
        {
            using var objects = new MemoryStream();
            var objectWriter = new CosWriter(objects);
            objectWriter.WriteRaw($"{compressedNumber} 0 ");
            var first = objects.Length;
            objectWriter.Write(doc.GetObject(new CosObjectId(compressedNumber, 0))!);
            var stream = Compressed(Encoding.ASCII.GetString(objects.ToArray()));
            stream.Dictionary.Set("Type", new CosName("ObjStm")).Set("N", new CosInteger(1)).Set("First", new CosInteger(first));
            offsets[objectStreamNumber] = (int)writer.Position;
            var id = new CosObjectId(objectStreamNumber, 0);
            writer.WriteIndirectObject(id, doc.Crypt is { } crypt ? crypt.EncryptObject(stream, id) : stream);
        }
        var xrefNumber = compressObject is null ? objectStreamNumber : objectStreamNumber + 1;
        var xrefOffset = (int)writer.Position;
        offsets[xrefNumber] = xrefOffset;
        var contents = new List<byte>();
        for (var number = 0; number <= xrefNumber; number++)
        {
            var kind = number == compressObject ? 2 : offsets.ContainsKey(number) ? 1 : 0;
            var offset = kind == 2 ? objectStreamNumber : offsets.GetValueOrDefault(number);
            contents.AddRange([(byte)kind, (byte)(offset >> 24), (byte)(offset >> 16), (byte)(offset >> 8), (byte)offset,
                (byte)(number == 0 ? 255 : 0), (byte)(number == 0 ? 255 : 0)]);
        }
        var dictionary = doc.Trailer.Clone().Set("Type", new CosName("XRef"))
            .Set("Size", new CosInteger(xrefNumber + 1)).Set("W", D("<< /W [1 4 2] >>")["W"]!);
        writer.WriteIndirectObject(new CosObjectId(xrefNumber, 0), new CosStream(dictionary, contents.ToArray()));
        writer.WriteRaw($"startxref\n{xrefOffset}\n%%EOF\n");
        return output.ToArray();
    }

    private static void AssertClean(byte[] pdf, string? password = null)
    {
        var raw = RawText(pdf, password);
        Assert.DoesNotContain("GONE_", raw);
        foreach (var marker in new[] { "SHARED", "KEEP_PAGE", "KEEP_OUTLINE", "KEEP_VALUE", "KEEP_ACTUAL",
                     "KEEP_STANDALONE", "KEEP_LAYER", "KEEP_METADATA", "KEEP_PROFILE", "KEEP_ATTACHMENT", "KEEP_ICC" })
            Assert.Contains(marker, raw);
        Assert.Equal(1, PdfPageRemoval.CountRevisions(pdf));
    }

    // Scan bytes independently of the effective xref and reachability, including old revisions,
    // any deflated streams (object streams included), PDF strings and Unicode strings.
    internal static string RawText(byte[] pdf, string? password = null)
    {
        var result = new StringBuilder();
        var crypt = password is null ? null : CosDocument.Load(pdf, password).Crypt;
        var raw = Encoding.Latin1.GetString(pdf);
        Search(pdf);
        foreach (Match match in Regex.Matches(raw, @"(?<![\w])\d+\s+\d+\s+obj\b"))
        {
            try
            {
                var parser = new CosParser(pdf) { Position = match.Index };
                var (id, value) = parser.ParseIndirectObject();
                if (crypt is not null) value = crypt.Decrypt(value, id);
                Visit(value);
            }
            catch (Exception ex) when (ex is PdfException or System.Security.Cryptography.CryptographicException or ArgumentException) { }
        }
        foreach (Match match in Regex.Matches(raw, @"(?<![\w])stream\r?\n"))
        {
            var start = match.Index + match.Length;
            var end = raw.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end >= start) Inflate(pdf[start..end]);
        }
        return result.ToString();

        void Visit(CosObject value)
        {
            switch (value)
            {
                case CosString s: result.AppendLine(s.ToText()); break;
                case CosDictionary d:
                    foreach (var child in d.Entries.Values) Visit(child);
                    break;
                case CosArray a:
                    foreach (var child in a.Items) Visit(child);
                    break;
                case CosStream stream:
                    Visit(stream.Dictionary);
                    Search(stream.Data.ToArray());
                    Inflate(stream.Data.ToArray());
                    break;
            }
        }

        void Search(byte[] data)
        {
            result.AppendLine(Encoding.Latin1.GetString(data));
            result.AppendLine(Encoding.BigEndianUnicode.GetString(data));
            for (var i = 0; i < data.Length; i++)
            {
                if (data[i] != '(' && (data[i] != '<' || i + 1 >= data.Length || data[i + 1] == '<')) continue;
                try
                {
                    var parser = new CosParser(data) { Position = i };
                    if (parser.ParseObject() is CosString s) result.AppendLine(s.ToText());
                }
                catch (PdfException) { }
            }
        }

        void Inflate(byte[] data)
        {
            try
            {
                using var input = new MemoryStream(data);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                Search(output.ToArray());
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { }
        }
    }

    private async Task CheckPdf(byte[] bytes, string? password = null)
    {
        var qpdf = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(dir => Path.Combine(dir.Trim('"'), "qpdf.exe"))
            .Append(@"C:\Program Files\qpdf 12.4.2\bin\qpdf.exe").FirstOrDefault(File.Exists);
        if (qpdf is null) return;
        var path = Path.Combine(_folder.FullName, Guid.NewGuid() + ".pdf");
        await File.WriteAllBytesAsync(path, bytes);
        var info = new ProcessStartInfo(qpdf) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (password is not null) info.ArgumentList.Add("--password=" + password);
        info.ArgumentList.Add("--check");
        info.ArgumentList.Add(path);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }
}
