using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Compression;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppCompressionTests
{
    private const string RemovedNotice = "Removed the digital signatures from the copy";
    private static readonly PdfVerifyOptions Offline = new(CheckRevocation: false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Compression_confirms_populated_signature_fields_before_saving_a_copy(bool proceed)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var original = AddSignatureFields(source, populated: true);
        var output = app.PathFor("compressed.pdf");
        Assert.True(await app.OpenAsync(source));
        Assert.Equal(2, (await PdfSignatureVerifier.VerifyFileAsync(source, Offline)).Count);
        Assert.Equal(2, await PdfCompressor.CountSignatureValuesAsync(source, null));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.ConfirmCompressionWithSignatures), proceed);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), output);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.CompressCommand.ExecuteAsync(null);

        var warning = Assert.Single(app.Dialogs.Named(nameof(IDialogService.ConfirmCompressionWithSignatures)));
        Assert.Equal("This file has 2 digital signature(s). The compressed copy will not have digital signatures (the signature images stay, but they cannot verify the document). The original file is not changed. If you need to send the signed document, send the original.", warning.Arguments[0]);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(original, File.ReadAllBytes(source));
        if (!proceed)
        {
            Assert.False(File.Exists(output));
            Assert.Empty(app.Dialogs.Named(nameof(IDialogService.PickSavePdfFile)));
            Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
            return;
        }

        Assert.Contains(RemovedNotice, Summary(app).Split('\n'));
        await AssertSignatureAppearancePreservedAsync(app, output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Batch_compression_warns_once_using_the_number_of_signed_files(bool proceed)
    {
        await using var app = new AppTestHarness();
        // A large lossless picture, so the copy really shrinks and is not replaced by the original (N-006).
        var source = await CreateLargeImagePdfAsync(app);
        var original = AddSignatureFields(source, populated: true);
        var unsigned = TestPdfFactory.CreateReportPdf(app.PathFor("unsigned.pdf"));
        var unsignedOriginal = AddSignatureFields(unsigned, populated: false);
        var folder = app.PathFor("output");
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([source, unsigned], BatchAction.Compress, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.ConfirmCompressionWithSignatures), proceed);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        var warning = Assert.Single(app.Dialogs.Named(nameof(IDialogService.ConfirmCompressionWithSignatures)));
        Assert.Equal("1 of the selected files have digital signatures. Copies that get smaller lose their digital signatures. If a file does not get smaller, it is copied unchanged and keeps its digital signatures. The original files are not changed. If you need to send a signed document, send the original.", warning.Arguments[0]);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Equal(unsignedOriginal, File.ReadAllBytes(unsigned));
        if (!proceed)
        {
            Assert.False(Directory.Exists(folder));
            Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
            return;
        }

        Assert.Single(Summary(app).Split('\n'), line => line == RemovedNotice);
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        await AssertSignatureAppearancePreservedAsync(app, Path.Combine(folder, "source (compressed).pdf"));
        var unsignedCopy = CosDocument.Load(File.ReadAllBytes(Path.Combine(folder, "unsigned (compressed).pdf")));
        var unsignedForm = Assert.IsType<CosDictionary>(unsignedCopy.Resolve(unsignedCopy.Catalog["AcroForm"]));
        Assert.Equal(3, Assert.IsType<CosInteger>(unsignedForm["SigFlags"]).Value);
    }

    [Fact]
    public async Task Compression_does_not_write_if_the_file_has_more_signatures_than_confirmed()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var original = AddSignatureFields(source, populated: true);
        var output = app.PathFor("compressed.pdf");

        await Assert.ThrowsAsync<PdfException>(() => PdfCompressor.CompressAsync(source, null, output,
            new PdfCompressionOptions(), new WpfImageCodec(), approvedSignatureCount: 0, CancellationToken.None));

        Assert.False(File.Exists(output));
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public async Task Compression_asks_for_owner_password_and_preserves_the_original_password()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", PdfPermissions.Print)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        var output = Path.Combine(folder.FullName, "compressed.pdf");
        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), "owner");
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), output);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.CompressCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.True(File.Exists(output));
        await using var asUser = await app.Engine.OpenAsync(output, "reader");
        Assert.True(asUser.IsEncrypted);
        Assert.False(asUser.Permissions.HasFlag(PdfPermissions.Modify));
    }

    [Fact]
    public async Task Compression_cancelled_owner_password_does_not_create_output()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", PdfPermissions.Print)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), (string?)null);

        await app.Model.CompressCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.Empty(folder.EnumerateFileSystemInfos());
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskCompression)));
    }

    [Fact]
    public async Task Compression_does_not_ask_for_owner_password_for_unencrypted_file()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var original = AddSignatureFields(source, populated: false);
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        var output = Path.Combine(folder.FullName, "compressed.pdf");
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), output);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.CompressCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ConfirmCompressionWithSignatures)));
        Assert.DoesNotContain(RemovedNotice, Summary(app), StringComparison.Ordinal);
        Assert.True(File.Exists(output));
        Assert.False(PdfFiles.IsEncrypted(File.ReadAllBytes(output)));
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Theory]
    [InlineData(PdfPermissions.All)]
    public async Task Compression_menu_reports_the_owner_password_requirement(PdfPermissions permissions)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        File.WriteAllBytes(source, PdfSecurity.Protect(File.ReadAllBytes(source), new PdfProtection("reader", "owner", permissions)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));

        var folder = Directory.CreateDirectory(app.PathFor("output"));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), Path.Combine(folder.FullName, "compressed.pdf"));

        await app.Model.CompressCommand.ExecuteAsync(null);

        var error = Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Same(ErrorCatalog.CompressionOwnerPassword, error.Arguments[0]);
        Assert.IsType<PdfRestrictedException>(error.Arguments[1]);
        Assert.Empty(folder.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task Batch_compression_distinguishes_password_failures_and_preserves_an_empty_owner_password()
    {
        await using var app = new AppTestHarness();
        var plain = File.ReadAllBytes(app.CreatePdf());
        var needsPassword = app.PathFor("needs-password.pdf");
        var restricted = app.PathFor("restricted.pdf");
        var emptyOwner = app.PathFor("empty-owner.pdf");
        File.WriteAllBytes(needsPassword, PdfSecurity.Protect(plain, new PdfProtection("reader", "owner", PdfPermissions.All)));
        File.WriteAllBytes(restricted, PdfSecurity.Protect(plain, new PdfProtection(null, "owner", PdfPermissions.Print)));
        File.WriteAllBytes(emptyOwner, ProtectedPdfFactory.Legacy(plain, 3, "V2", "reader", ""));

        var folder = app.PathFor("output");
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([needsPassword, restricted, emptyOwner], BatchAction.Compress, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ConfirmCompressionWithSignatures)));
        var summary = Summary(app);
        Assert.DoesNotContain(RemovedNotice, summary, StringComparison.Ordinal);
        Assert.Contains(ErrorCatalog.BatchPassword.Code, Assert.Single(summary.Split('\n'), line => line.Contains("needs-password.pdf", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains(ErrorCatalog.BatchProtected.Code, Assert.Single(summary.Split('\n'), line => line.Contains("restricted.pdf", StringComparison.Ordinal)), StringComparison.Ordinal);
        var output = Assert.Single(Directory.EnumerateFileSystemEntries(folder));
        Assert.Equal(Path.Combine(folder, "empty-owner (compressed).pdf"), output);
        var sizeSummary = MainViewModel.BatchSizeSummary([(new FileInfo(emptyOwner).Length, new FileInfo(output).Length)]);
        Assert.Contains(Assert.IsType<string>(sizeSummary), summary);
        var saved = PdfSecurity.Open(File.ReadAllBytes(output), null, PdfPermissions.Modify);
        Assert.True(saved.Crypt?.IsOwner);
        await using var asUser = await app.Engine.OpenAsync(output, "reader");
        Assert.True(asUser.IsEncrypted);
        Assert.False(asUser.Permissions.HasFlag(PdfPermissions.Copy));
    }

    // N-006: a batch copy is never larger than its source; a file that does not shrink is copied unchanged.
    [Fact]
    public async Task Batch_compression_keeps_the_original_when_the_result_is_not_smaller()
    {
        await using var app = new AppTestHarness();
        var once = app.PathFor("once.pdf");
        await PdfCompressor.CompressAsync(app.CreatePdf(), null, once, new PdfCompressionOptions(), new WpfImageCodec());
        var compact = File.ReadAllBytes(once);
        var probe = app.PathFor("probe.pdf");
        var again = await PdfCompressor.CompressAsync(once, null, probe, new PdfCompressionOptions(), new WpfImageCodec());
        Assert.True(again.CompressedSize >= again.OriginalSize, "The fixture must not shrink a second time.");
        Assert.False(compact.AsSpan().SequenceEqual(File.ReadAllBytes(probe)));

        var folder = app.PathFor("output");
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([once], BatchAction.Compress, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Empty(Directory.EnumerateFiles(folder, "*.yrk-batch"));
        var output = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal(compact, File.ReadAllBytes(output));
        var summary = Summary(app);
        Assert.Contains("1 file(s) did not get smaller, so the copy is the original file unchanged.", summary, StringComparison.Ordinal);
        Assert.DoesNotContain(RemovedNotice, summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_compression_keeps_signatures_when_the_result_is_not_smaller()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var original = AddSignatureFields(source, populated: true);
        var folder = app.PathFor("output");
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([source], BatchAction.Compress, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.ConfirmCompressionWithSignatures), true);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Empty(Directory.EnumerateFiles(folder, "*.yrk-batch"));
        var output = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal(original, File.ReadAllBytes(output));
        var summary = Summary(app);
        Assert.Contains("1 file(s) did not get smaller, so the copy is the original file unchanged.", summary.Split('\n'));
        Assert.DoesNotContain(RemovedNotice, summary.Split('\n'));
    }

    [Fact]
    public async Task Batch_compression_uses_a_unique_name_when_the_output_exists()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var folder = Directory.CreateDirectory(app.PathFor("output")).FullName;
        var existing = Path.Combine(folder, "source (compressed).pdf");
        var existingBytes = "existing file"u8.ToArray();
        File.WriteAllBytes(existing, existingBytes);
        app.Dialogs.Answer(nameof(IDialogService.AskBatch), new BatchRequest([source], BatchAction.Compress, folder));
        app.Dialogs.Answer(nameof(IDialogService.AskCompression), new PdfCompressionOptions());
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

        await app.Model.BatchCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(existingBytes, File.ReadAllBytes(existing));
        Assert.Empty(Directory.EnumerateFiles(folder, "*.yrk-batch"));
        var output = Assert.Single(Directory.EnumerateFiles(folder).Where(path => path != existing));
        Assert.Equal(Path.Combine(folder, "source (compressed) (2).pdf"), output);
        await using var document = await app.Engine.OpenAsync(output);
        Assert.True(document.PageCount > 0);
    }

    private static async Task<string> CreateLargeImagePdfAsync(AppTestHarness app)
    {
        const int width = 1500, height = 2000;
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var x = i / 4 % width;
            var y = i / 4 / width;
            pixels[i] = (byte)(255 * x / width);
            pixels[i + 1] = (byte)(255 * y / height);
            pixels[i + 2] = 128;
            pixels[i + 3] = 255;
        }
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        var path = app.PathFor("source.pdf");
        await app.Engine.CreateFromImagesAsync([new PdfBitmapInput(ImageConversion.ToPdfImage(bitmap))], new ImagesToPdfOptions(PdfPageSizeMode.A4), path);
        return path;
    }

    private static string Summary(AppTestHarness app) =>
        Assert.IsType<string>(Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNo))).Arguments[0]);

    private static byte[] AddSignatureFields(string path, bool populated)
    {
        var document = CosDocument.Load(File.ReadAllBytes(path));
        var update = new CosIncrementalUpdate(document);
        var page = document.GetPages()[0];
        var appearance = update.Add(new CosStream(new CosDictionary()
            .Set("Type", new CosName("XObject"))
            .Set("Subtype", new CosName("Form"))
            .Set("BBox", CosArray.FromNumbers(0, 0, 80, 20))
            .Set("Resources", new CosDictionary()), "0 0 80 20 re f"u8.ToArray()));
        var fields = new CosArray();
        CosReference? firstSignature = null;
        for (var i = 0; i < 2; i++)
        {
            var field = new CosDictionary().Set("FT", new CosName("Sig"))
                .Set("Type", new CosName("Annot")).Set("Subtype", new CosName("Widget"))
                .Set("T", CosString.FromText($"Signature{i + 1}"))
                .Set("P", new CosReference(page.Id))
                .Set("Rect", CosArray.FromNumbers(72, 92 + i * 30, 152, 112 + i * 30))
                .Set("AP", new CosDictionary().Set("N", appearance))
                .Set("V", CosNull.Instance);
            if (populated)
            {
                var signature = update.Add(new CosDictionary().Set("Type", new CosName("Sig")));
                field["V"] = signature;
                firstSignature ??= signature;
            }
            fields.Items.Add(update.Add(field));
        }

        update.Replace(page.Id, page.Dictionary.Clone().Set("Annots", fields));
        var catalog = document.Catalog.Clone()
            .Set("AcroForm", new CosDictionary().Set("Fields", fields).Set("SigFlags", new CosInteger(3)));
        if (firstSignature is not null)
        {
            catalog["Perms"] = new CosDictionary().Set("DocMDP", firstSignature);
        }
        update.Replace(((CosReference)document.Trailer["Root"]!).Id, catalog);
        var bytes = update.Build().Bytes;
        File.WriteAllBytes(path, bytes);
        return bytes;
    }

    private static async Task AssertSignatureAppearancePreservedAsync(AppTestHarness app, string output)
    {
        await using var opened = await app.Engine.OpenAsync(output);
        var widgets = await opened.GetFormFieldsAsync(0);
        Assert.Equal(2, widgets.Count(widget => widget.Type == PdfFormFieldType.Signature));
        Assert.Empty(await PdfSignatureVerifier.VerifyFileAsync(output, Offline));
        var copy = CosDocument.Load(File.ReadAllBytes(output));
        Assert.Null(copy.Catalog["Perms"]);
        var form = Assert.IsType<CosDictionary>(copy.Resolve(copy.Catalog["AcroForm"]));
        Assert.Null(form["SigFlags"]);
        var fields = Assert.IsType<CosArray>(copy.Resolve(form["Fields"]));
        Assert.Equal(2, fields.Count);
        foreach (var item in fields.Items)
        {
            var field = Assert.IsType<CosDictionary>(copy.Resolve(item));
            Assert.Equal("Sig", Assert.IsType<CosName>(field["FT"]).Value);
            Assert.Null(field["V"]);
            var ap = Assert.IsType<CosDictionary>(copy.Resolve(field["AP"]));
            var normal = Assert.IsType<CosStream>(copy.Resolve(ap["N"]));
            Assert.Equal("0 0 80 20 re f"u8.ToArray(), CosFilters.Decode(normal, copy.Resolve));
        }
    }
}
