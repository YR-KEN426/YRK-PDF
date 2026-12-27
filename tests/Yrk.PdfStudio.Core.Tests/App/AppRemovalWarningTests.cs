using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>The questions asked before old content stays in a file, or a form loses its Adobe Reader rights.</summary>
public sealed class AppRemovalWarningTests
{
    private const string DeleteSigned = "This document has digital signatures. To keep them, the deleted pages stay inside the file and can be recovered. YRK PDF will show that the document was changed after signing, and other programs such as Adobe Acrobat may show the signatures as invalid.\n\nIf you will send the file to someone else, use Extract pages to make a new file with only the pages you want.\n\nDelete the pages?";
    private const string Signed = "This document has digital signatures. To keep them, the old content you changed or deleted stays inside the file and can be recovered.";
    private const string Xfa = "This form also keeps its values in a second format (XFA) that YRK PDF does not change. The old values may still be in the file.";
    private const string Rights = "This form has special rights for Adobe Reader. Saving removes them, so it may no longer be possible to fill in or save the form in Adobe Reader.";
    private const string SaveAnyway = "Save anyway?";

    private static readonly JsonSerializerOptions LanguageFile = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static IPdfDocument Document(AppTestHarness app) => AppTextEditTests.Document(app);

    private static object? Invoke(AppTestHarness app, string method, params object?[] args) =>
        typeof(MainViewModel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app.Model, args);

    private static async Task<(string Path, byte[] Bytes)> OpenAsync(AppTestHarness app, string value, bool signed, bool xfa, bool rights)
    {
        var document = CosDocument.Load(IllustratorTests.Source(AppPageRemovalTests.FormSource(value)));
        if (xfa)
        {
            var form = (CosDictionary)document.Resolve(document.Catalog["AcroForm"])!;
            form["XFA"] = document.AddObject(new CosStream(new(), "<xdp>OLD</xdp>"u8.ToArray()));
        }

        if (rights)
            document.Catalog["Perms"] = new CosDictionary().Set("UR3", new CosDictionary().Set("Type", new CosName("Sig")));
        var bytes = CosCompactWriter.Write(document);
        if (signed)
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Removal warning", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            bytes = await PdfSigner.SignAsync(bytes, new PdfSignRequest(certificate));
        }

