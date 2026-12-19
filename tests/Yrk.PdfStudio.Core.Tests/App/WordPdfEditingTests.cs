using System.Security.Cryptography.X509Certificates;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Archive;
using Yrk.PdfStudio.Core.Pdf.Compression;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")] // Changes the process-wide Loc.Language.
public sealed class WordPdfEditingTests
{
    private const string Replacement = "ดาวเหนือ";
    private static readonly NormalizedPoint FirstWord = new(80.0 / 595, 112.0 / 842);

    [Fact]
    public async Task Pdfium_incremental_save_of_typed_xref_can_be_read_without_reconstruction()
    {
        var bytes = CorpusPdfFactory.WordThaiPdf(typedStream: true);
        var original = CosDocument.Load(bytes);
        Assert.False(original.WasReconstructed);
        using var engine = new PdfiumEngine();
        await using var document = await engine.OpenBytesAsync(bytes, "typed-xref.pdf");
        var saved = await document.SaveToBytesAsync();
        Assert.True(saved.AsSpan().StartsWith(bytes));
        var tail = saved.AsSpan();
        var parser = new CosParser(saved) { Position = tail.LastIndexOf("startxref"u8) + "startxref".Length };
        parser.SkipWhitespace();
        parser.Position = (int)parser.ReadInteger();
        var stream = Assert.IsType<CosStream>(parser.ParseIndirectObject().Value);
        Assert.Equal("XRef", Assert.IsType<CosName>(stream.Dictionary["Type"]).Value);
        Assert.Equal(original.StartXref, Assert.IsType<CosInteger>(stream.Dictionary["Prev"]).Value);
        Assert.False(CosDocument.Load(saved).WasReconstructed);

        await using var reopened = await engine.OpenBytesAsync(saved, "first-update.pdf");
        await reopened.RotatePagesAsync([0], 1);
        var second = await reopened.SaveToBytesAsync();
        Assert.True(second.AsSpan().StartsWith(saved));
        var latest = CosDocument.Load(second);
        Assert.False(latest.WasReconstructed);
        Assert.Equal(CosDocument.Load(saved).StartXref, Assert.IsType<CosInteger>(latest.Trailer["Prev"]).Value);
        Assert.Equal(90, Assert.Single(latest.GetPages()).Rotate);
    }

