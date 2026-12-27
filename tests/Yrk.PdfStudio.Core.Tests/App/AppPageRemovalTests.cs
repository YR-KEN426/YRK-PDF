using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Forms;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Redaction;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppPageRemovalTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [Theory]
    [InlineData(ExternalFileSaveChoice.Cancel)]
    [InlineData(ExternalFileSaveChoice.Overwrite)]
    [InlineData(ExternalFileSaveChoice.SaveAs)]
    public async Task Illustrator_overwrite_choices(ExternalFileSaveChoice choice)
    {
        await using var app = new AppTestHarness();
        var bytes = IllustratorTests.Source();
        var original = app.PathFor("drawing.AI");
        var copy = app.PathFor("copy.pdf");
        File.WriteAllBytes(original, bytes);
        Assert.True(await app.OpenAsync(original));
        await DeleteAsync(app, 1);
        app.Dialogs.Answer("AskIllustratorOverwrite", choice);
        app.Dialogs.Answer("PickSavePdfFile", copy);
        Assert.Equal(choice != ExternalFileSaveChoice.Cancel, await app.SaveToAsync(original));
        Assert.Single(app.Dialogs.Named("AskIllustratorOverwrite"));
        if (choice != ExternalFileSaveChoice.Overwrite) Assert.Equal(bytes, File.ReadAllBytes(original));
        Assert.Equal(choice == ExternalFileSaveChoice.SaveAs, File.Exists(copy));
        if (choice != ExternalFileSaveChoice.Cancel)
            IllustratorTests.Check(File.ReadAllBytes(choice == ExternalFileSaveChoice.SaveAs ? copy : original));
        else Assert.True(app.Model.IsDirty);
    }

    [Theory]
    [InlineData("extract")]
    [InlineData("archive")]
    [InlineData("undo")]
    [InlineData("text")]
    [InlineData("undo-text")]
    [InlineData("redo-text")]
    public async Task Illustrator_save_routes(string route)
    {
        await using var app = new AppTestHarness();
        var input = IllustratorTests.Source(route.EndsWith("text", StringComparison.Ordinal) ? EditableSource() : null);
        var source = await OpenAsync(app, input);
        var output = app.PathFor("result.pdf");
        if (route.EndsWith("text", StringComparison.Ordinal)) await ReplaceTextAsync(app);
        else if (route != "extract") await DeleteAsync(app, 1);
        if (route.StartsWith("undo", StringComparison.Ordinal) || route == "redo-text")
        {
            app.Model.UndoCommand.Execute(null);
            await IdleAsync(app);
        }
        if (route == "redo-text")
        {
            app.Model.RedoCommand.Execute(null);
            await IdleAsync(app);
        }
        app.Dialogs.Answer("PickSavePdfFile", output);
        if (route == "archive") await app.Model.SaveAsPdfACommand.ExecuteAsync(null);
        else if (route == "extract") await app.Model.ExtractPagesAsync([0]);
        else Assert.True(await app.SaveToAsync(output));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        var bytes = File.ReadAllBytes(output);
        if (route.StartsWith("undo", StringComparison.Ordinal)) IllustratorTests.Preserved(bytes);
        else if (route is "text" or "redo-text") Assert.DoesNotContain("AI_SECRET_", PageRemovalTests.RawText(bytes));
        else if (route == "extract") Clean(bytes, "AI_SECRET_");
        else IllustratorTests.Check(bytes);
        Assert.Equal(input, File.ReadAllBytes(source));
    }

    [Theory]
    [InlineData("form")]
    [InlineData("comment")]
    [InlineData("recovery-keep")]
    [InlineData("archive-keep")]
    [InlineData("insert-undo")]
    public async Task Illustrator_preserves_private_bytes(string action)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, IllustratorTests.Source(action == "form" ? FormSource("previous") : null));
        if (action == "archive-keep")
        {
            var output = app.PathFor("copy.pdf");
            app.Dialogs.Answer("PickSavePdfFile", output);
            await app.Model.SaveAsPdfACommand.ExecuteAsync(null);
            IllustratorTests.Preserved(File.ReadAllBytes(output));
            return;
        }
        if (action == "recovery-keep")
        {
            using var recoveryLock = RecoveryFolderLock.Enter();
            var previous = RecoveryStore.Folder;
            RecoveryStore.Folder = app.PathFor("recovery");
            try
            {
                await DeleteAsync(app, 1);
                app.Model.UndoCommand.Execute(null);
                await IdleAsync(app);
                await app.Model.WriteRecoveryAsync();
                var entry = JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(Assert.Single(Directory.GetFiles(RecoveryStore.Folder, "*.json"))))!;
                Assert.False(entry.ContentMayRemain);
                IllustratorTests.Preserved(File.ReadAllBytes(entry.PdfPath));
                await using var recovered = new AppTestHarness();
                var restored = RecoveryStore.Restore(entry);
                Assert.True(await recovered.OpenAsync(restored));
                Assert.True(await recovered.SaveToAsync(restored));
                IllustratorTests.Preserved(File.ReadAllBytes(restored));
            }
            finally { RecoveryStore.DeleteWritten(); RecoveryStore.Folder = previous; }
            return;
        }
        if (action == "form")
        {
            var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
            new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = "new";
        }
        else if (action == "comment")
        {
            await (Task<string?>)Invoke(app, "AddAnnotationAsync", app.Model.Pages[0],
                new PdfNoteSpec(new(.3, .3), new PdfColor(255, 255, 0)))!;
        }
        else
        {
            var extra = app.PathFor("extra.pdf");
            File.WriteAllBytes(extra, PageRemovalTests.CreatePdf(false));
            app.Dialogs.Answer("PickPdfFile", extra);
            await app.Model.InsertPagesFromFileAsync(1);
            Assert.Equal(4, app.Model.Pages.Count);
            app.Model.UndoCommand.Execute(null);
            await IdleAsync(app);
        }
        Assert.True(app.Model.IsDirty);
        Assert.True(await app.SaveToAsync(source));
        IllustratorTests.Preserved(File.ReadAllBytes(source));
    }

    private const string Gone = "GONE_CONTENT";
    private const string Comment = "PRIVATE_COMMENT_321";
    private const string Value = "PRIVATE_VALUE_123";

    private static IPdfDocument Document(AppTestHarness app) => AppTextEditTests.Document(app);
    private static object? Invoke(AppTestHarness app, string method, params object?[] args) =>
        typeof(MainViewModel).GetMethod(method, Private)!.Invoke(app.Model, args);

    private static byte[] Format(byte[] bytes, string format) => format switch
    {
        "object-stream" => PageRemovalTests.WithXrefStream(bytes, compressObject: 4),
        "encrypted" => PdfSecurity.Protect(bytes, new PdfProtection("", "owner", PdfPermissions.All)),
        _ => bytes,
    };

    private static async Task<string> OpenAsync(AppTestHarness app, byte[] bytes)
    {
        var source = app.PathFor("source.pdf");
        File.WriteAllBytes(source, bytes);
        Assert.True(await app.OpenAsync(source));
        return source;
    }

    private static async Task DeleteAsync(AppTestHarness app, params int[] pages)
    {
        app.Dialogs.Answer("Confirm", true, true);
        await app.Model.DeletePagesAsync(pages);
        Assert.True(app.Model.IsDirty);
    }

    [Fact]
    public async Task Blank_page_undo_preserves_illustrator_data()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, IllustratorTests.Source());
        await app.Model.InsertBlankPageAsync([0]);
        Assert.Equal(3, app.Model.Pages.Count);
        app.Model.UndoCommand.Execute(null);
        await IdleAsync(app);
        app.Model.RedoCommand.Execute(null);
        await IdleAsync(app);
        Assert.Equal(3, app.Model.Pages.Count);
        app.Model.UndoCommand.Execute(null);
        await IdleAsync(app);
        Assert.True(await app.SaveToAsync(source));
        IllustratorTests.Preserved(File.ReadAllBytes(source));
    }

    [Fact]
    public async Task Blank_page_respects_signature_warning()
    {
        await using var app = new AppTestHarness();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Blank page", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        await OpenAsync(app, await PdfSigner.SignAsync(IllustratorTests.Source(), new PdfSignRequest(cert)));
        app.Dialogs.Answer("Confirm", false);
        await app.Model.InsertBlankPageAsync([0]);
        Assert.Equal(2, app.Model.Pages.Count);
        Assert.Contains(app.Dialogs.Named("Confirm"), call => ((string)call.Arguments[0]!).Contains("digital signatures"));
    }

    private static async Task IdleAsync(AppTestHarness app)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (app.Model.IsBusy) await Task.Delay(10, timeout.Token);
    }

    private static void Clean(byte[] bytes, string marker, string? password = null)
    {
        Assert.DoesNotContain(marker, PageRemovalTests.RawText(bytes, password));
        Assert.Equal(1, PdfPageRemoval.CountRevisions(bytes));
    }

    [Theory]
    [InlineData("table", false)]
    [InlineData("table", true)]
    [InlineData("object-stream", false)]
    [InlineData("object-stream", true)]
    [InlineData("encrypted", false)]
    [InlineData("encrypted", true)]
    public async Task Delete_and_save_removes_page_bytes(string format, bool saveAs)
    {
        await using var app = new AppTestHarness();
        var original = Format(PageRemovalTests.CreatePdf(), format);
        var source = await OpenAsync(app, original);
        await DeleteAsync(app, 1);
        var target = saveAs ? app.PathFor("new.pdf") : source;
        Assert.True(await app.SaveToAsync(target));
        var saved = File.ReadAllBytes(target);
        Clean(saved, "GONE_", format == "encrypted" ? "" : null);
        Assert.Single(app.Model.Pages);
        Assert.Contains("KEEP_PAGE", await Document(app).GetPageTextAsync(0));
        if (saveAs) Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public async Task Password_protected_save_can_be_opened_with_both_passwords()
    {
        await using var app = new AppTestHarness();
        var original = PdfSecurity.Protect(PageRemovalTests.CreatePdf(false), new PdfProtection("reader", "owner", PdfPermissions.All));
        app.Dialogs.Answer("PromptPassword", "reader");
        app.Dialogs.Answer("ConfirmPassword", "reader", "reader");
        var source = await OpenAsync(app, original);
        await DeleteAsync(app, 1);
        Assert.True(await app.SaveToAsync(source));
        var bytes = File.ReadAllBytes(source);
        Clean(bytes, Gone, "reader");
        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => app.Engine.OpenAsync(source));
        await using var owner = await app.Engine.OpenAsync(source, "owner");
        Assert.Equal(1, owner.PageCount);
    }

    [Fact]
    public async Task Late_save_cancellation_reopens_dirty_document_and_retry_rewrites()
    {
        await using var app = new AppTestHarness();
        var original = PageRemovalTests.CreatePdf(false);
        var source = await OpenAsync(app, original);
        await DeleteAsync(app, 1);
        var changed = false;
        app.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsReopeningDocument) && app.Model.IsReopeningDocument && !changed)
            {
                changed = true;
                File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(source).AddMinutes(1));
            }
        };
        app.Dialogs.Answer("AskExternalFileSave", ExternalFileSaveChoice.Cancel);
        Assert.False(await app.SaveToAsync(source));
        Assert.True(changed);
        Assert.True(app.Model.IsDirty);
        Assert.Single(app.Model.Pages);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-saving"));
        app.Dialogs.Answer("AskExternalFileSave", ExternalFileSaveChoice.Overwrite);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Gone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undo_and_redo_page_deletion(bool redo)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, PageRemovalTests.CreatePdf(false));
        await DeleteAsync(app, 1);
        app.Model.UndoCommand.Execute(null);
        await IdleAsync(app);
        Assert.Equal(2, app.Model.Pages.Count);
        if (redo)
        {
            app.Model.RedoCommand.Execute(null);
            await IdleAsync(app);
        }
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(redo ? 1 : 2, app.Model.Pages.Count);
        if (redo) Clean(File.ReadAllBytes(source), Gone);
        else Assert.Contains(Gone, await Document(app).GetPageTextAsync(1));
    }

    [Fact]
    public async Task Save_twice_then_rotate_stays_incremental()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, PageRemovalTests.CreatePdf(false));
        await DeleteAsync(app, 1);
        Assert.True(await app.SaveToAsync(source));
        var first = File.ReadAllBytes(source);
        Clean(first, Gone);
        await app.Model.SaveCommand.ExecuteAsync(null);
        Assert.Equal(first, File.ReadAllBytes(source));
        await app.RotateAsync();
        Assert.True(await app.SaveToAsync(source));
        Assert.True(File.ReadAllBytes(source).AsSpan().StartsWith(first));
    }

    [Fact]
    public async Task Cut_and_save()
    {
        await using var app = new AppTestHarness();
        using var clipboard = new PageClipboard(new AppPageClipboardTests.MemoryClipboard(), app.PathFor("clipboard"));
        app.Model.PageClipboard = clipboard;
        var source = await OpenAsync(app, PageRemovalTests.CreatePdf(false));
        Assert.True(await app.Model.CopyPagesAsync([1], cut: true));
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Gone);
    }

    [Fact]
    public async Task Insert_then_delete_foreign_page()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, ThaiTextSearchTests.BuildPdf(["BT /F 12 Tf 30 50 Td (Original) Tj ET"]));
        var extra = app.PathFor("extra.pdf");
        File.WriteAllBytes(extra, PageRemovalTests.CreatePdf(false));
        app.Dialogs.Answer("PickPdfFile", extra);
        await app.Model.InsertPagesFromFileAsync(1);
        await DeleteAsync(app, 1, 2);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Gone);
        Assert.DoesNotContain("KEEP_PAGE", PageRemovalTests.RawText(File.ReadAllBytes(source)));
    }

    [Fact]
    public async Task Delete_then_apply_text_undo_redo_and_save()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, EditableSource());
        await DeleteAsync(app, 1);
        await ReplaceTextAsync(app);
        app.Model.UndoCommand.Execute(null);
        await IdleAsync(app);
        app.Model.RedoCommand.Execute(null);
        await IdleAsync(app);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Gone);
        Assert.Contains("REPLACED", await Document(app).GetPageTextAsync(0));
    }

    // Use the real line hit-test, editor and ApplyNow command.
    private static async Task ReplaceTextAsync(AppTestHarness app)
    {
        app.Model.IsActiveTab = true;
        app.Dialogs.Answer("Confirm", true, true);
        app.Model.CurrentTool = AnnotationTool.EditText;
        await (Task)Invoke(app, "BeginTextEditAsync", app.Model.Pages[0], new NormalizedPoint(.20, .5))!;
        var edit = Assert.IsType<TextEditViewModel>(app.Model.ActiveTextEdit);
        edit.Text = "REPLACED";
        await (Task)Invoke(app, "ApplyTextEditsNowAsync")!;
        Assert.True(app.Dialogs.Named("ShowError").Length == 0,
            string.Join("\n", app.Dialogs.Named("ShowError").Select(c => c.Arguments[1]?.ToString())));
    }

    private static byte[] EditableSource()
    {
        var doc = CosDocument.Load(PageRemovalTests.CreatePdf(false));
        var font = (CosDictionary)doc.GetObject(new CosObjectId(9, 0))!;
        font["FirstChar"] = new CosInteger(32);
        font["LastChar"] = new CosInteger(126);
        font["Widths"] = new CosArray(Enumerable.Range(32, 95).Select(_ => new CosInteger(600)));
        // The editable line does not share the image resources of the page-removal fixture.
        foreach (var page in doc.GetPages())
        {
            var contents = (CosArray)page.Dictionary["Contents"]!;
            page.Dictionary["Contents"] = contents[1];
        }
        return CosCompactWriter.Write(doc);
    }

    [Theory]
    [InlineData("table")]
    [InlineData("object-stream")]
    [InlineData("encrypted")]
    public async Task Edit_existing_text_removes_old_bytes(string format)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, Format(EditableSource(), format));
        await ReplaceTextAsync(app);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), "KEEP_PAGE", format == "encrypted" ? "" : null);
    }

    private static byte[] WithComment()
    {
        var doc = CosDocument.Load(PageRemovalTests.CreatePdf(false));
        var page = doc.GetPages()[0];
        var comment = doc.AddObject(new CosDictionary().Set("Type", new CosName("Annot"))
            .Set("Subtype", new CosName("Text")).Set("Rect", CosArray.FromNumbers(50, 50, 65, 65))
            .Set("Contents", CosString.FromText(Comment)).Set("RC", CosString.FromText(Comment)).Set("P", new CosReference(page.Id)));
        page.Dictionary["Annots"] = new CosArray([comment]);
        return CosCompactWriter.Write(doc);
    }

    private static async Task<CommentViewModel> LoadCommentAsync(AppTestHarness app)
    {
        await WaitForCommentsAsync(app, 1);
        return Assert.Single(app.Model.Comments);
    }

    private static async Task WaitForCommentsAsync(AppTestHarness app, int count)
    {
        // Opening already starts a comment load. Starting another races that load
        // in the headless test harness, which does not have a WPF dispatcher.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (app.Model.Comments.Count < count) await Task.Delay(10, timeout.Token);
        Assert.Equal(count, app.Model.Comments.Count);
    }

    [Theory]
    [InlineData("table", false)]
    [InlineData("table", true)]
    [InlineData("object-stream", false)]
    [InlineData("object-stream", true)]
    [InlineData("encrypted", false)]
    [InlineData("encrypted", true)]
    public async Task Comment_edit_or_delete_removes_old_bytes(string format, bool edit)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, Format(WithComment(), format));
        var comment = await LoadCommentAsync(app);
        if (edit)
        {
            comment.EditText = "NEW_COMMENT";
            await app.Model.SaveCommentAsync(comment);
        }
        else await app.Model.DeleteCommentAsync(comment);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Comment, format == "encrypted" ? "" : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undo_comment_change_restores_text(bool edit)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, IllustratorTests.Source(WithComment()));
        var comment = await LoadCommentAsync(app);
        if (edit) { comment.EditText = "NEW_COMMENT"; await app.Model.SaveCommentAsync(comment); }
        else await app.Model.DeleteCommentAsync(comment);
        // The headless harness has no dispatcher. Wait for the complete refresh before reading the list.
        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HasComments)) refreshed.TrySetResult();
        };
        app.Model.UndoCommand.Execute(null);
        await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Contains(app.Model.Comments, c => c.Annotation.Contents == Comment);
        Assert.True(await app.SaveToAsync(source));
        Assert.Contains(Comment, PageRemovalTests.RawText(File.ReadAllBytes(source)));
        IllustratorTests.Preserved(File.ReadAllBytes(source));
    }

    [Fact]
    public async Task Deleted_comment_referenced_by_reply_has_no_remaining_appearance()
    {
        await using var app = new AppTestHarness();
        var doc = CosDocument.Load(WithComment());
        var page = doc.GetPages()[0];
        var annots = (CosArray)doc.Resolve(page.Dictionary["Annots"])!;
        var note = (CosDictionary)doc.Resolve(annots[0])!;
        var appearance = doc.AddObject(new CosStream(new CosDictionary().Set("Type", new CosName("XObject"))
            .Set("Subtype", new CosName("Form")).Set("BBox", CosArray.FromNumbers(0, 0, 15, 15)),
            "% PRIVATE_COMMENT_321"u8.ToArray()));
        note["AP"] = new CosDictionary().Set("N", appearance);
        annots.Items.Add(doc.AddObject(new CosDictionary().Set("Type", new CosName("Annot")).Set("Subtype", new CosName("Text"))
            .Set("Rect", CosArray.FromNumbers(70, 50, 85, 65)).Set("P", new CosReference(page.Id))
            .Set("IRT", annots[0]).Set("Contents", CosString.FromText("REPLY"))));
        var source = await OpenAsync(app, CosCompactWriter.Write(doc));
        await WaitForCommentsAsync(app, 2);
        await app.Model.DeleteCommentAsync(Assert.Single(app.Model.Comments, c => c.EditText == Comment));
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Comment);
        Assert.Contains("REPLY", PageRemovalTests.RawText(File.ReadAllBytes(source)));
    }

    [Theory]
    [InlineData("page", "sign")]
    [InlineData("page", "redact")]
    [InlineData("comment", "sign")]
    [InlineData("comment", "redact")]
    public async Task Transformation_receives_clean_input(string removal, string operation)
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, WithComment());
        if (removal == "page") await DeleteAsync(app, 1);
        else await app.Model.DeleteCommentAsync(await LoadCommentAsync(app));
        var marker = removal == "page" ? Gone : Comment;
        var output = app.PathFor("result.pdf");
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Page removal", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var result = await (Task<string?>)Invoke(app, "TransformToFileAsync", output, "Saving",
            (Func<IPdfDocument, byte[], CancellationToken, Task<byte[]?>>)(async (_, bytes, _) =>
            {
                Clean(bytes, marker);
                return operation == "sign"
                    ? await PdfSigner.SignAsync(bytes, new PdfSignRequest(cert), CancellationToken.None)
                    : (await PdfRedactor.RedactAsync(bytes, [new PdfRedactionArea(0, new(.7, .7, .1, .1))], app.Engine)).Output;
            }), operation == "redact")!;
        Assert.Equal(output, result);
        var saved = File.ReadAllBytes(output);
        Assert.DoesNotContain(marker, PageRemovalTests.RawText(saved));
        if (operation == "sign") Assert.True(Assert.Single(PdfSignatureVerifier.Verify(saved, new(CheckRevocation: false))).IsIntact);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signed_source_retains_signature_and_uses_trimmed_update(bool transform)
    {
        await using var app = new AppTestHarness();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Page removal", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var signed = await PdfSigner.SignAsync(PageRemovalTests.CreatePdf(false), new PdfSignRequest(cert));
        var source = await OpenAsync(app, signed);
        await DeleteAsync(app, 1);
        var document = Document(app);
        await document.RenderPageAsync(0, 100, 100);
        var untrimmed = await document.SaveToBytesAsync();
        var expected = PdfFiles.TrimIncrementalSave(signed, untrimmed);
        Assert.True(expected.Length < untrimmed.Length);
        var target = app.PathFor("saved.pdf");
        if (transform) Assert.Equal(target, await app.TransformToAsync(target));
        else Assert.True(await app.SaveToAsync(target));
        var saved = File.ReadAllBytes(target);
        Assert.Equal(expected.Length, saved.Length);
        Assert.Equal(expected, saved);
        Assert.True(saved.AsSpan().StartsWith(signed));
        Assert.True(Assert.Single(PdfSignatureVerifier.Verify(saved, new(CheckRevocation: false))).IsIntact);
    }

    private static byte[] SharedRemovedResource(bool uncertain = false, byte[]? source = null)
    {
        var doc = CosDocument.Load(source ?? PageRemovalTests.CreatePdf(false));
        var pages = doc.GetPages();
        var resources = (CosDictionary)doc.Resolve(pages[0].Resources)!;
        var images = (CosDictionary)doc.Resolve(resources["XObject"])!;
        images["Gone"] = doc.AddObject(new CosStream(new CosDictionary()
            .Set("Type", new CosName("XObject")).Set("Subtype", new CosName("Form"))
            .Set("BBox", CosArray.FromNumbers(0, 0, 100, 100)).Set("Resources", resources.Clone()),
            "BT /F 8 Tf 5 50 Td (GONE_CONTENT) Tj ET"u8.ToArray()));
        // The form has its own font scope, without a circular XObject reference.
        var form = (CosStream)doc.Resolve(images["Gone"])!;
        ((CosDictionary)form.Dictionary["Resources"]!)["XObject"] = null;
        var content = (CosArray)pages[1].Dictionary["Contents"]!;
        content.Items.Add(doc.AddObject(new CosStream(new(), "/Gone Do"u8.ToArray())));
        if (uncertain)
            ((CosArray)pages[0].Dictionary["Contents"]!).Items.Add(doc.AddObject(new CosStream(new(), "Q"u8.ToArray())));
        return CosCompactWriter.Write(doc);
    }

    [Theory]
    [InlineData("clean-copy")]
    [InlineData("before-save")]
    [InlineData("after-save")]
    [InlineData("reopened")]
    [InlineData("split")]
    public async Task Step5_Signed_extract_removes_old_page_and_signature(string operation)
    {
        await using var app = new AppTestHarness();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Page removal", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var appearance = new PdfSignatureAppearance(0, new(.1, .1, .3, .2), new PdfImage(1, 1, [0, 0, 0, 255]));
        var signed = await PdfSigner.SignAsync(IllustratorTests.Source(SharedRemovedResource()), new PdfSignRequest(cert, appearance));
        var source = await OpenAsync(app, signed);
        if (operation == "clean-copy")
        {
            var copy = app.PathFor("unsigned.pdf");
            app.Dialogs.Answer("PickSavePdfFile", copy);
            await app.Model.ExtractPagesAsync([0, 1]);
            var unsigned = File.ReadAllBytes(copy);
            Assert.False(PdfPageRemoval.HasSignatures(unsigned));
            Clean(unsigned, "AI_SECRET_");
            Assert.Equal(signed, File.ReadAllBytes(source));
            return;
        }
        await DeleteAsync(app, 1);
        if (operation is "after-save" or "reopened")
        {
            Assert.True(await app.SaveToAsync(source));
            var saved = File.ReadAllBytes(source);
            Assert.True(saved.AsSpan().StartsWith(signed));
            Assert.True(PdfPageRemoval.HasSignatures(saved));
            Assert.True(Assert.Single(PdfSignatureVerifier.Verify(saved, new(CheckRevocation: false))).IsIntact);
            if (operation == "reopened") Assert.True(await app.OpenAsync(source));
        }

        var target = app.PathFor(operation == "split" ? "source (part 1).pdf" : "extracted.pdf");
        if (operation == "split")
        {
            app.Dialogs.Answer("AskSplit", new SplitPlan(app.Folder, new IReadOnlyList<int>[] { new[] { 0 } }));
            await app.Model.SplitCommand.ExecuteAsync(null);
        }
        else
        {
            app.Dialogs.Answer("PickSavePdfFile", target);
            await app.Model.ExtractPagesAsync([0]);
        }
        Assert.Empty(app.Dialogs.Named("ShowError"));
        var output = File.ReadAllBytes(target);
        Clean(output, Gone);
        Assert.DoesNotContain("AI_SECRET_", PageRemovalTests.RawText(output));
        Assert.False(PdfPageRemoval.HasSignatures(output));
        await using var extracted = await app.Engine.OpenAsync(target);
        Assert.Equal(1, extracted.PageCount);
        Assert.Contains("KEEP_PAGE", await extracted.GetPageTextAsync(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Illustrator_apply_fields_tracks_artwork_across_undo(bool undo)
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, IllustratorTests.Source(FormSource("previous")));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        app.Dialogs.Answer("AskFormField", new FormFieldAnswer("Renamed", null, false));
        await (Task)Invoke(app, "EditFieldAtAsync", app.Model.Pages[0],
            new NormalizedPoint(field.Bounds.X + field.Bounds.Width / 2, field.Bounds.Y + field.Bounds.Height / 2))!;
        Assert.Single(app.Model.Pages[0].ChangedFields);
        app.Model.CurrentTool = AnnotationTool.FieldText;
        app.Dialogs.Answer("AskFormField", new FormFieldAnswer("Added", null, false));
        Invoke(app, "EndFieldGesture", app.Model.Pages[1], new NormalizedPoint(.1, .5), new NormalizedPoint(.5, .7), false);
        Assert.True(app.Model.HasNewFields);
        await (Task)Invoke(app, "ApplyNewFieldsAsync")!;
        Assert.Contains(await Document(app).GetFormFieldsAsync(0), f => f.Name == "Renamed");
        if (undo)
        {
            app.Model.UndoCommand.Execute(null);
            await IdleAsync(app);
        }
        var output = app.PathFor("fields.pdf");
        Assert.True(await app.SaveToAsync(output));
        if (undo) IllustratorTests.Preserved(File.ReadAllBytes(output));
        else Clean(File.ReadAllBytes(output), "AI_SECRET_");
    }

    [Theory]
    [InlineData("extract-all")]
    [InlineData("extract-part")]
    [InlineData("split")]
    public async Task Illustrator_extraction_skips_resource_warning(string operation)
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, IllustratorTests.Source(SharedRemovedResource(uncertain: true)));
        if (operation == "split")
        {
            app.Dialogs.Answer("AskSplit", new SplitPlan(app.Folder, new IReadOnlyList<int>[] { new[] { 0 }, new[] { 1 } }));
            await app.Model.SplitCommand.ExecuteAsync(null);
            foreach (var part in new[] { 1, 2 })
                Clean(File.ReadAllBytes(app.PathFor($"source (part {part}).pdf")), "AI_SECRET_");
        }
        else
        {
            var target = app.PathFor("copy.pdf");
            app.Dialogs.Answer("PickSavePdfFile", target);
            await app.Model.ExtractPagesAsync(operation == "extract-all" ? [0, 1] : [0]);
            Clean(File.ReadAllBytes(target), "AI_SECRET_");
        }
        Assert.Empty(app.Dialogs.Named("Confirm"));
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public async Task Step5_Unsigned_extract_without_removals_keeps_direct_path()
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, PageRemovalTests.CreatePdf(false));
        var document = Document(app);
        var revision = typeof(PdfiumDocument).GetField("_revision", Private)!;
        var before = (int)revision.GetValue(document)!;
        var ordinary = await document.ExtractPagesToBytesAsync([0]);
        Assert.Same(ordinary, PdfPageRemoval.StripIllustrator(ordinary));
        var target = app.PathFor("extracted.pdf");
        app.Dialogs.Answer("PickSavePdfFile", target);
        await app.Model.ExtractPagesAsync([0]);
        Assert.Equal(before, (int)revision.GetValue(document)!);
        Assert.Empty(app.Dialogs.Named("ShowError"));
        await using var extracted = await app.Engine.OpenAsync(target);
        Assert.Equal(1, extracted.PageCount);
    }

    [Theory]
    [InlineData("save")]
    [InlineData("save-as")]
    [InlineData("transform")]
    [InlineData("extract")]
    [InlineData("split")]
    [InlineData("pdfa")]
    public async Task Step5_Unverified_resources_cancel_without_writing(string operation)
    {
        await using var app = new AppTestHarness();
        var original = SharedRemovedResource(uncertain: true);
        var source = await OpenAsync(app, original);
        app.Dialogs.Answer("Confirm", true);
        await app.Model.DeletePagesAsync([1]);
        app.Dialogs.Answer("Confirm", false);
        var target = app.PathFor(operation == "split" ? "source (part 1).pdf" : "result.pdf");
        switch (operation)
        {
            case "save": Assert.False(await app.SaveToAsync(source)); break;
            case "save-as": Assert.False(await app.SaveToAsync(target)); break;
            case "transform": Assert.Null(await app.TransformToAsync(target)); break;
            case "extract":
                app.Dialogs.Answer("PickSavePdfFile", target);
                await app.Model.ExtractPagesAsync([0]);
                break;
            case "split":
                app.Dialogs.Answer("AskSplit", new SplitPlan(app.Folder, new IReadOnlyList<int>[] { new[] { 0 } }));
                await app.Model.SplitCommand.ExecuteAsync(null);
                break;
            case "pdfa":
                app.Dialogs.Answer("PickSavePdfFile", target);
                await (Task)Invoke(app, "SaveAsPdfAAsync")!;
                break;
        }
        Assert.Equal(2, app.Dialogs.Named("Confirm").Length);
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.False(File.Exists(target));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.True(app.Model.IsDirty);
        Assert.True(app.Model.UndoCommand.CanExecute(null));
        Assert.True((bool)typeof(MainViewModel).GetField("_contentRemoved", Private)!.GetValue(app.Model)!);
        app.Dialogs.Answer("Confirm", true);
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(3, app.Dialogs.Named("Confirm").Length);
        Assert.Contains(Gone, PageRemovalTests.RawText(File.ReadAllBytes(source)));
    }

    [Fact]
    public async Task Step5_Unverified_recovery_flags_possible_residual_content_without_question()
    {
        using var recoveryLock = RecoveryFolderLock.Enter();
        await using var app = new AppTestHarness();
        var previous = RecoveryStore.Folder;
        RecoveryStore.Folder = app.PathFor("recovery");
        try
        {
            await OpenAsync(app, SharedRemovedResource(uncertain: true));
            app.Dialogs.Answer("Confirm", true);
            await app.Model.DeletePagesAsync([1]);
            await app.Model.WriteRecoveryAsync();
            var entry = JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(Assert.Single(Directory.GetFiles(RecoveryStore.Folder, "*.json"))))!;
            Assert.True(entry.ContentMayRemain);
            Assert.Single(app.Dialogs.Named("Confirm"));
            Assert.Empty(app.Dialogs.Named("ShowError"));
            Assert.True(app.Model.UndoCommand.CanExecute(null));
            Assert.Equal(1, PdfPageRemoval.CountRevisions(File.ReadAllBytes(entry.PdfPath)));
        }
        finally { RecoveryStore.DeleteWritten(); RecoveryStore.Folder = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Step5_Unverified_resources_cancel_preserves_pending_fields_and_comment_undo(bool transform)
    {
        await using var app = new AppTestHarness();
        var doc = CosDocument.Load(SharedRemovedResource(uncertain: true, FormSource(Value)));
        var page = doc.GetPages()[0];
        var comment = doc.AddObject(new CosDictionary().Set("Type", new CosName("Annot"))
            .Set("Subtype", new CosName("Text")).Set("Rect", CosArray.FromNumbers(50, 50, 65, 65))
            .Set("Contents", CosString.FromText(Comment)).Set("P", new CosReference(page.Id)));
        ((CosArray)doc.Resolve(page.Dictionary["Annots"])!).Items.Add(comment);
        var original = CosCompactWriter.Write(doc);
        var source = await OpenAsync(app, original);
        await app.Model.DeleteCommentAsync(await LoadCommentAsync(app));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = "NEW";
        var target = app.PathFor("transformed.pdf");
        app.Dialogs.Answer("Confirm", false);
        if (transform) Assert.Null(await app.TransformToAsync(target));
        else Assert.False(await app.SaveToAsync(source));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.False(File.Exists(target));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Single(app.Dialogs.Named("Confirm"));
        Assert.True(app.Model.IsDirty);
        Assert.True(app.Model.UndoCommand.CanExecute(null));
        app.Model.UndoCommand.Execute(null);
        await WaitForCommentsAsync(app, 1);
        Assert.Equal(Comment, Assert.Single(app.Model.Comments).EditText);
        app.Dialogs.Answer("Confirm", true);
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal("NEW", Assert.Single(await Document(app).GetFormFieldsAsync(0)).Value);
    }

    [Fact]
    public async Task Step5_Unverified_pdfa_save_first_cancel_does_not_save_signed_source()
    {
        await using var app = new AppTestHarness();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Page removal", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var original = await PdfSigner.SignAsync(SharedRemovedResource(uncertain: true, FormSource(Value)), new PdfSignRequest(cert));
        var source = await OpenAsync(app, original);
        var field = (await Document(app).GetFormFieldsAsync(0)).Single(f => f.Name == "TextField");
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = "NEW";
        app.Dialogs.Answer("AskYesNo", true);
        // Accept the ordinary signed-file warning, decline the resource warning.
        app.Dialogs.Answer("Confirm", (Func<object?[], object?>)(args =>
            !((string)args[0]!).StartsWith("Some pages could not be checked", StringComparison.Ordinal)),
            (Func<object?[], object?>)(args => !((string)args[0]!).StartsWith("Some pages could not be checked", StringComparison.Ordinal)));
        var target = app.PathFor("archive.pdf");
        app.Dialogs.Answer("PickSavePdfFile", target);
        await (Task)Invoke(app, "SaveAsPdfAAsync")!;
        Assert.Contains(app.Dialogs.Named("Confirm"), call => ((string)call.Arguments[0]!).StartsWith("Some pages could not be checked", StringComparison.Ordinal));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.False(File.Exists(target));
        Assert.True(app.Model.IsDirty);
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Step5_Split_checks_all_parts_and_asks_only_once(bool accept)
    {
        await using var app = new AppTestHarness();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Page removal", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var original = await PdfSigner.SignAsync(SharedRemovedResource(uncertain: true), new PdfSignRequest(cert));
        var source = await OpenAsync(app, original);
        // The first part has provable resources, the second and third do not.
        app.Dialogs.Answer("AskSplit", new SplitPlan(app.Folder, new IReadOnlyList<int>[] { new[] { 1 }, new[] { 0 }, new[] { 0 } }));
        app.Dialogs.Answer("Confirm", accept);
        await app.Model.SplitCommand.ExecuteAsync(null);
        Assert.Single(app.Dialogs.Named("Confirm"));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Equal(original, File.ReadAllBytes(source));
        for (var part = 1; part <= 3; part++)
        {
            var path = app.PathFor($"source (part {part}).pdf");
            Assert.Equal(accept, File.Exists(path));
            if (accept)
            {
                Assert.Equal(1, PdfPageRemoval.CountRevisions(File.ReadAllBytes(path)));
                await using var opened = await app.Engine.OpenAsync(path);
                Assert.Equal(1, opened.PageCount);
            }
        }
    }

    [Fact]
    public async Task Step5_Signing_cancel_stops_before_the_signer_receives_input()
    {
        await using var app = new AppTestHarness();
        var original = SharedRemovedResource(uncertain: true);
        var source = await OpenAsync(app, original);
        app.Dialogs.Answer("Confirm", true);
        await app.Model.DeletePagesAsync([1]);
        app.Dialogs.Answer("Confirm", false);
        var target = app.PathFor("signed.pdf");
        var signerCalled = false;
        var result = await (Task<string?>)Invoke(app, "TransformToFileAsync", target, "Signing",
            (Func<IPdfDocument, byte[], CancellationToken, Task<byte[]?>>)((_, _, _) =>
            {
                signerCalled = true;
                return Task.FromResult<byte[]?>(null);
            }), false)!;
        Assert.Null(result);
        Assert.False(signerCalled);
        Assert.False(File.Exists(target));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Equal(2, app.Dialogs.Named("Confirm").Length);
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.True(app.Model.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Extract_excludes_hidden_comment_and_preserves_undo()
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, WithComment());
        await app.Model.DeleteCommentAsync(await LoadCommentAsync(app));
        var target = app.PathFor("extracted.pdf");
        app.Dialogs.Answer("PickSavePdfFile", target);
        await app.Model.ExtractPagesAsync([0]);
        Clean(File.ReadAllBytes(target), Comment);
        app.Model.UndoCommand.Execute(null);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (app.Model.Comments.Count == 0) await Task.Delay(10, timeout.Token);
        Assert.Equal(Comment, Assert.Single(app.Model.Comments).EditText);
    }

    [Fact]
    public async Task Split_prepares_the_edited_source_only_once()
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, ThaiTextSearchTests.BuildPdf([
            "BT /F 18 Tf 30 100 Td (FIRST_PART) Tj ET",
            "BT /F 18 Tf 30 100 Td (GONE_CONTENT) Tj ET",
            "BT /F 18 Tf 30 100 Td (SECOND_PART) Tj ET",
            "BT /F 18 Tf 30 100 Td (THIRD_PART) Tj ET"]));
        await DeleteAsync(app, 1);
        var document = Document(app);
        // Each SaveToBytesAsync increments the native document revision. Extracting
        // from the prepared private copy never increments the open document's revision.
        var revision = typeof(PdfiumDocument).GetField("_revision", Private)!;
        var before = (int)revision.GetValue(document)!;
        app.Dialogs.Answer("AskSplit", new SplitPlan(app.Folder, new IReadOnlyList<int>[] { new[] { 0 }, new[] { 1 }, new[] { 2 } }));
        await app.Model.SplitCommand.ExecuteAsync(null);
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Equal(before + 1, (int)revision.GetValue(document)!);
        var markers = new[] { "FIRST_PART", "SECOND_PART", "THIRD_PART" };
        for (var i = 0; i < markers.Length; i++)
        {
            var path = app.PathFor($"source (part {i + 1}).pdf");
            Clean(File.ReadAllBytes(path), Gone);
            await using var part = await app.Engine.OpenAsync(path);
            Assert.Equal(1, part.PageCount);
            Assert.Contains(markers[i], await part.GetPageTextAsync(0));
        }
        Assert.Equal(3, app.Model.Pages.Count);
        Assert.True(app.Model.IsDirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recovery_copy_is_clean_and_undo_survives(bool comment)
    {
        using var recoveryLock = RecoveryFolderLock.Enter();
        await using var app = new AppTestHarness();
        var previous = RecoveryStore.Folder;
        RecoveryStore.Folder = app.PathFor("recovery");
        try
        {
            await OpenAsync(app, IllustratorTests.Source(WithComment()));
            if (comment) await app.Model.DeleteCommentAsync(await LoadCommentAsync(app));
            else await DeleteAsync(app, 1);
            await app.Model.WriteRecoveryAsync();
            var entry = JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(Assert.Single(Directory.GetFiles(RecoveryStore.Folder, "*.json"))))!;
            Assert.False(entry.ContentMayRemain);
            Clean(File.ReadAllBytes(entry.PdfPath), comment ? Comment : Gone);
            if (!comment)
            {
                IllustratorTests.Check(File.ReadAllBytes(entry.PdfPath));
                var restored = RecoveryStore.Restore(entry);
                await using var recovered = new AppTestHarness();
                Assert.True(await recovered.OpenAsync(restored));
                Assert.True(await recovered.SaveToAsync(restored));
                IllustratorTests.Check(File.ReadAllBytes(restored));
            }
            app.Model.UndoCommand.Execute(null);
            await IdleAsync(app);
            if (!comment) Assert.Equal(2, app.Model.Pages.Count);
        }
        finally { RecoveryStore.DeleteWritten(); RecoveryStore.Folder = previous; }
    }

    [Fact]
    public async Task Recovery_verification_failure_preserves_copy_and_sets_restore_flag()
    {
        using var recoveryLock = RecoveryFolderLock.Enter();
        await using var app = new AppTestHarness();
        var previous = RecoveryStore.Folder;
        RecoveryStore.Folder = app.PathFor("recovery");
        var engine = typeof(MainViewModel).GetField("_engine", Private)!;
        try
        {
            var original = IllustratorTests.Source();
            var source = await OpenAsync(app, original);
            await DeleteAsync(app, 1);
            var proxy = DispatchProxy.Create<IPdfEngine, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) => method.Invoke(app.Engine, args);
            engine.SetValue(app.Model, proxy);
            await app.Model.WriteRecoveryAsync();
            engine.SetValue(app.Model, app.Engine);
            var entry = JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(Assert.Single(Directory.GetFiles(RecoveryStore.Folder, "*.json"))))!;
            Assert.True(entry.ContentMayRemain);
            Assert.True(entry.StripIllustrator);
            Assert.Contains("AI_SECRET_", PageRemovalTests.RawText(File.ReadAllBytes(entry.PdfPath)));
            var restored = RecoveryStore.Restore(entry);
            Assert.Contains(Gone, PageRemovalTests.RawText(File.ReadAllBytes(restored)));
            Assert.Equal(original, File.ReadAllBytes(source));
            await using var recovered = new AppTestHarness();
            Assert.True(await recovered.OpenAsync(restored));
            Assert.True(recovered.Model.IsDirty);
            Assert.True(await recovered.SaveToAsync(restored));
            IllustratorTests.Check(File.ReadAllBytes(restored));
            await using var copy = await app.Engine.OpenAsync(restored);
            Assert.Equal(1, copy.PageCount);
            Assert.True(app.Model.IsDirty);
            var oldJson = JsonSerializer.Serialize(new { entry.Id, entry.OriginalPath, entry.Name, entry.SavedAt });
            Assert.False(JsonSerializer.Deserialize<RecoveryEntry>(oldJson)!.ContentMayRemain);
        }
        finally
        {
            engine.SetValue(app.Model, app.Engine);
            RecoveryStore.DeleteWritten();
            RecoveryStore.Folder = previous;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recovery_pending_edit_failure_keeps_native_copy(bool removePage)
    {
        using var recoveryLock = RecoveryFolderLock.Enter();
        await using var app = new AppTestHarness();
        var previous = RecoveryStore.Folder;
        RecoveryStore.Folder = app.PathFor("recovery");
        var engine = typeof(MainViewModel).GetField("_engine", Private)!;
        var attempted = false;
        try
        {
            var original = FormSource("");
            var source = await OpenAsync(app, original);
            if (removePage) await DeleteAsync(app, 1);
            var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
            new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = "PENDING";
            var proxy = DispatchProxy.Create<IPdfEngine, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) =>
                method.Name == nameof(IPdfEngine.OpenAsync)
                    ? BreakCopyAsync((Task<IPdfDocument>)method.Invoke(app.Engine, args)!)
                    : method.Invoke(app.Engine, args);
            engine.SetValue(app.Model, proxy);
            await app.Model.WriteRecoveryAsync();
            engine.SetValue(app.Model, app.Engine);

            Assert.True(attempted);
            var entry = JsonSerializer.Deserialize<RecoveryEntry>(
                File.ReadAllText(Assert.Single(Directory.GetFiles(RecoveryStore.Folder, "*.json"))))!;
            Assert.Equal(removePage, entry.ContentMayRemain);
            var bytes = File.ReadAllBytes(entry.PdfPath);
            Assert.Contains(Gone, PageRemovalTests.RawText(bytes));
            await using (var recovered = await app.Engine.OpenAsync(entry.PdfPath))
            {
                Assert.Equal(removePage ? 1 : 2, recovered.PageCount);
                Assert.Equal("", Assert.Single(await recovered.GetFormFieldsAsync(0)).Value);
            }
            Assert.Equal(original, File.ReadAllBytes(source));
            Assert.True(app.Model.IsDirty);
            Assert.Empty(Directory.GetFiles(RecoveryStore.Folder, "*.tmp*"));
            await app.Model.WriteRecoveryAsync();
            var retried = JsonSerializer.Deserialize<RecoveryEntry>(
                File.ReadAllText(Assert.Single(Directory.GetFiles(RecoveryStore.Folder, "*.json"))))!;
            Assert.False(retried.ContentMayRemain);
            await using var completed = await app.Engine.OpenAsync(retried.PdfPath);
            Assert.Equal("PENDING", Assert.Single(await completed.GetFormFieldsAsync(0)).Value);
        }
        finally
        {
            engine.SetValue(app.Model, app.Engine);
            RecoveryStore.DeleteWritten();
            RecoveryStore.Folder = previous;
        }

        async Task<IPdfDocument> BreakCopyAsync(Task<IPdfDocument> opening)
        {
            var document = await opening;
            var copy = DispatchProxy.Create<IPdfDocument, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)copy).Handle = (method, args) =>
            {
                if (method.Name != nameof(IPdfDocument.ApplyFormEditsAsync)) return method.Invoke(document, args);
                attempted = true;
                return Task.FromException(new PdfException("Pending recovery edit failed."));
            };
            return copy;
        }
    }

    [Fact]
    public async Task Rewriting_etax_style_pdf_keeps_xml_metadata_and_output_profile()
    {
        await using var app = new AppTestHarness();
        var fixture = CosDocument.Load(PageRemovalTests.CreatePdf());
        var attachment = (CosStream)fixture.GetObject(new CosObjectId(32, 0))!;
        var fileSpec = (CosDictionary)fixture.GetObject(new CosObjectId(26, 0))!;
        fileSpec["F"] = CosString.FromText("invoice.xml");
        var xml = "<Invoice><Number>2026-001</Number><Total>125.00</Total></Invoice>"u8.ToArray();
        var update = new CosIncrementalUpdate(fixture);
        update.Replace(new CosObjectId(32, 0), new CosStream(attachment.Dictionary, xml));
        var original = CosCompactWriter.Write(CosDocument.Load(update.Build().Bytes));
        var source = await OpenAsync(app, original);
        await DeleteAsync(app, 1);
        Assert.True(await app.SaveToAsync(source));
        var saved = File.ReadAllBytes(source);
        Clean(saved, Gone);
        var before = Features(CosDocument.Load(original));
        var after = Features(CosDocument.Load(saved));
        Assert.Equal(xml, after.Xml);
        Assert.Equal(before.Metadata, after.Metadata);
        Assert.Equal(before.Profile, after.Profile);
        Assert.Equal(before.OutputCondition, after.OutputCondition);

        static (byte[] Xml, byte[] Metadata, byte[] Profile, string OutputCondition) Features(CosDocument doc)
        {
            var af = (CosArray)doc.Resolve(doc.Catalog["AF"])!;
            var spec = (CosDictionary)doc.Resolve(af[0])!;
            var ef = (CosDictionary)doc.Resolve(spec["EF"])!;
            var xml = (CosStream)doc.Resolve(ef["F"])!;
            var metadata = (CosStream)doc.Resolve(doc.Catalog["Metadata"])!;
            var output = (CosArray)doc.Resolve(doc.Catalog["OutputIntents"])!;
            var intent = (CosDictionary)doc.Resolve(output[0])!;
            var profile = (CosStream)doc.Resolve(intent["DestOutputProfile"])!;
            return (xml.Data.ToArray(), metadata.Data.ToArray(), profile.Data.ToArray(),
                ((CosString)doc.Resolve(intent["OutputConditionIdentifier"])!).ToText());
        }
    }

    [Fact]
    public async Task Scan_cleanup_deletes_invisible_text_of_blank_page()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, ThaiTextSearchTests.BuildPdf([
            "0 0 0 rg 20 20 250 250 re f",
            "BT /F 18 Tf 30 100 Td 3 Tr (GONE_CONTENT) Tj ET"]));
        app.Dialogs.Answer("AskScanCleanup", new ScanCleanupChoice(false, false, true));
        await app.Model.CleanUpScanCommand.ExecuteAsync(null);
        Assert.Single(app.Model.Pages);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Gone);
    }

    [Fact]
    public async Task Add_only_comment_stays_incremental()
    {
        await using var app = new AppTestHarness();
        var original = PageRemovalTests.CreatePdf(false);
        var source = await OpenAsync(app, original);
        await (Task<string?>)Invoke(app, "AddAnnotationAsync", app.Model.Pages[0],
            new PdfNoteSpec(new(.3, .3), new PdfColor(255, 255, 0)))!;
        var comment = await LoadCommentAsync(app);
        comment.EditText = "NEW_COMMENT";
        await app.Model.SaveCommentAsync(comment);
        Assert.True(await app.SaveToAsync(source));
        Assert.True(File.ReadAllBytes(source).AsSpan().StartsWith(original));
    }

    [Fact]
    public async Task Undo_existing_text_edit_restores_original()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, EditableSource());
        await ReplaceTextAsync(app);
        app.Model.UndoCommand.Execute(null);
        await IdleAsync(app);
        Assert.True(await app.SaveToAsync(source));
        Assert.Contains("KEEP_PAGE", await Document(app).GetPageTextAsync(0));
    }

    internal static byte[] FormSource(string value, string kind = "text")
    {
        var doc = CosDocument.Load(PageRemovalTests.CreatePdf(false));
        var page = doc.GetPages()[0];
        var font = doc.AddObject(new CosDictionary().Set("Type", new CosName("Font")).Set("Subtype", new CosName("Type1")).Set("BaseFont", new CosName("Helvetica")));
        var widget = new CosDictionary().Set("Type", new CosName("Annot")).Set("Subtype", new CosName("Widget"))
            .Set("FT", new CosName("Tx")).Set("T", CosString.FromText("TextField")).Set("V", CosString.FromText(value))
            .Set("DV", CosString.FromText(value)).Set("Rect", CosArray.FromNumbers(10, 15, 90, 35))
            .Set("P", new CosReference(page.Id)).Set("DA", CosString.FromText("/Helv 10 Tf 0 g"));
        if (kind == "choice")
        {
            widget["FT"] = new CosName("Ch");
            widget["Ff"] = new CosInteger(1 << 17);
            widget["Opt"] = new CosArray([CosString.FromText("FIRST"), CosString.FromText("SECOND")]);
            widget["I"] = new CosArray([new CosInteger(0)]);
            widget["V"] = CosString.FromText("FIRST");
        }
        if (kind == "image")
        {
            widget["FT"] = new CosName("Btn");
            widget["Ff"] = new CosInteger(1 << 16);
            widget["T"] = CosString.FromText("photo_af_image");
            widget["V"] = null;
            widget["DV"] = null;
        }
        if (kind == "text" && value.Length > 0)
        {
            widget["RV"] = CosString.FromText(value);
            var appearance = doc.AddObject(new CosStream(new CosDictionary().Set("Type", new CosName("XObject"))
                .Set("Subtype", new CosName("Form")).Set("BBox", CosArray.FromNumbers(0, 0, 80, 20))
                .Set("Resources", new CosDictionary().Set("Font", new CosDictionary().Set("Helv", font))),
                System.Text.Encoding.UTF8.GetBytes($"% {value}\n")));
            widget["AP"] = new CosDictionary().Set("N", appearance);
        }
        var field = doc.AddObject(widget);
        page.Dictionary["Annots"] = new CosArray([field]);
        doc.Catalog["AcroForm"] = new CosDictionary().Set("Fields", new CosArray([field])).Set("CO", new CosArray([field]))
            .Set("DR", new CosDictionary().Set("Font", new CosDictionary().Set("Helv", font)));
        return CosCompactWriter.Write(doc);
    }

    [Theory]
    [InlineData("table", false)]
    [InlineData("object-stream", false)]
    [InlineData("table", true)]
    public async Task Delete_saved_form_field_and_undo(string format, bool undo)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, Format(FormSource(Value), format));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        app.Dialogs.Answer("AskFormField", new FormFieldAnswer(field.Name, null, false, Delete: true));
        await (Task)Invoke(app, "EditFieldAtAsync", app.Model.Pages[0],
            new NormalizedPoint(field.Bounds.X + field.Bounds.Width / 2, field.Bounds.Y + field.Bounds.Height / 2))!;
        Assert.True(app.Model.IsDirty);
        if (undo) app.Model.UndoCommand.Execute(null);
        Assert.True(await app.SaveToAsync(source));
        if (undo) Assert.Equal(Value, Assert.Single(await Document(app).GetFormFieldsAsync(0)).Value);
        else
        {
            Assert.Empty(await Document(app).GetFormFieldsAsync(0));
            Clean(File.ReadAllBytes(source), Value);
        }
    }

    [Fact]
    public async Task Encrypted_field_structure_edit_requires_removing_protection()
    {
        await using var app = new AppTestHarness();
        var original = Format(FormSource(Value), "encrypted");
        var source = await OpenAsync(app, original);
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        await (Task)Invoke(app, "EditFieldAtAsync", app.Model.Pages[0],
            new NormalizedPoint(field.Bounds.X + field.Bounds.Width / 2, field.Bounds.Y + field.Bounds.Height / 2))!;
        Assert.Single(app.Dialogs.Named("ShowInfo"));
        Assert.Empty(app.Dialogs.Named("AskFormField"));
        Assert.False(app.Model.IsDirty);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Throws<PdfException>(() => PdfFormBuilder.ChangeFields(original,
            [new PdfFieldChange(field.Name, Delete: true)]));
    }

    [Fact]
    public async Task Change_choice_removes_old_value_and_keeps_available_options()
    {
        await using var app = new AppTestHarness();
        var doc = CosDocument.Load(FormSource("FIRST", "choice"));
        var form = (CosDictionary)doc.Resolve(doc.Catalog["AcroForm"])!;
        var widget = (CosDictionary)doc.Resolve(((CosArray)doc.Resolve(form["Fields"])!)[0])!;
        widget["RV"] = CosString.FromText(Value);
        var source = await OpenAsync(app, CosCompactWriter.Write(doc));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        var vm = new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f));
        vm.SelectedIndex = 1;
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(1, Assert.Single(await Document(app).GetFormFieldsAsync(0)).SelectedIndex);
        Clean(File.ReadAllBytes(source), Value);
        Assert.Contains("FIRST", PageRemovalTests.RawText(File.ReadAllBytes(source))); // Still offered in /Opt.
        var saved = CosDocument.Load(File.ReadAllBytes(source));
        var savedForm = (CosDictionary)saved.Resolve(saved.Catalog["AcroForm"])!;
        var savedWidget = (CosDictionary)saved.Resolve(((CosArray)saved.Resolve(savedForm["Fields"])!)[0])!;
        Assert.Null(savedWidget["DV"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Choice_binding_reset_keeps_saved_or_pending_selection(bool pending)
    {
        await using var app = new AppTestHarness();
        var original = FormSource("FIRST", "choice");
        var source = await OpenAsync(app, original);
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        var vm = new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f));
        if (pending) vm.SelectedIndex = 1;
        vm.SelectedIndex = -1;
        Assert.Null(vm.ToEdit());
        Assert.Equal(pending, app.Model.IsDirty);
        Assert.True(await app.SaveToAsync(source));
        var saved = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        Assert.Equal(pending ? 1 : 0, saved.SelectedIndex);
        Assert.Equal(pending ? "SECOND" : "FIRST", saved.Value);
        if (!pending) Assert.True(File.ReadAllBytes(source).AsSpan().StartsWith(original));
    }

    [Fact]
    public async Task Different_default_value_survives_form_value_replacement()
    {
        await using var app = new AppTestHarness();
        var doc = CosDocument.Load(FormSource(Value));
        var form = (CosDictionary)doc.Resolve(doc.Catalog["AcroForm"])!;
        var widget = (CosDictionary)doc.Resolve(((CosArray)doc.Resolve(form["Fields"])!)[0])!;
        widget["DV"] = CosString.FromText("KEEP_DEFAULT");
        var source = await OpenAsync(app, CosCompactWriter.Write(doc));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = "REPLACEMENT";
        Assert.True(await app.SaveToAsync(source));
        var bytes = File.ReadAllBytes(source);
        Clean(bytes, Value);
        var saved = CosDocument.Load(bytes);
        var savedForm = (CosDictionary)saved.Resolve(saved.Catalog["AcroForm"])!;
        var savedWidget = (CosDictionary)saved.Resolve(((CosArray)saved.Resolve(savedForm["Fields"])!)[0])!;
        Assert.Equal("KEEP_DEFAULT", ((CosString)saved.Resolve(savedWidget["DV"])!).ToText());
        Assert.Null(savedWidget["RV"]);
        Assert.Equal("REPLACEMENT", Assert.Single(await Document(app).GetFormFieldsAsync(0)).Value);
    }

    [Fact]
    public async Task Removing_choice_option_removes_invalid_value_and_default()
    {
        await using var app = new AppTestHarness();
        var doc = CosDocument.Load(FormSource(Value, "choice"));
        var form = (CosDictionary)doc.Resolve(doc.Catalog["AcroForm"])!;
        var widget = (CosDictionary)doc.Resolve(((CosArray)doc.Resolve(form["Fields"])!)[0])!;
        widget["V"] = CosString.FromText(Value);
        widget["Opt"] = new CosArray([CosString.FromText(Value), CosString.FromText("SECOND")]);
        var source = await OpenAsync(app, CosCompactWriter.Write(doc));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        app.Dialogs.Answer("AskFormField", new FormFieldAnswer(field.Name, ["SECOND"], false));
        await (Task)Invoke(app, "EditFieldAtAsync", app.Model.Pages[0],
            new NormalizedPoint(field.Bounds.X + field.Bounds.Width / 2, field.Bounds.Y + field.Bounds.Height / 2))!;
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Value);
    }

    [Theory]
    [InlineData(false, "table")]
    [InlineData(true, "table")]
    [InlineData(false, "encrypted")]
    [InlineData(true, "encrypted")]
    public async Task Replace_or_clear_saved_image_field(bool clear, string format)
    {
        await using var app = new AppTestHarness();
        var marker = "OLDPIXELS123"u8.ToArray();
        var image = new PdfImage(4, 1, Enumerable.Range(0, 4)
            .SelectMany(i => new byte[] { marker[i * 3 + 2], marker[i * 3 + 1], marker[i * 3], 255 }).ToArray());
        var original = FormSource("", "image");
        original = PdfFieldAppearance.Apply(original, [new PdfFieldLook(0, 0, 0, Image: image)]);
        // Compact before creating an object-stream or encrypted fixture.
        original = CosCompactWriter.Write(CosDocument.Load(original));
        var source = await OpenAsync(app, Format(original, format));
        Assert.Contains("OLDPIXELS123", PageRemovalTests.RawText(File.ReadAllBytes(source), format == "encrypted" ? "" : null));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        Assert.True(field.HasPicture);
        var vm = new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f));
        if (clear) vm.RemovePicture();
        else vm.SetImage(new PdfImage(1, 1, [0, 0, 255, 255]), null);
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), "OLDPIXELS123", format == "encrypted" ? "" : null);
        Assert.Equal(!clear, Assert.Single(await Document(app).GetFormFieldsAsync(0)).HasPicture);
    }

    [Theory]
    [InlineData("table", false)]
    [InlineData("object-stream", false)]
    [InlineData("encrypted", false)]
    [InlineData("table", true)]
    public async Task Delete_saved_image_or_undo(string format, bool undo)
    {
        await using var app = new AppTestHarness();
        var marker = "OLDPIXELS123"u8.ToArray();
        var image = new PdfImage(4, 1, Enumerable.Range(0, 4)
            .SelectMany(i => new byte[] { marker[i * 3 + 2], marker[i * 3 + 1], marker[i * 3], 255 }).ToArray());
        byte[] original;
        await using (var fixture = await app.Engine.OpenBytesAsync(EditableSource(), app.PathFor("fixture.pdf")))
        {
            await fixture.AddImageAsync(0, image, new(.2, .2, .5, .15), style: new PlacementStyle(Mark: new YrkMark(YrkMarkKind.Image, Guid.NewGuid())));
            original = IllustratorTests.Source(await fixture.SaveToBytesAsync());
        }
        var source = await OpenAsync(app, Format(original, format));
        Assert.Contains("OLDPIXELS123", PageRemovalTests.RawText(File.ReadAllBytes(source), format == "encrypted" ? "" : null));
        var item = Assert.Single(await Document(app).GetPageItemsAsync(0), i => i.Kind == YrkMarkKind.Image);
        Assert.True(await app.Model.TrySelectSavedItemAsync(app.Model.Pages[0], item.Bounds.X + item.Bounds.Width / 2,
            item.Bounds.Y + item.Bounds.Height / 2));
        app.Model.DeleteSelectedCommand.Execute(null);
        await app.Model.SavedItemEditTask;
        Assert.Empty(app.Dialogs.Named("ShowError"));
        if (undo)
        {
            app.Model.UndoCommand.Execute(null);
            await IdleAsync(app);
        }
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(undo ? 1 : 0, (await Document(app).GetPageItemsAsync(0)).Count(i => i.Kind == YrkMarkKind.Image));
        if (undo) Assert.Contains("OLDPIXELS123", PageRemovalTests.RawText(File.ReadAllBytes(source)));
        else Clean(File.ReadAllBytes(source), "OLDPIXELS123", format == "encrypted" ? "" : null);
        if (undo) IllustratorTests.Preserved(File.ReadAllBytes(source));
        else Assert.DoesNotContain("AI_SECRET_", PageRemovalTests.RawText(File.ReadAllBytes(source), format == "encrypted" ? "" : null));
    }

    [Fact]
    public async Task Cancelled_form_change_retains_original_value()
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, FormSource(Value));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        var vm = new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f));
        vm.Text = "NEW";
        vm.Text = Value;
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(Value, Assert.Single(await Document(app).GetFormFieldsAsync(0)).Value);
    }

    [Fact]
    public async Task Verification_failure_keeps_original_dirty_and_allows_retry()
    {
        await using var app = new AppTestHarness();
        var original = PageRemovalTests.CreatePdf(false);
        var source = await OpenAsync(app, original);
        await DeleteAsync(app, 1);
        var field = typeof(MainViewModel).GetField("_engine", Private)!;
        var proxy = DispatchProxy.Create<IPdfEngine, SignatureSecurityTests.TestProxy>();
        ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) => method.Invoke(app.Engine, args);
        field.SetValue(app.Model, proxy); // The memory verification open is unsupported by this engine.
        try
        {
            Assert.False(await app.SaveToAsync(source));
            Assert.Equal(original, File.ReadAllBytes(source));
            Assert.True(app.Model.IsDirty);
            Assert.IsType<PdfException>(Assert.Single(app.Dialogs.Named("ShowError")).Arguments[1]);
            Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-saving"));
        }
        finally { field.SetValue(app.Model, app.Engine); }
        Assert.True(await app.SaveToAsync(source));
        Clean(File.ReadAllBytes(source), Gone);
    }

    [Theory]
    [InlineData("table", "REPLACEMENT")]
    [InlineData("object-stream", "")]
    [InlineData("encrypted", "REPLACEMENT")]
    public async Task Replacing_saved_form_value_removes_old_default_and_value(string format, string replacement)
    {
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, Format(FormSource(Value), format));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        var vm = new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f));
        vm.Text = replacement;
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(replacement, Assert.Single(await Document(app).GetFormFieldsAsync(0)).Value);
        Clean(File.ReadAllBytes(source), Value, format == "encrypted" ? "" : null);
    }

    [Theory]
    [InlineData("table", "")]
    [InlineData("object-stream", "ข้อมูลใหม่")]
    [InlineData("encrypted", "ข้อมูลใหม่")]
    public async Task Replace_or_clear_Thai_value(string format, string replacement)
    {
        const string oldValue = "ข้อมูลเดิมที่ต้องลบ";
        await using var app = new AppTestHarness();
        var source = await OpenAsync(app, Format(FormSource(oldValue), format));
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = replacement;
        Assert.True(await app.SaveToAsync(source));
        Assert.Equal(replacement, Assert.Single(await Document(app).GetFormFieldsAsync(0)).Value);
        Clean(File.ReadAllBytes(source), oldValue, format == "encrypted" ? "" : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task First_check_then_clear_saved_checkbox(bool firstFillOnly)
    {
        await using var app = new AppTestHarness();
        var original = PdfFormBuilder.AddFields(EditableSource(), [new PdfNewField(0, new(.2, .2, .1, .1),
            PdfNewFieldKind.CheckBox, "Check")]);
        var source = await OpenAsync(app, original);
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).IsChecked = true;
        Assert.True(await app.SaveToAsync(source));
        var filled = File.ReadAllBytes(source);
        Assert.True(filled.AsSpan().StartsWith(original));
        if (firstFillOnly) return;
        field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        Assert.True(field.IsChecked);
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).IsChecked = false;
        Assert.True(await app.SaveToAsync(source));
        Assert.False(Assert.Single(await Document(app).GetFormFieldsAsync(0)).IsChecked);
        Assert.Equal(1, PdfPageRemoval.CountRevisions(File.ReadAllBytes(source)));
    }

    [Fact]
    public async Task Replacing_value_committed_by_page_tool_rewrites()
    {
        await using var app = new AppTestHarness();
        var original = PdfFormBuilder.AddFields(EditableSource(), [new PdfNewField(0, new(.2, .2, .1, .1),
            PdfNewFieldKind.CheckBox, "Check")]);
        var source = await OpenAsync(app, original);
        var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).IsChecked = true;
        await app.Model.RotatePagesAsync([0], 1);
        field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
        Assert.True(field.IsChecked);
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).IsChecked = false;
        Assert.True(await app.SaveToAsync(source));
        Assert.False(Assert.Single(await Document(app).GetFormFieldsAsync(0)).IsChecked);
        Assert.Equal(1, PdfPageRemoval.CountRevisions(File.ReadAllBytes(source)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task First_form_fill_or_rotation_stays_incremental(bool fill)
    {
        await using var app = new AppTestHarness();
        var original = FormSource("");
        var source = await OpenAsync(app, original);
        if (fill)
        {
            var field = Assert.Single(await Document(app).GetFormFieldsAsync(0));
            new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = "FIRST";
        }
        else await app.RotateAsync();
        Assert.True(await app.SaveToAsync(source));
        Assert.True(File.ReadAllBytes(source).AsSpan().StartsWith(original));
    }
}