        var path = app.PathFor("source.pdf");
        File.WriteAllBytes(path, bytes);
        Assert.True(await app.OpenAsync(path));
        return (path, bytes);
    }

    private static async Task FillAsync(AppTestHarness app, string value)
    {
        var field = (await Document(app).GetFormFieldsAsync(0)).Single(f => f.Name == "TextField");
        new FormFieldViewModel(field, 100, 100, f => Invoke(app, "OnFieldChanged", f)).Text = value;
        Assert.True(app.Model.IsDirty);
    }

    private static string[] Questions(AppTestHarness app) =>
        app.Dialogs.Named("Confirm").Select(call => (string)call.Arguments[0]!).ToArray();

    private static void AssertIntact(byte[] pdf) =>
        Assert.True(Assert.Single(PdfSignatureVerifier.Verify(pdf, new(CheckRevocation: false))).IsIntact);

    [Theory]
    [InlineData(true, false, false, new[] { Signed })]
    [InlineData(false, true, false, new[] { Xfa })]
    [InlineData(false, false, true, new[] { Rights })]
    [InlineData(false, true, true, new[] { Xfa, Rights })]
    [InlineData(true, true, true, new[] { Signed, Xfa })]
    public async Task Replacing_a_value_asks_once_with_only_the_parts_that_apply(bool hasSignature, bool xfa, bool rights, string[] parts)
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", hasSignature, xfa, rights);
        await FillAsync(app, "NEW");

        app.Dialogs.Answer("Confirm", false);
        Assert.False(await app.SaveToAsync(path));
        Assert.Equal(string.Join("\n\n", parts.Append(SaveAnyway)), Assert.Single(Questions(app)));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.True(app.Model.IsDirty);

        app.Dialogs.Answer("Confirm", true);
        Assert.True(await app.SaveToAsync(path));
        Assert.Equal(2, Questions(app).Length);
        Assert.Equal("NEW", (await Document(app).GetFormFieldsAsync(0)).Single(f => f.Name == "TextField").Value);
        var saved = File.ReadAllBytes(path);
        if (hasSignature)
        {
            Assert.True(saved.AsSpan().StartsWith(original));
            AssertIntact(saved);
        }
        else
        {
            Assert.DoesNotContain("OLD_VALUE", PageRemovalTests.RawText(saved));
            Assert.False(PdfPageRemoval.GetFormFeatures(saved).HasUsageRights);
        }
    }

    [Theory]
    [InlineData("OLD_VALUE", false, false)] // A replaced value in an ordinary form.
    [InlineData("", true, true)]            // A first-time fill is saved incrementally, as before.
    public async Task No_question_when_nothing_applies(string value, bool xfa, bool rights)
    {
        await using var app = new AppTestHarness();
        var (path, _) = await OpenAsync(app, value, signed: false, xfa, rights);
        await FillAsync(app, "NEW");
        Assert.True(await app.SaveToAsync(path));
        Assert.Empty(Questions(app));
        Assert.Equal(rights, PdfPageRemoval.GetFormFeatures(File.ReadAllBytes(path)).HasUsageRights);
    }

    [Fact]
    public async Task Deleting_signed_pages_asks_once_and_not_again_when_saving()
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "", signed: true, xfa: false, rights: false);

        app.Dialogs.Answer("Confirm", false);
        await app.Model.DeletePagesAsync([1]);
        Assert.Equal(DeleteSigned, Assert.Single(Questions(app)));
        Assert.Equal(2, Document(app).PageCount);
        Assert.False(app.Model.IsDirty);

        app.Dialogs.Answer("Confirm", true);
        await app.Model.DeletePagesAsync([1]);
        Assert.True(await app.SaveToAsync(path));
        Assert.Equal(2, Questions(app).Length);
        Assert.Equal(1, Document(app).PageCount);
        var saved = File.ReadAllBytes(path);
        Assert.True(saved.AsSpan().StartsWith(original));
        AssertIntact(saved);
    }

    [Fact]
    public async Task Other_removed_content_is_still_asked_about_after_a_confirmed_page_deletion()
    {
        await using var app = new AppTestHarness();
        var (path, _) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        app.Dialogs.Answer("Confirm", true, true);
        await app.Model.DeletePagesAsync([1]);
        await FillAsync(app, "NEW");
        Assert.True(await app.SaveToAsync(path));
        Assert.Equal([DeleteSigned, Signed + "\n\n" + SaveAnyway], Questions(app));
    }

    [Fact]
    public async Task Ordinary_page_deletion_keeps_its_question()
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, "", signed: false, xfa: false, rights: false);
        app.Dialogs.Answer("Confirm", false);
        await app.Model.DeletePagesAsync([1]);
        Assert.StartsWith("Delete page 2?", Assert.Single(Questions(app)), StringComparison.Ordinal);
        Assert.Equal(2, Document(app).PageCount);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("save")]
    [InlineData("transform")]
    public async Task Nothing_else_can_run_while_a_question_is_open(string command)
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        var target = app.PathFor("target.pdf");
        if (command != "delete") await FillAsync(app, "NEW");
        app.Dialogs.Answer("Confirm", (Func<object?[], object?>)(_ =>
        {
            Assert.True(app.Model.IsBusy);
            app.Model.DeletePagesAsync([0]).GetAwaiter().GetResult();
            app.Model.MovePagesAsync([0], 1).GetAwaiter().GetResult();
            Assert.False(app.SaveToAsync(target).GetAwaiter().GetResult());
            return false;
        }));

        if (command == "delete") await app.Model.DeletePagesAsync([1]);
        else if (command == "save") Assert.False(await app.SaveToAsync(path));
        else Assert.Null(await app.TransformToAsync(target));

        Assert.Single(Questions(app));
        Assert.False(app.Model.IsBusy);
        Assert.Equal(2, Document(app).PageCount);
        Assert.Equal(command != "delete", app.Model.IsDirty);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(File.Exists(target));
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public async Task Closing_the_document_during_the_check_stops_quietly()
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        await FillAsync(app, "NEW");
        var document = Document(app);
        await document.DisposeAsync();
        Assert.False(await (Task<bool>)Invoke(app, "ConfirmPageDeletionAsync", document, "Delete?")!);
        Assert.False(await (Task<bool>)Invoke(app, "ConfirmRemovedContentSaveAsync", document, false)!);
        Assert.Empty(Questions(app));
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public async Task Applying_redactions_skips_the_signature_question_because_it_removes_the_signatures()
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        await FillAsync(app, "NEW");
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.Redact;
        Assert.True(app.Model.BeginPageGesture(app.Model.Pages[0], new(.05, .85)));
        await app.Model.EndPageGesture(new(.5, .95));
        var target = app.PathFor("redacted.pdf");
        app.Dialogs.Answer("Confirm", true); // The ordinary question about applying redactions.
        app.Dialogs.Answer("PickSavePdfFile", target);

        await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);

        Assert.DoesNotContain(SaveAnyway, Assert.Single(Questions(app)));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        var saved = File.ReadAllBytes(target);
        Assert.False(PdfPageRemoval.HasSignatures(saved));
        Assert.DoesNotContain("OLD_VALUE", PageRemovalTests.RawText(saved));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Pdfa_copy_of_a_signed_file_has_no_deleted_page_and_says_the_signatures_are_gone()
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        app.Dialogs.Answer("Confirm", true);
        await app.Model.DeletePagesAsync([1]);
        var target = app.PathFor("archive.pdf");
        app.Dialogs.Answer("PickSavePdfFile", target);

        await (Task)Invoke(app, "SaveAsPdfAAsync")!;

        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.Contains("Removed digital signatures", (string)Assert.Single(app.Dialogs.Named("ShowInfo")).Arguments[0]!);
        var saved = File.ReadAllBytes(target);
        Assert.False(PdfPageRemoval.HasSignatures(saved));
        Assert.DoesNotContain("GONE_CONTENT", PageRemovalTests.RawText(saved));
        IllustratorTests.Check(saved);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Pdfa_copy_made_after_saving_first_has_no_old_value()
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        await FillAsync(app, "NEW");
        var target = app.PathFor("archive.pdf");
        app.Dialogs.Answer("AskYesNo", true); // Save first.
        app.Dialogs.Answer("Confirm", true);
        app.Dialogs.Answer("PickSavePdfFile", target);

        await (Task)Invoke(app, "SaveAsPdfAAsync")!;

        Assert.Equal(Signed + "\n\n" + SaveAnyway, Assert.Single(Questions(app)));
        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.True(File.ReadAllBytes(path).AsSpan().StartsWith(original));
        AssertIntact(File.ReadAllBytes(path));
        var text = PageRemovalTests.RawText(File.ReadAllBytes(target));
        IllustratorTests.Preserved(File.ReadAllBytes(target));
        Assert.DoesNotContain("OLD_VALUE", text);
        Assert.Contains("NEW", text);
    }

    [Theory]
    [InlineData(true, "RenamedField", "RenamedField")]
    [InlineData(false, "RenamedField", "RenamedField")]
    [InlineData(true, "Renamed.Field", "Renamed_Field")]
    public async Task Step5_Pdfa_copy_respects_save_first_when_replacing_value_and_renaming_field(
        bool saveFirst, string requestedName, string actualName)
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        var field = (await Document(app).GetFormFieldsAsync(0)).Single(f => f.Name == "TextField");
        await FillAsync(app, "NEW_VALUE");
        app.Dialogs.Answer("AskFormField", new Yrk.PdfStudio.App.Services.FormFieldAnswer(requestedName, null, false));
        await (Task)Invoke(app, "EditFieldAtAsync", app.Model.Pages[0],
            new NormalizedPoint(field.Bounds.X + field.Bounds.Width / 2, field.Bounds.Y + field.Bounds.Height / 2))!;
        var target = app.PathFor("archive.pdf");
        app.Dialogs.Answer("AskYesNo", saveFirst);
        if (saveFirst) app.Dialogs.Answer("Confirm", true);
        app.Dialogs.Answer("PickSavePdfFile", target);

        await (Task)Invoke(app, "SaveAsPdfAAsync")!;

        Assert.Empty(app.Dialogs.Named("ShowError"));
        var bytes = File.ReadAllBytes(target);
        Assert.False(PdfPageRemoval.HasSignatures(bytes));
        var text = PageRemovalTests.RawText(bytes);
        await using var copy = await app.Engine.OpenAsync(target);
        var copiedField = (await copy.GetFormFieldsAsync(0)).Single(f => f.Name == (saveFirst ? actualName : "TextField"));
        Assert.Equal(saveFirst ? "NEW_VALUE" : "OLD_VALUE", copiedField.Value);
        if (saveFirst)
        {
            Assert.DoesNotContain("OLD_VALUE", text);
            Assert.Contains("NEW_VALUE", text);
            Assert.True(File.ReadAllBytes(path).AsSpan().StartsWith(original));
            AssertIntact(File.ReadAllBytes(path));
        }
        else
        {
            Assert.Contains("OLD_VALUE", text);
            Assert.DoesNotContain("NEW_VALUE", text);
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.True(app.Model.IsDirty);
        }
    }

    [Fact]
    public async Task Losing_signatures_and_reader_rights_together_still_asks_about_the_rights()
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: true);
        await FillAsync(app, "NEW");
        app.Dialogs.Answer("Confirm", false);
        Func<IPdfDocument, byte[], CancellationToken, Task<byte[]?>> transform = (_, input, _) => Task.FromResult<byte[]?>(input);
        Assert.Null(await (Task<string?>)Invoke(app, "TransformWithWarningsAsync", app.PathFor("target.pdf"), "Working…", transform, false, true)!);
        Assert.Equal(Rights + "\n\n" + SaveAnyway, Assert.Single(Questions(app)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Step5_Removing_signatures_without_removed_content_only_warns_about_reader_rights(bool hasSignature, bool rights)
    {
        await using var app = new AppTestHarness();
        await OpenAsync(app, "", hasSignature, xfa: true, rights);
        await FillAsync(app, "FIRST_FILL"); // No previously saved value was removed.
        if (rights) app.Dialogs.Answer("Confirm", false);

        Assert.Equal(!rights, await (Task<bool>)Invoke(app, "ConfirmRemovedContentSaveAsync", Document(app), true)!);
        Assert.Equal(rights ? new[] { Rights + "\n\n" + SaveAnyway } : Array.Empty<string>(), Questions(app));
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public void Removing_signatures_reaches_an_unlisted_field_that_inherits_its_type()
    {
        var document = CosDocument.Load(AppPageRemovalTests.FormSource("OLD_VALUE"));
        var parent = new CosDictionary().Set("FT", new CosName("Sig")).Set("T", CosString.FromText("Signed"));
        var parentReference = document.AddObject(parent);
        var widget = document.AddObject(new CosDictionary().Set("Type", new CosName("Annot")).Set("Subtype", new CosName("Widget"))
            .Set("Parent", parentReference).Set("Rect", CosArray.FromNumbers(10, 50, 90, 70))
            .Set("V", new CosDictionary().Set("Type", new CosName("Sig"))));
        parent["Kids"] = new CosArray([widget]);
        ((CosArray)document.Resolve(document.GetPages()[0].Dictionary["Annots"])!).Items.Add(widget);
        var bytes = CosCompactWriter.Write(document);
        Assert.True(PdfPageRemoval.HasSignatures(bytes));
        Assert.Throws<PdfException>(() => PdfPageRemoval.Finish(bytes));
        Assert.False(PdfPageRemoval.HasSignatures(PdfPageRemoval.Finish(bytes, removeSignatures: true)));
    }

    [Fact]
    public async Task Protecting_a_signed_file_removes_the_old_value_with_the_signatures()
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        app.Dialogs.Answer("Confirm", true, true); // Delete the page; then protecting removes the signatures.
        await app.Model.DeletePagesAsync([1]);
        await FillAsync(app, "NEW");
        var target = app.PathFor("protected.pdf");
        app.Dialogs.Answer("AskProtection", new PdfProtection("user", "owner", PdfPermissions.All));
        app.Dialogs.Answer("PickSavePdfFile", target);

        await (Task)Invoke(app, "ProtectAsync")!;

        Assert.Empty(app.Dialogs.Named("ShowError"));
        Assert.DoesNotContain(Questions(app), question => question.Contains(SaveAnyway, StringComparison.Ordinal));
        var saved = File.ReadAllBytes(target);
        Assert.True(CosDocument.Load(saved, "user").IsEncrypted);
        Assert.False(PdfPageRemoval.HasSignatures(saved, "user"));
        var plain = PageRemovalTests.RawText(PdfSecurity.RemoveProtection(saved, "owner"));
        Assert.DoesNotContain("OLD_VALUE", plain);
        Assert.Contains("NEW", plain);
        Assert.Equal(1, Document(app).PageCount);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tool_that_writes_a_new_file_asks_unless_it_removes_the_signatures(bool removesSignatures)
    {
        await using var app = new AppTestHarness();
        var (path, original) = await OpenAsync(app, "OLD_VALUE", signed: true, xfa: false, rights: false);
        await FillAsync(app, "NEW");
        var target = app.PathFor("target.pdf");
        var ran = false;
        Func<IPdfDocument, byte[], CancellationToken, Task<byte[]?>> transform = (_, input, _) =>
        {
            ran = true;
            return Task.FromResult<byte[]?>(input);
        };
        if (!removesSignatures) app.Dialogs.Answer("Confirm", false);

        var result = await (Task<string?>)Invoke(app, "TransformWithWarningsAsync", target, "Working…", transform, false, removesSignatures)!;

        Assert.Equal(removesSignatures, ran);
        Assert.Equal(removesSignatures, result is not null);
        Assert.Equal(removesSignatures, File.Exists(target));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(removesSignatures ? [] : new[] { Signed + "\n\n" + SaveAnyway }, Questions(app));
        if (!removesSignatures) Assert.True(app.Model.IsDirty);
    }

    [Fact]
    public void Both_languages_have_every_question()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "plan.md"))) root = root.Parent!;
        foreach (var language in new[] { "en", "th" })
        {
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(
                Path.Combine(root.FullName, "src", "Yrk.PdfStudio.App", "Localization", language + ".json")),
                LanguageFile)!;
            foreach (var key in new[] { DeleteSigned, Signed, Xfa, Rights, SaveAnyway,
                "Some pages could not be checked, so old content may still be in the file." })
                Assert.Equal(language == "en", texts[key] == key);
        }
    }

    [Fact]
    public void Step5_Thai_signed_warning_uses_the_actual_extract_menu_name()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "plan.md"))) root = root.Parent!;
        var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(
            Path.Combine(root.FullName, "src", "Yrk.PdfStudio.App", "Localization", "th.json")), LanguageFile)!;

        Assert.Contains($"\"{texts["Extract pages…"].TrimEnd('…')}\"", texts[DeleteSigned]);
    }
}