    [Theory]
    [InlineData(null, false)] [InlineData(null, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    [InlineData(false, false)] [InlineData(false, true)]
    public async Task Word_style_Thai_text_can_be_clicked_edited_saved_and_reopened(bool? typedStream, bool incremental)
    {
        await using var app = new AppTestHarness();
        var source = await CreateSource(app.Engine, typedStream, incremental);
        var path = app.PathFor("word-style.pdf");
        File.WriteAllBytes(path, source);
        Assert.True(await app.OpenAsync(path));
        var document = AppTextEditTests.Document(app);
        Assert.Contains(CorpusPdfFactory.WordThaiText, await document.GetPageTextAsync(0), StringComparison.Ordinal);
        Assert.Empty(await document.GetPageItemsAsync(0));

        var edit = await ClickText(app);
        Assert.Contains(CorpusPdfFactory.WordThaiText, edit.Text, StringComparison.Ordinal);
        app.Model.EndTextEdit(edit, Replacement, cancel: false);
        var output = app.PathFor("edited.pdf");
        Assert.True(await app.SaveToAsync(output), string.Join("\n", app.Dialogs.Named("ShowError").SelectMany(c => c.Arguments)));
        Assert.False(CosDocument.Load(File.ReadAllBytes(output)).WasReconstructed);
        Assert.True(await app.OpenAsync(output));
        var extracted = await AppTextEditTests.Document(app).GetPageTextAsync(0);
        Assert.Contains(Replacement, extracted, StringComparison.Ordinal);
        Assert.DoesNotContain(CorpusPdfFactory.WordThaiText, extracted, StringComparison.Ordinal);
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Theory]
    [InlineData(Loc.English, "The saved items on this page could not be read safely.")]
    [InlineData(Loc.Thai, "ไม่สามารถอ่านรายการชิ้นที่บันทึกไว้บนหน้านี้ได้อย่างปลอดภัย")]
    public async Task Unreadable_saved_items_leave_the_click_for_text_editing(string language, string status)
    {
        await using var app = new AppTestHarness();
        var path = app.PathFor("wrong-type.pdf");
        File.WriteAllBytes(path, CorpusPdfFactory.WordXrefStream(CorpusPdfFactory.WordThaiPdf(typedStream: null), typed: true,
            dictionary => dictionary["Type"] = new CosName("Other")));
        var previous = Loc.Language;
        try
        {
            Loc.Language = language;
            Assert.True(await app.OpenAsync(path));
            await Assert.ThrowsAsync<PdfException>(() => AppTextEditTests.Document(app).GetPageItemsAsync(0));
            await ClickText(app, status);
        }
        finally { Loc.Language = previous; }
    }

    [Theory]
    [InlineData("Type", "/Other", 0)]
    [InlineData("W", "[1 4]", 0)]
    [InlineData("W", "[1 -4 2]", 0)]
    [InlineData("W", "[1 9 2]", 0)]
    [InlineData("Size", "0", 0)]
    [InlineData("Size", "1", 0)]
    [InlineData("Size", "2147483648", 0)]
    [InlineData("Index", "1", 0)]
    [InlineData("Index", "[0 1 2]", 0)]
    [InlineData("Index", "[0 1]", 0)]
    [InlineData("Index", null, 1)]
    [InlineData(null, null, 1)]
    public void Missing_type_does_not_allow_invalid_xref_layout(string? key, string? value, int omitRows)
    {
        var classic = CorpusPdfFactory.WordThaiPdf(typedStream: null);
        var data = CorpusPdfFactory.WordXrefStream(classic, typed: false, dictionary =>
        {
            if (key is not null) dictionary[key] = value is null ? null : new CosParser(System.Text.Encoding.ASCII.GetBytes(value)).ParseObject();
        }, omitRows);
        Assert.True(CosDocument.Load(data).WasReconstructed);
    }

    // Every feature that reads the file structure must take all three xref layouts, also after an incremental save.
    [Theory]
    [InlineData(null, false)] [InlineData(null, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    [InlineData(false, false)] [InlineData(false, true)]
    public async Task Redaction_signing_PdfA_and_compression_accept_every_xref_layout(bool? typedStream, bool incremental)
    {
        using var engine = new PdfiumEngine();
        var source = await CreateSource(engine, typedStream, incremental);
        var folder = Directory.CreateTempSubdirectory("yrk-word-cos-");
        try
        {
            // Redaction: the clip band holding the words.
            var band = new NormalizedRect(55.0 / 595, 78.0 / 842, 310.0 / 595, 90.0 / 842);
            await using (var document = await engine.OpenBytesAsync(source, "source.pdf"))
                Assert.Contains(CorpusPdfFactory.WordThaiText, await document.GetTextInAreaAsync(0, band), StringComparison.Ordinal);
            var redacted = await PdfRedactor.RedactAsync(source, [new PdfRedactionArea(0, band)], engine, new WpfImageCodec());
            Assert.False(CosDocument.Load(redacted.Output).WasReconstructed);
            await using (var document = await engine.OpenBytesAsync(redacted.Output, "redacted.pdf"))
            {
                Assert.Empty((await document.GetTextInAreaAsync(0, band)).Trim());
                var text = await document.GetPageTextAsync(0);
                foreach (var character in CorpusPdfFactory.WordThaiText.Where(c => !char.IsWhiteSpace(c)).Distinct())
                    Assert.DoesNotContain(character, text);
            }

            // Signing appends only and verifies.
            using var signer = X509CertificateLoader.LoadPkcs12(
                DigitalIdFactory.CreateSelfSigned("Word Xref Signer", null, null, "word-xref"), "word-xref", X509KeyStorageFlags.EphemeralKeySet);
            var signed = await PdfSigner.SignAsync(source, new PdfSignRequest(signer, Reason: "ทดสอบ"));
            Assert.True(signed.AsSpan(0, source.Length).SequenceEqual(source), "Signing must only append.");
            Assert.False(CosDocument.Load(signed).WasReconstructed);
            var signature = Assert.Single(PdfSignatureVerifier.Verify(signed, new PdfVerifyOptions(CheckRevocation: false)));
            Assert.True(signature.IsIntact);
            Assert.False(signature.ModifiedAfterSigning);

            // PDF/A keeps the words.
            var archived = Sta.Run(() => PdfA.Convert(source, new WpfPdfAFontSource(), "Word"));
            var archive = CosDocument.Load(archived.Pdf);
            Assert.False(archive.WasReconstructed);
            Assert.NotEmpty(Assert.IsType<CosArray>(archive.Resolve(archive.Catalog["OutputIntents"])).Items);
            Assert.IsType<CosStream>(archive.Resolve(archive.Catalog["Metadata"]));
            await using (var document = await engine.OpenBytesAsync(archived.Pdf, "archived.pdf"))
                Assert.Contains(CorpusPdfFactory.WordThaiText, await document.GetPageTextAsync(0), StringComparison.Ordinal);

            // Compression keeps the words.
            var input = Path.Combine(folder.FullName, "word.pdf");
            var output = Path.Combine(folder.FullName, "word-compressed.pdf");
            File.WriteAllBytes(input, source);
            await PdfCompressor.CompressAsync(input, null, output, new PdfCompressionOptions(), new WpfImageCodec());
            var compressed = File.ReadAllBytes(output);
            Assert.False(source.AsSpan().SequenceEqual(compressed));
            Assert.False(CosDocument.Load(compressed).WasReconstructed);
            await using (var document = await engine.OpenBytesAsync(compressed, "compressed.pdf"))
                Assert.Contains(CorpusPdfFactory.WordThaiText, await document.GetPageTextAsync(0), StringComparison.Ordinal);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static async Task<byte[]> CreateSource(PdfiumEngine engine, bool? typedStream, bool incremental)
    {
        var original = CorpusPdfFactory.WordThaiPdf(typedStream);
        Assert.False(CosDocument.Load(original).WasReconstructed);
        if (!incremental) return original;
        await using var document = await engine.OpenBytesAsync(original, "word-original.pdf");
        var saved = await document.SaveToBytesAsync();
        Assert.True(saved.Length > original.Length && saved.AsSpan().StartsWith(original));
        Assert.False(CosDocument.Load(saved).WasReconstructed);
        return saved;
    }

    private static async Task<TextEditViewModel> ClickText(AppTestHarness app, string? expectedStatus = null)
    {
        var page = app.Model.Pages[0];
        app.Model.CurrentTool = AnnotationTool.EditText;
        app.Model.OnPageClicked(page, FirstWord.X, FirstWord.Y);
        Assert.False(await app.Model.TrySelectSavedItemAsync(page, FirstWord.X, FirstWord.Y));
        if (expectedStatus is not null) Assert.Equal(expectedStatus, app.Model.StatusMessage);
        var edit = await Sta.Run(async () =>
        {
            Assert.True(app.Model.BeginPageGesture(page, FirstWord));
            await app.Model.EndPageGesture(FirstWord);
            return Assert.IsType<TextEditViewModel>(app.Model.ActiveTextEdit);
        });
        Assert.True(edit.IsEditing);
        return edit;
    }
}
