using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppSignRedactTests
{
    private const string Secret = "REDACTION-PRIVATE-73921";
    private const string PublicText = "Public text outside the marked area";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string RedactionQuestion = nameof(IDialogService.AskYesNoDefaultNo);

    [Fact]
    public async Task Unsaved_page_deletion_updates_signed_banner_until_undo()
    {
        await using var app = new AppTestHarness();
        await using var input = await app.Engine.OpenAsync(app.CreatePdf());
        var pair = app.PathFor("pair.pdf");
        await app.Engine.CombineAsync([input, input], pair);
        using var certificate = NewSigner();
        var signed = app.PathFor("signed.pdf");
        File.WriteAllBytes(signed, await PdfSigner.SignAsync(File.ReadAllBytes(pair), new PdfSignRequest(certificate)));
        Assert.True(await app.OpenAsync(signed));
        await WaitForSignaturesAsync(app);
        var original = app.Model.SignatureBannerText;
        var notifications = 0;
        app.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SignatureBannerText)) notifications++;
        };
        app.Dialogs.Answer("Confirm", true);
        await app.Model.DeletePagesAsync([1]);
        Assert.Single(app.Model.Pages);
        Assert.Equal(Yrk.PdfStudio.App.Localization.Loc.T("This signed document has unsaved changes."), app.Model.SignatureBannerText);
        Assert.True(notifications > 0);

        notifications = 0;
        app.Model.UndoCommand.Execute(null);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (app.Model.IsBusy) await Task.Delay(5, timeout.Token);
        Assert.Equal(2, app.Model.Pages.Count);
        Assert.Equal(original, app.Model.SignatureBannerText);
        Assert.True(notifications > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Combine_cancel_preserves_every_tab_and_existing_output(bool currentMarked)
    {
        await using var other = new AppTestHarness();
        await using var current = new AppTestHarness();
        var first = other.PathFor("first.pdf");
        var second = current.PathFor("second.pdf");
        var output = current.PathFor("existing.pdf");
        var bytes = CreateSecretPdf();
        foreach (var path in new[] { first, second, output }) File.WriteAllBytes(path, bytes);
        Assert.True(await other.OpenAsync(first));
        var page = await MarkAreaAsync(other);
        var mark = Assert.Single(page.RedactionMarks);
        other.Model.IsActiveTab = false;
        Assert.True(await current.OpenAsync(second));
        var active = currentMarked ? await MarkAreaAsync(current) : Assert.Single(current.Model.Pages);
        var marks = active.RedactionMarks.ToArray();
        current.Dialogs.Answer("AskCombine", (object)new[] { first, second, first });
        current.Dialogs.Answer(RedactionQuestion, false);
        current.Dialogs.Answer("PickSavePdfFile", output);
        current.Dialogs.Calls.Clear();

        await current.Model.CombineFilesCommand.ExecuteAsync(null);

        Assert.Equal(["AskCombine", RedactionQuestion], current.Dialogs.Calls.Select(c => c.Name));
        var message = Assert.IsType<string>(current.Dialogs.Calls.Last().Arguments[0]);
        Assert.Contains("first.pdf", message);
        Assert.Equal(currentMarked, message.Contains("second.pdf"));
        Assert.Equal(bytes, File.ReadAllBytes(output));
        Assert.Same(page, Assert.Single(other.Model.Pages));
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
        Assert.Same(active, Assert.Single(current.Model.Pages));
        Assert.Equal(marks, active.RedactionMarks.ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Combine_warns_before_save_when_an_input_is_the_marked_file(bool includeMarkedFile)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("marked.pdf");
        var other = app.PathFor("other.pdf");
        File.WriteAllBytes(source, CreateSecretPdf());
        File.WriteAllBytes(other, CreateSecretPdf());
        var alias = Path.Combine(app.Folder, ".", "marked.pdf");
        Assert.True(await app.OpenAsync(source));
        var page = await MarkAreaAsync(app);
        var mark = Assert.Single(page.RedactionMarks);
        var output = app.PathFor("combined.pdf");
        app.Dialogs.Answer(nameof(IDialogService.AskCombine), (object)new[] { other, includeMarkedFile ? alias : other });
        app.Dialogs.Answer(RedactionQuestion, false);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), includeMarkedFile ? output : (object?)null);
        app.Dialogs.Calls.Clear();

        await app.Model.CombineFilesCommand.ExecuteAsync(null);

        Assert.Equal([nameof(IDialogService.AskCombine), includeMarkedFile ? RedactionQuestion : nameof(IDialogService.PickSavePdfFile)],
            app.Dialogs.Calls.Select(call => call.Name));
        Assert.False(File.Exists(output));
        Assert.Same(page, Assert.Single(app.Model.Pages));
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
    }

    [Theory]
    [InlineData("clean save", false)]
    [InlineData("save", false)]
    [InlineData("save as", false)]
    [InlineData("print", false)]
    [InlineData("print", true)]
    [InlineData("export", false)]
    [InlineData("export", true)]
    [InlineData("PDF/A", false)]
    [InlineData("PDF/A", true)]
    [InlineData("extract", false)]
    [InlineData("split", false)]
    [InlineData("compress", false)]
    [InlineData("compress", true)]
    [InlineData("protect", false)]
    public async Task Declining_unapplied_redactions_leaves_the_file_and_tab_unchanged(string action, bool saveFirst)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var target = app.PathFor("output.pdf");
        Assert.True(await app.OpenAsync(source));
        var page = await MarkAreaAsync(app);
        var mark = Assert.Single(page.RedactionMarks);
        var dirty = action != "clean save";
        if (dirty) AddPendingText(app, page);
        var items = page.Items.ToArray();
        var document = AppTextEditTests.Document(app);
        var files = Directory.GetFiles(app.Folder, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllBytes);
        Assert.Equal(dirty, app.Model.IsDirty);
        app.Dialogs.Calls.Clear();
        app.Dialogs.Answer(RedactionQuestion, false);

        var expectedDialogs = new List<string>();
        switch (action)
        {
            case "clean save":
            case "save":
                await app.Model.SaveCommand.ExecuteAsync(null);
                break;
            case "save as":
                expectedDialogs.Add(nameof(IDialogService.PickSavePdfFile));
                app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), target);
                await app.Model.SaveAsCommand.ExecuteAsync(null);
                break;
            case "print":
                expectedDialogs.Add(nameof(IDialogService.AskYesNo));
                app.Dialogs.Answer(nameof(IDialogService.AskYesNo), saveFirst);
                await app.Model.PrintCommand.ExecuteAsync(null);
                break;
            case "export":
                expectedDialogs.Add(nameof(IDialogService.AskExport));
                expectedDialogs.Add(nameof(IDialogService.AskYesNo));
                app.Dialogs.Answer(nameof(IDialogService.AskExport), new ExportSettings(ExportFormat.Png, [0]));
                app.Dialogs.Answer(nameof(IDialogService.AskYesNo), saveFirst);
                await app.Model.ExportCommand.ExecuteAsync(null);
                break;
            case "PDF/A":
                expectedDialogs.Add(nameof(IDialogService.AskYesNo));
                app.Dialogs.Answer(nameof(IDialogService.AskYesNo), saveFirst);
                await app.Model.SaveAsPdfACommand.ExecuteAsync(null);
                break;
            case "extract":
                await app.Model.ExtractPagesAsync([0]);
                break;
            case "split":
                await app.Model.SplitCommand.ExecuteAsync(null);
                break;
            case "compress":
                expectedDialogs.Add(nameof(IDialogService.AskSaveChanges));
                app.Dialogs.Answer(nameof(IDialogService.AskSaveChanges), saveFirst ? SaveChangesChoice.Save : SaveChangesChoice.Discard);
                await app.Model.CompressCommand.ExecuteAsync(null);
                break;
            default:
                Assert.Equal("protect", action);
                expectedDialogs.Add(nameof(IDialogService.AskProtection));
                expectedDialogs.Add(nameof(IDialogService.PickSavePdfFile));
                app.Dialogs.Answer(nameof(IDialogService.AskProtection), new PdfProtection("reader", "owner", PdfPermissions.All));
                app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), target);
                await app.Model.ProtectCommand.ExecuteAsync(null);
                break;
        }

        expectedDialogs.Add(RedactionQuestion);
        Assert.Equal(expectedDialogs, app.Dialogs.Calls.Select(call => call.Name));
        Assert.True(app.Model.CanSave);
        Assert.Equal(
            "Areas marked for redaction: 1. They have not been applied, so the text and images under them stay in the file. The marks are not kept in the file either.\n\nContinue without redacting?",
            Assert.Single(Assert.Single(app.Dialogs.Named(RedactionQuestion)).Arguments));
        AssertFiles(app, files.Keys.ToArray());
        Assert.All(files, file => Assert.Equal(file.Value, File.ReadAllBytes(file.Key)));
        Assert.True(app.Model.IsActiveTab);
        Assert.Equal(source, app.Model.DocumentPath);
        Assert.Same(document, AppTextEditTests.Document(app));
        Assert.Same(page, Assert.Single(app.Model.Pages));
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
        Assert.Equal(dirty, app.Model.IsDirty);
        Assert.Equal(items, page.Items.ToArray());
        if (dirty)
        {
            Assert.True(app.Model.UndoCommand.CanExecute(null));
            app.Model.UndoCommand.Execute(null);
            Assert.Empty(page.Items);
        }
        Assert.True(app.Model.UndoCommand.CanExecute(null));
        app.Model.UndoCommand.Execute(null);
        Assert.Empty(page.RedactionMarks);
        Assert.False(app.Model.CanSave);
    }

    [Fact]
    public async Task Unlocking_for_extraction_keeps_the_mark_until_the_redaction_warning()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var before = PdfSecurity.Protect(File.ReadAllBytes(source), new("reader", "owner", PdfPermissions.Copy));
        File.WriteAllBytes(source, before);
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(source));
        var page = await MarkAreaAsync(app);
        var mark = Assert.Single(page.RedactionMarks);
        app.Dialogs.Calls.Clear();
        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), "owner");
        app.Dialogs.Answer(RedactionQuestion, false);

        await app.Model.ExtractPagesAsync([0]);

        Assert.Equal([nameof(IDialogService.AskOwnerPassword), RedactionQuestion], app.Dialogs.Calls.Select(call => call.Name));
        AssertFiles(app, source);
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.Same(page, Assert.Single(app.Model.Pages));
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
        Assert.False(app.Model.IsDirty);
        Assert.True(app.Model.UndoCommand.CanExecute(null));
        app.Model.UndoCommand.Execute(null);
        Assert.Empty(page.RedactionMarks);
    }

    [Theory]
    [InlineData("clean save", false)]
    [InlineData("save", false)]
    [InlineData("PDF/A", false)]
    [InlineData("PDF/A", true)]
    public async Task Accepting_unapplied_redactions_warns_once_and_continues(string action, bool saveFirst)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var before = File.ReadAllBytes(source);
        Assert.True(await app.OpenAsync(source));
        var page = await MarkAreaAsync(app);
        if (action == "save" || saveFirst) AddPendingText(app, page);
        app.Dialogs.Answer(RedactionQuestion, true);

        if (action == "PDF/A")
        {
            var target = app.PathFor("archive.pdf");
            if (saveFirst) app.Dialogs.Answer(nameof(IDialogService.AskYesNo), true);
            app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), target);
            await app.Model.SaveAsPdfACommand.ExecuteAsync(null);
            Assert.NotEmpty(File.ReadAllBytes(target));
        }
        else
        {
            await app.Model.SaveCommand.ExecuteAsync(null);
        }

        Assert.Single(app.Dialogs.Named(RedactionQuestion));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        var saved = action == "save" || saveFirst;
        Assert.Equal(saved, !before.SequenceEqual(File.ReadAllBytes(source)));
        Assert.Equal(!saved, app.Model.HasRedactionMarks);
    }

    private static async Task<PageViewModel> MarkAreaAsync(AppTestHarness app)
    {
        var page = Assert.Single(app.Model.Pages);
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.Redact;
        Assert.True(app.Model.BeginPageGesture(page, new(.2, .3)));
        await app.Model.EndPageGesture(new(.4, .4));
        return page;
    }

    private static void AddPendingText(AppTestHarness app, PageViewModel page)
    {
        app.Model.AddTextCommand.Execute(null);
        app.Model.OnPageClicked(page, .2, .6);
        app.Model.CommitText(Assert.Single(page.Items), "Pending text");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Redaction_removes_both_signature_fields_and_appearances(bool scan)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("source.pdf");
        if (scan)
        {
            var white = Enumerable.Repeat((byte)255, 200 * 100 * 4).ToArray();
            await app.Engine.CreateFromImagesAsync([new PdfBitmapInput(new PdfImage(200, 100, white))], new ImagesToPdfOptions(), source);
        }
        else
        {
            File.WriteAllBytes(source, CreateSecretPdf());
        }

        using var certificate = NewSigner();
        var red = new PdfImage(1, 1, [0, 0, 255, 255]);
        var signed = await File.ReadAllBytesAsync(source);
        foreach (var x in new[] { .1, .5 })
        {
            var appearance = new PdfSignatureAppearance(0, new NormalizedRect(x, .05, .25, .1), red);
            signed = await PdfSigner.SignAsync(signed, new PdfSignRequest(certificate, appearance));
        }

        var signatures = PdfSignatureVerifier.Verify(signed, new(CheckRevocation: false));
        Assert.Equal(2, signatures.Count);
        Assert.All(signatures, signature => Assert.True(signature.IsIntact));
        var signedPath = app.PathFor("signed.pdf");
        File.WriteAllBytes(signedPath, signed);
        await using (var original = await app.Engine.OpenAsync(signedPath))
        {
            await AssertSignatureAppearanceAsync(original, visible: true);
        }
        Assert.True(await app.OpenAsync(signedPath));
        await WaitForSignaturesAsync(app);
        var mark = new RedactionMarkViewModel(Assert.Single(app.Model.Pages), new NormalizedRect(.08, .3, .75, .16));
        typeof(MainViewModel).GetMethod("AttachMark", PrivateInstance, [typeof(RedactionMarkViewModel)])!
            .Invoke(app.Model, [mark]);
        var target = app.PathFor("redacted.pdf");
        app.Dialogs.Answer("Confirm", true);
        app.Dialogs.Answer("PickSavePdfFile", target);

        await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(RedactionQuestion));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Equal(scan ? 1 : 0, app.Dialogs.Named("ShowInfo").Length);
        Assert.Equal(signed, File.ReadAllBytes(signedPath));
        var bytes = File.ReadAllBytes(target);
        var pdf = CosDocument.Load(bytes);
        Assert.DoesNotContain(pdf.ObjectIds.Select(pdf.GetObject).OfType<CosDictionary>(), dictionary =>
            pdf.Resolve(dictionary["FT"]) is CosName { Value: "Sig" } || dictionary["ByteRange"] is not null);
        Assert.Empty(PdfSignatureVerifier.Verify(bytes, new(CheckRevocation: false)));
        await using var output = await app.Engine.OpenAsync(target);
        await AssertSignatureAppearanceAsync(output, visible: false);
    }

    private static async Task AssertSignatureAppearanceAsync(IPdfDocument document, bool visible)
    {
        var bitmap = await document.RenderPageAsync(0, 400, 200, PdfWorkPriority.Background);
        foreach (var x in new[] { 90, 250 })
        {
            var pixel = 20 * bitmap.Stride + x * 4;
            Assert.InRange(bitmap.Pixels[pixel], visible ? 0 : 240, visible ? 15 : 255);
            Assert.InRange(bitmap.Pixels[pixel + 1], visible ? 0 : 240, visible ? 15 : 255);
            Assert.InRange(bitmap.Pixels[pixel + 2], 240, 255);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saving_a_clean_signature_in_place_and_as_a_copy_keeps_it_intact(bool encrypted)
    {
        await using var app = new AppTestHarness();
        var source = await File.ReadAllBytesAsync(app.CreatePdf());
        if (encrypted)
            source = PdfSecurity.Protect(source, new PdfProtection("", "test-owner", PdfPermissions.All));
        using var certificate = NewSigner();
        var signed = await PdfSigner.SignAsync(source, new PdfSignRequest(certificate));
        var signedPath = app.PathFor("signed.pdf");
        File.WriteAllBytes(signedPath, signed);
        Assert.True(await app.OpenAsync(signedPath));
        Assert.False(app.Model.IsDirty);

        await app.Model.SaveCommand.ExecuteAsync(null);
        Assert.Equal(signed, File.ReadAllBytes(signedPath));
        var copy = app.PathFor("copy.pdf");
        app.Dialogs.Answer("PickSavePdfFile", copy);
        await app.Model.SaveAsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(RedactionQuestion));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        var saved = File.ReadAllBytes(copy);
        // Save As may add a revision, but the signed range must stay intact (B-064).
        Assert.True(Assert.Single(PdfSignatureVerifier.Verify(saved, new(CheckRevocation: false))).IsIntact);
        Assert.Equal(signed, saved.AsSpan(0, signed.Length).ToArray());
    }

    [Fact]
    public async Task Self_signed_digital_id_becomes_trusted_and_unknown_again_when_certificate_is_removed()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var target = app.PathFor("source (signed).pdf");
        var ids = new DigitalIdStore(app.PathFor("digital-ids"), File.Delete);
        const string password = "app-trust-test-password";
        var id = ids.Create("App trust test " + Guid.NewGuid().ToString("N"),
            "trust@example.test", "Test organization", password);
        using var certificate = DigitalIdStore.Open(id, password);
        // Signing owns and disposes the private certificate; keep only its public part for assertions/removal.
        using var publicCertificate = X509CertificateLoader.LoadCertificate(certificate.RawData);
        Assert.True(await app.OpenAsync(source));
        app.Dialogs.Answer("AskDigitalSign", new DigitalSignOptions(certificate, null, null,
            Visible: false, Handwritten: null, TimestampUrl: null));
        app.Dialogs.Answer("PickSavePdfFile", target);

        await StartSigningAsync(app);
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.True(File.Exists(target));
        Assert.True(await app.OpenAsync(target));
        await WaitForSignaturesAsync(app);
        var unknown = Assert.Single(app.Model.Signatures);
        Assert.Equal(PdfSignatureStatus.IdentityUnknown, unknown.Info.Status);
        Assert.Equal(PdfSignerIdentity.Untrusted, unknown.Info.Identity);
        Assert.True(unknown.CanTrustCertificate);
        Assert.Equal(publicCertificate.RawData, unknown.Info.Certificate!.RawData);

        app.Dialogs.Answer("ConfirmTrustCertificate", true);
        await app.Model.TrustCertificateCommand.ExecuteAsync(unknown);
        await WaitForSignaturesAsync(app);

        Assert.Single(app.Dialogs.Named("ConfirmTrustCertificate"));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        var trusted = Assert.Single(app.Model.Signatures);
        Assert.Equal(PdfSignatureStatus.Valid, trusted.Info.Status);
        Assert.Equal(PdfSignerIdentity.TrustedByUser, trusted.Info.Identity);
        Assert.False(trusted.CanTrustCertificate);
        using (var stored = Assert.Single(app.TrustedCertificates.LoadAll()))
        {
            Assert.Equal(publicCertificate.RawData, stored.RawData);
            Assert.False(stored.HasPrivateKey);
        }

        app.TrustedCertificates.Delete(publicCertificate);
        await WaitForSignaturesAsync(app);

        Assert.Empty(app.TrustedCertificates.LoadAll());
        var removed = Assert.Single(app.Model.Signatures);
        Assert.Equal(PdfSignatureStatus.IdentityUnknown, removed.Info.Status);
        Assert.Equal(PdfSignerIdentity.Untrusted, removed.Info.Identity);
        Assert.True(removed.CanTrustCertificate);
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public async Task Signing_saves_a_signed_copy_with_an_intact_signature_and_preserves_source()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var before = File.ReadAllBytes(source);
        var target = app.PathFor("source (signed).pdf");
        Assert.True(await app.OpenAsync(source));
        using var certificate = NewSigner();
        app.Dialogs.Answer("AskDigitalSign", new DigitalSignOptions(certificate, null, null,
            Visible: false, Handwritten: null, TimestampUrl: null));
        app.Dialogs.Answer("PickSavePdfFile", target);

        await StartSigningAsync(app);
        await WaitForSignaturesAsync(app);

        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.Equal("source (signed).pdf", Assert.Single(app.Dialogs.Named("PickSavePdfFile")).Arguments[0]);
        Assert.Single(app.Dialogs.Named("AskDigitalSign"));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        var signature = Assert.Single(PdfSignatureVerifier.Verify(File.ReadAllBytes(target), new(CheckRevocation: false)));
        // A self-signed test ID need not be trusted; its digest must still verify.
        Assert.True(signature.IsIntact);
        Assert.False(signature.ModifiedAfterSigning);
        Assert.True(signature.CoversWholeDocument);
        Assert.Single(app.Model.Signatures);
        AssertFiles(app, source, target);
    }

    [Fact]
    public async Task Saving_version_before_signing_restores_exact_bytes_and_strips_signed_suffix()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var before = File.ReadAllBytes(source);
        var signedPath = await CreateSignedCopyAsync(app, source);
        var signedBytes = File.ReadAllBytes(signedPath);
        Assert.True(await app.OpenAsync(signedPath));
        await WaitForSignaturesAsync(app);
        var signature = Assert.Single(app.Model.Signatures);
        Assert.True(signature.CanSaveVersionBeforeSigning);
        var target = app.PathFor("source (before signing).pdf");
        app.Dialogs.Answer("Confirm", true);
        app.Dialogs.Answer("PickSavePdfFile", target);
        app.Dialogs.Answer("AskYesNo", false); // Keep the signed document open.

        await app.Model.SaveVersionBeforeSigningCommand.ExecuteAsync(signature);

        Assert.Equal(before, File.ReadAllBytes(target));
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.Equal(signedBytes, File.ReadAllBytes(signedPath));
        Assert.Equal("source (before signing).pdf", Assert.Single(app.Dialogs.Named("PickSavePdfFile")).Arguments[0]);
        Assert.Single(app.Dialogs.Named("Confirm"));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        AssertFiles(app, source, signedPath, target);
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("save")]
    [InlineData("view")]
    public async Task Signature_actions_use_the_open_version_after_the_file_is_replaced(string action)
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var before = File.ReadAllBytes(source);
        var signedPath = await CreateSignedCopyAsync(app, source);
        var signedBytes = File.ReadAllBytes(signedPath);
        Assert.True(await app.OpenAsync(signedPath));
        await WaitForSignaturesAsync(app);
        var signature = Assert.Single(app.Model.Signatures);
        Assert.True(signature.CanSaveVersionBeforeSigning);
        Assert.True(signature.CanTrustCertificate);

        var external = File.ReadAllBytes(TestPdfFactory.CreateTablePdf(app.PathFor("external.pdf")));
        File.Move(signedPath, app.PathFor("held-by-the-tab.pdf"));
        File.WriteAllBytes(signedPath, external);

        if (action == "verify")
        {
            app.Dialogs.Answer(nameof(IDialogService.ConfirmTrustCertificate), true);
            await app.Model.TrustCertificateCommand.ExecuteAsync(signature);
            await WaitForSignaturesAsync(app);

            var trusted = Assert.Single(app.Model.Signatures);
            Assert.Equal(PdfSignerIdentity.TrustedByUser, trusted.Info.Identity);
            Assert.True(trusted.Info.IsIntact);
        }
        else if (action == "save")
        {
            var target = app.PathFor("before signing.pdf");
            app.Dialogs.Answer(nameof(IDialogService.Confirm), true);
            app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), target);
            app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);

            await app.Model.SaveVersionBeforeSigningCommand.ExecuteAsync(signature);

            Assert.Equal(before, File.ReadAllBytes(target));
        }
        else
        {
            string? opened = null;
            await app.Model.ViewSignedVersionAsync(signature, path => opened = path);
            Assert.NotNull(opened);
            string? again = null;
            try
            {
                Assert.Equal(signedBytes, File.ReadAllBytes(opened));
                await app.Model.ViewSignedVersionAsync(signature, path => again = path);
                Assert.NotNull(again);
                // Two tabs can show files with the same name and signer: one must never replace the other's copy.
                Assert.NotEqual(opened, again);
                Assert.Equal(Path.GetFileName(opened), Path.GetFileName(again));
            }
            finally
            {
                File.Delete(opened);
                if (again is not null) File.Delete(again);
            }
        }

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(external, File.ReadAllBytes(signedPath));
    }

    [Fact]
    public async Task Cancelling_sign_again_writes_nothing_and_does_not_ask_for_a_digital_id()
    {
        await using var app = new AppTestHarness();
        var source = app.CreatePdf();
        var signedPath = await CreateSignedCopyAsync(app, source);
        var snapshot = Directory.GetFiles(app.Folder).ToDictionary(path => path, File.ReadAllBytes);
        Assert.True(await app.OpenAsync(signedPath));
        // StartDigitalSignAsync must itself wait for the offline signature pass.
        app.Dialogs.Answer("ConfirmSignAgain", false);

        await StartSigningAsync(app);

        var warning = Assert.Single(app.Dialogs.Named("ConfirmSignAgain"));
        Assert.Equal(1, warning.Arguments[0]);
        Assert.Equal(false, warning.Arguments[1]);
        Assert.Empty(app.Dialogs.Named("AskDigitalSign"));
        Assert.Empty(app.Dialogs.Named("PickSavePdfFile"));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        AssertFiles(app, snapshot.Keys.ToArray());
        foreach (var (path, bytes) in snapshot) Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Applying_redaction_removes_secret_keeps_public_text_and_preserves_source()
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("secret.pdf");
        var before = CreateSecretPdf();
        File.WriteAllBytes(source, before);
        // Prove that both extraction paths can see the secret before redaction.
        await using (var original = await app.Engine.OpenAsync(source))
        {
            Assert.Contains(Secret, await original.GetPageTextAsync(0));
            Assert.Contains(PublicText, await original.GetPageTextAsync(0));
            Assert.NotEmpty(await original.FindTextAsync(0, Secret, PdfSearchOptions.None));
        }
        Assert.Contains(Secret, DecodedObjects(before));
        Assert.True(await app.OpenAsync(source));
        var mark = new RedactionMarkViewModel(Assert.Single(app.Model.Pages), new NormalizedRect(.08, .3, .75, .16));
        typeof(MainViewModel).GetMethod("AttachMark", PrivateInstance, [typeof(RedactionMarkViewModel)])!
            .Invoke(app.Model, [mark]);
        Assert.True(app.Model.HasRedactionMarks);
        var target = app.PathFor("secret (redacted).pdf");
        app.Dialogs.Answer("Confirm", true);
        app.Dialogs.Answer("PickSavePdfFile", target);

        await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Single(app.Dialogs.Named("Confirm"));
        Assert.Equal("secret (redacted).pdf", Assert.Single(app.Dialogs.Named("PickSavePdfFile")).Arguments[0]);
        Assert.Equal(before, File.ReadAllBytes(source));
        await using (var output = await app.Engine.OpenAsync(target))
        {
            var text = await output.GetPageTextAsync(0);
            Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
            Assert.Empty(await output.FindTextAsync(0, Secret, PdfSearchOptions.None));
            Assert.Contains(PublicText, text);
            Assert.NotEmpty(await output.FindTextAsync(0, PublicText, PdfSearchOptions.None));
        }
        var bytes = File.ReadAllBytes(target);
        Assert.DoesNotContain(Secret, Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, DecodedObjects(bytes), StringComparison.Ordinal);
        AssertFiles(app, source, target);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Redaction_asks_for_a_new_name_instead_of_replacing_the_original(bool hardLink)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("secret.pdf");
        var before = CreateSecretPdf();
        File.WriteAllBytes(source, before);
        var original = source;
        if (hardLink)
        {
            original = app.PathFor("alias.pdf");
            Assert.True(CreateHardLink(original, source, IntPtr.Zero));
        }
        Assert.True(await app.OpenAsync(source));
        var mark = new RedactionMarkViewModel(Assert.Single(app.Model.Pages), new NormalizedRect(.08, .3, .75, .16));
        typeof(MainViewModel).GetMethod("AttachMark", PrivateInstance, [typeof(RedactionMarkViewModel)])!
            .Invoke(app.Model, [mark]);
        var target = app.PathFor("secret (redacted).pdf");
        app.Dialogs.Answer("Confirm", true);
        app.Dialogs.Answer("PickSavePdfFile", original, target);

        await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Equal(2, app.Dialogs.Named("PickSavePdfFile").Length);
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.Equal(before, File.ReadAllBytes(original));
        await using var output = await app.Engine.OpenAsync(target);
        Assert.DoesNotContain(Secret, await output.GetPageTextAsync(0), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Redaction_rejects_an_alias_of_the_original_after_releasing_the_document(bool throughJunction)
    {
        await using var app = new AppTestHarness();
        var folder = Directory.CreateDirectory(app.PathFor("original")).FullName;
        var source = Path.Combine(folder, "secret.pdf");
        var before = CreateSecretPdf();
        File.WriteAllBytes(source, before);
        var alias = app.PathFor("alias.pdf");
        var junction = app.PathFor("junction");
        if (throughJunction)
        {
            var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{folder}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(start)!;
            var message = await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, message);
            alias = Path.Combine(junction, "secret.pdf");
        }
        else
        {
            Assert.True(CreateHardLink(alias, source, IntPtr.Zero));
        }
        try
        {
            Assert.True(await app.OpenAsync(source));
            var mark = new RedactionMarkViewModel(Assert.Single(app.Model.Pages), new NormalizedRect(.08, .3, .75, .16));
            typeof(MainViewModel).GetMethod("AttachMark", PrivateInstance, [typeof(RedactionMarkViewModel)])!
                .Invoke(app.Model, [mark]);
            var target = app.PathFor("redacted.pdf");
            var safe = app.PathFor("safe.pdf");
            byte[] other = [1, 2, 3];
            void CreateTargetWhileReleasing(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName != nameof(MainViewModel.HasDocument) || app.Model.HasDocument) return;
                app.Model.PropertyChanged -= CreateTargetWhileReleasing;
                File.WriteAllBytes(target, other);
            }
            app.Model.PropertyChanged += CreateTargetWhileReleasing;
            app.Dialogs.Answer(nameof(IDialogService.Confirm), true);
            app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), target, alias, safe);
            app.Dialogs.Answer(nameof(IDialogService.AskExternalFileSave), ExternalFileSaveChoice.SaveAs);

            await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);

            Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskExternalFileSave)));
            Assert.Equal(ErrorCatalog.PageOutputName, Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError))).Arguments[0]);
            Assert.Equal(before, File.ReadAllBytes(source));
            Assert.Equal(before, File.ReadAllBytes(alias));
            Assert.Equal(other, File.ReadAllBytes(target));
            await using var output = await app.Engine.OpenAsync(safe);
            Assert.DoesNotContain(Secret, await output.GetPageTextAsync(0), StringComparison.Ordinal);
        }
        finally
        {
            if (throughJunction) Directory.Delete(junction);
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);

    private static X509Certificate2 NewSigner()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=App signing test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static async Task<string> CreateSignedCopyAsync(AppTestHarness app, string source)
    {
        using var certificate = NewSigner();
        var target = app.PathFor("source (signed).pdf");
        File.WriteAllBytes(target, await PdfSigner.SignAsync(File.ReadAllBytes(source), new PdfSignRequest(certificate)));
        return target;
    }

    private static Task StartSigningAsync(AppTestHarness app) =>
        (Task)typeof(MainViewModel).GetMethod("StartDigitalSignAsync", PrivateInstance)!.Invoke(app.Model, [false])!;

    private static async Task WaitForSignaturesAsync(AppTestHarness app)
    {
        await ((Task)typeof(MainViewModel).GetField("_signatureFirstPassTask", PrivateInstance)!.GetValue(app.Model)!)
            .WaitAsync(TimeSpan.FromSeconds(30));
        await ((Task)typeof(MainViewModel).GetField("_signatureLoadTask", PrivateInstance)!.GetValue(app.Model)!)
            .WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static void AssertFiles(AppTestHarness app, params string[] expected) =>
        Assert.Equal(expected.Order(), Directory.GetFiles(app.Folder, "*", SearchOption.AllDirectories).Order());

    private static byte[] CreateSecretPdf()
    {
        var document = new CosNewDocument();
        var pages = document.Reserve();
        var font = document.Add(new CosDictionary().Set("Type", new CosName("Font"))
            .Set("Subtype", new CosName("Type1")).Set("BaseFont", new CosName("Helvetica"))
            .Set("FirstChar", new CosInteger(32)).Set("LastChar", new CosInteger(126))
            .Set("Widths", new CosArray(Enumerable.Range(32, 95).Select(_ => new CosInteger(600)))));
        var content = $"BT /F1 10 Tf 40 120 Td ({Secret}) Tj ET BT /F1 10 Tf 40 30 Td ({PublicText}) Tj ET";
        var page = document.Add(new CosDictionary().Set("Type", new CosName("Page")).Set("Parent", pages)
            .Set("MediaBox", CosArray.FromNumbers(0, 0, 400, 200))
            .Set("Resources", new CosDictionary().Set("Font", new CosDictionary().Set("F1", font)))
            .Set("Contents", document.Add(CosPageEdit.Stream(Encoding.ASCII.GetBytes(content)))));
        document.Set(pages, new CosDictionary().Set("Type", new CosName("Pages"))
            .Set("Count", new CosInteger(1)).Set("Kids", new CosArray([page])));
        return document.Build(document.Add(new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", pages)));
    }

    // Same object/decoded-stream inspection as RedactionSecurityTests, including detached objects.
    private static string DecodedObjects(byte[] bytes)
    {
        var document = CosDocument.Load(bytes);
        var text = new StringBuilder();
        var seen = new HashSet<CosObject>(ReferenceEqualityComparer.Instance);
        void Read(CosObject? value)
        {
            value = document.Resolve(value);
            if (value is null || !seen.Add(value)) return;
            switch (value)
            {
                case CosString s: text.AppendLine(s.ToText()); break;
                case CosArray a: foreach (var item in a.Items) Read(item); break;
                case CosStream s:
                    text.AppendLine(Encoding.Latin1.GetString(CosFilters.Decode(s, document.Resolve)));
                    Read(s.Dictionary);
                    break;
                case CosDictionary d: foreach (var item in d.Entries.Values) Read(item); break;
            }
        }
        foreach (var id in document.ObjectIds) Read(document.GetObject(id));
        return text.ToString();
    }
}
