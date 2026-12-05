using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AppDiskVersionTests
{
    private const string ConflictPrompt = nameof(IDialogService.AskExternalFileSave);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_without_disk_metadata_or_with_unchanged_disk_does_not_prompt(bool deleted)
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        await app.RotateAsync();
        if (deleted) File.Delete(path);

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.False(app.Model.IsDirty);
        Assert.Empty(app.Dialogs.Named(ConflictPrompt));
        await AssertSavedEditsAsync(app, path);
        await app.RotateAsync();
        await app.Model.SaveCommand.ExecuteAsync(null);
        Assert.False(app.Model.IsDirty);
        Assert.Empty(app.Dialogs.Named(ConflictPrompt));
    }

    [Theory]
    [InlineData(ExternalFileSaveChoice.Cancel, false)]
    [InlineData(ExternalFileSaveChoice.Overwrite, false)]
    [InlineData(ExternalFileSaveChoice.SaveAs, false)]
    [InlineData(ExternalFileSaveChoice.SaveAs, true)]
    public async Task Save_after_a_disk_change_respects_the_choice(ExternalFileSaveChoice choice, bool cancelPicker)
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        await app.RotateAsync();
        var external = ReplaceFromOutside(app, path);
        var copy = app.PathFor("new.pdf");
        app.Dialogs.Answer(ConflictPrompt, choice);
        if (choice == ExternalFileSaveChoice.SaveAs)
            app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), cancelPicker ? null : copy);

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(Path.GetFileName(path), Assert.Single(app.Dialogs.Named(ConflictPrompt)).Arguments[0]);
        if (choice != ExternalFileSaveChoice.Overwrite) Assert.Equal(external, File.ReadAllBytes(path));
        if (choice == ExternalFileSaveChoice.Cancel || cancelPicker)
        {
            Assert.True(app.Model.IsDirty);
            Assert.False(File.Exists(copy));
            Assert.Equal(path, app.Model.DocumentPath);
            return;
        }

        var saved = choice == ExternalFileSaveChoice.SaveAs ? copy : path;
        Assert.False(app.Model.IsDirty);
        Assert.Equal(saved, app.Model.DocumentPath);
        await AssertSavedEditsAsync(app, saved);
        await app.RotateAsync();
        await app.Model.SaveCommand.ExecuteAsync(null);
        Assert.False(app.Model.IsDirty);
        Assert.Single(app.Dialogs.Named(ConflictPrompt));
    }

    [Fact]
    public async Task A_transform_cannot_overwrite_an_external_version_after_cancel()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        var external = ReplaceFromOutside(app, path);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Cancel);

        Assert.Null(await app.TransformToAsync(path));

        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.Equal(external, File.ReadAllBytes(path));
        Assert.Equal(path, app.Model.DocumentPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Archive_and_combine_cannot_overwrite_an_external_version_after_cancel(bool combine)
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        var external = ReplaceFromOutside(app, path);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Cancel);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), path);
        if (combine)
        {
            var input = TestPdfFactory.CreateReportPdf(app.PathFor("input.pdf"));
            app.Dialogs.Answer(nameof(IDialogService.AskCombine), (object)new[] { input });
            await app.Model.CombineFilesCommand.ExecuteAsync(null);
        }
        else
        {
            await app.Model.SaveAsPdfACommand.ExecuteAsync(null);
        }

        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.Equal(external, File.ReadAllBytes(path));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
    }

    [Fact]
    public async Task A_conflicting_protected_save_checks_the_password_of_the_open_version()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        File.WriteAllBytes(path, PdfSecurity.Protect(File.ReadAllBytes(path), new("user", "owner", PdfPermissions.All)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "user");
        Assert.True(await app.OpenAsync(path));
        app.Dialogs.Answer(nameof(IDialogService.ConfirmPassword), "user");
        await app.RotateAsync();
        ReplaceFromOutside(app, path);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Overwrite);
        app.Dialogs.Answer(nameof(IDialogService.ConfirmPassword), "user");

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.Equal(2, app.Dialogs.Named(nameof(IDialogService.ConfirmPassword)).Length);
        Assert.False(app.Model.IsDirty);
        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => app.Engine.OpenAsync(path));
        await using var saved = await app.Engine.OpenAsync(path, "user");
        Assert.Equal(842, Assert.Single(saved.PageSizes).Width);
    }

    [Fact]
    public async Task A_transform_rechecks_before_replacement_and_can_save_to_a_different_folder()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        var copy = Path.Combine(Directory.CreateDirectory(app.PathFor("copies")).FullName, "new.pdf");
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.SaveAs);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), copy);
        byte[]? external = null;

        Assert.Equal(copy, await app.TransformToAsync(path, () => external = ReplaceFromOutside(app, path)));

        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.Equal(external, File.ReadAllBytes(path));
        Assert.Equal(copy, app.Model.DocumentPath);
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-writing", SearchOption.AllDirectories));
        await using var saved = await app.Engine.OpenAsync(copy);
        Assert.Contains("Monthly report", await saved.GetPageTextAsync(0));
    }

    [Fact]
    public void Cancelling_a_conflicting_save_keeps_the_tab_and_its_edits()
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(Loc.English);
            var app = new AppTestHarness();
            var window = new MainWindow(app.Model, () => throw new InvalidOperationException("Unexpected new tab"));
            try
            {
                var path = app.CreatePdf();
                WpfTestApp.Await(window.OpenInTabAsync(path));
                WpfTestApp.Await(app.RotateAsync());
                var external = ReplaceFromOutside(app, path);
                app.Dialogs.Answer(nameof(IDialogService.AskSaveChanges), SaveChangesChoice.Save);
                app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Cancel);

                WpfTestApp.Await(app.Model.CloseCommand.ExecuteAsync(null));

                Assert.Single(app.Dialogs.Named(ConflictPrompt));
                Assert.Same(app.Model, Assert.Single(window.Tabs));
                Assert.True(app.Model.IsDirty);
                Assert.Equal(path, app.Model.DocumentPath);
                Assert.Equal(external, File.ReadAllBytes(path));
            }
            finally
            {
                app.Dialogs.Answer(nameof(IDialogService.AskSaveChanges), SaveChangesChoice.Discard);
                window.Close();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    public void Reopening_a_changed_file_uses_the_same_tab_and_respects_existing_edits(bool dirty, bool reload, bool openMany)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(Loc.English);
            var app = new AppTestHarness();
            var second = new AppTestHarness();
            var window = new MainWindow(app.Model, () => second.Model);
            try
            {
                var path = app.CreatePdf();
                WpfTestApp.Await(window.OpenInTabAsync(path));
                if (dirty) WpfTestApp.Await(app.RotateAsync());
                var originalPage = Assert.Single(app.Model.Pages);
                var secondPath = second.CreatePdf();
                WpfTestApp.Await(window.OpenInTabAsync(secondPath));
                ReplaceFromOutside(app, path);
                app.Dialogs.Answer(nameof(IDialogService.AskYesNo), reload);

                WpfTestApp.Await(openMany ? window.OpenManyInTabsAsync([path, secondPath]) : window.OpenInTabAsync(path));

                Assert.Equal(2, window.Tabs.Count);
                Assert.Same(app.Model, window.DataContext);
                Assert.Equal(dirty, app.Model.IsDirty);
                var page = Assert.Single(app.Model.Pages);
                if (dirty)
                {
                    Assert.Empty(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
                    Assert.Same(originalPage, page);
                    Assert.Equal(842, page.WidthPoints);
                    Assert.Equal("The file on disk has changed. You will be asked before saving over it.", app.Model.StatusMessage);
                }
                else
                {
                    Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
                    if (reload)
                    {
                        Assert.NotSame(originalPage, page);
                        Assert.Equal(600, page.WidthPoints);
                        WpfTestApp.Await(window.OpenInTabAsync(path));
                        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
                    }
                    else Assert.Same(originalPage, page);
                }
            }
            finally
            {
                app.Dialogs.Answer(nameof(IDialogService.AskSaveChanges), SaveChangesChoice.Discard);
                window.Close();
                WpfTestApp.Await(second.DisposeAsync().AsTask());
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
    }

    private static byte[] ReplaceFromOutside(AppTestHarness app, string path)
    {
        var lastWrite = File.GetLastWriteTimeUtc(path);
        var externalPath = TestPdfFactory.CreateTablePdf(app.PathFor("external.pdf"));
        // Keep object offsets valid while giving the external page a distinct size.
        var encoding = System.Text.Encoding.Latin1;
        var external = encoding.GetBytes(File.ReadAllText(externalPath, encoding)
            .Replace("/MediaBox [0 0 595 842]", "/MediaBox [0 0 600 800]", StringComparison.Ordinal));
        // PDFium shares deletion but holds a read handle on the original bytes.
        File.Move(path, app.PathFor("previous.pdf"));
        File.WriteAllBytes(path, external);
        File.SetLastWriteTimeUtc(path, lastWrite.AddMinutes(1));
        return external;
    }

    private static async Task AssertSavedEditsAsync(AppTestHarness app, string path)
    {
        await using var saved = await app.Engine.OpenAsync(path);
        Assert.Equal(842, Assert.Single(saved.PageSizes).Width);
        Assert.Contains("Monthly report", await saved.GetPageTextAsync(0));
    }
}
