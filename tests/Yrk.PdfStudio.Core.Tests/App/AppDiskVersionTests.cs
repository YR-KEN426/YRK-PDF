using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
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
    public async Task Selecting_a_page_while_a_file_is_opening_does_not_fail()
    {
        await using var app = new AppTestHarness();
        var requests = 0;
        app.Model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(MainViewModel.Pages) || app.Model.Pages.Count == 0) return;
            requests++;
            app.Model.GoToPage(0); // What the thumbnail list does when it selects its first item.
        };

        Assert.True(await app.OpenAsync(app.CreatePdf()));

        Assert.Equal(1, requests);
        Assert.Single(app.Model.Pages);
        app.Model.GoToPage(0);
    }

    [Fact]
    public async Task Archive_offers_to_save_a_field_that_is_only_placed()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var page = Assert.Single(app.Model.Pages);
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.FieldText;
        app.Dialogs.Answer(nameof(IDialogService.AskFormField), new FormFieldAnswer("Draft", null, false));
        Assert.True(app.Model.BeginPageGesture(page, new(.2, .6)));
        await app.Model.EndPageGesture(new(.5, .65));
        Assert.Single(page.NewFields);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), true);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), (string?)null);

        await app.Model.SaveAsPdfACommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.False(app.Model.IsDirty);
        var field = Assert.Single(await AppTextEditTests.Document(app).GetFormFieldsAsync(0));
        Assert.Equal("Draft", field.Name);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public async Task Archive_respects_the_result_of_saving_pending_text(bool saveFirst, bool cancelSave, bool failWrite)
    {
        await using var app = new AppTestHarness(failWriteMidway: failWrite);
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        app.Model.AddTextCommand.Execute(null);
        app.Model.OnPageClicked(Assert.Single(app.Model.Pages), .2, .6);
        app.Model.CommitText(Assert.Single(app.Model.Pages[0].Items), "Pending text");
        Assert.True(app.Model.IsDirty);
        if (cancelSave)
        {
            ReplaceFromOutside(app, path);
            app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Cancel);
        }
        var output = app.PathFor("archive.pdf");
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), saveFirst);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), output);

        await app.Model.SaveAsPdfACommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNo)));
        Assert.Equal(failWrite ? 1 : 0, app.Dialogs.Named(nameof(IDialogService.ShowError)).Length);
        var converted = !cancelSave && !failWrite;
        Assert.Equal(converted, File.Exists(output));
        Assert.Equal(converted ? 1 : 0, app.Dialogs.Named(nameof(IDialogService.PickSavePdfFile)).Length);
        Assert.Equal(converted ? 1 : 0, app.Dialogs.Named(nameof(IDialogService.ShowInfo)).Length);
    }

    [Fact]
    public async Task Saving_a_count_list_replaces_the_confirmed_name_without_writing_through_its_hard_link()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var page = Assert.Single(app.Model.Pages);
        app.Model.CurrentTool = AnnotationTool.Count;
        Assert.True(app.Model.BeginPageGesture(page, new(.2, .3)));
        await app.Model.EndPageGesture(new(.2, .3));
        Assert.True(app.Model.HasCounts);
        var existing = app.PathFor("existing.xlsx");
        var output = app.PathFor("count.xlsx");
        byte[] before = [1, 2, 3];
        File.WriteAllBytes(existing, before);
        Assert.True(AppSignRedactTests.CreateHardLink(output, existing, IntPtr.Zero));
        app.Dialogs.Answer(nameof(IDialogService.PickSaveFile), output);

        await app.Model.SaveCountsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(before, File.ReadAllBytes(existing));
        using var workbook = System.IO.Compression.ZipFile.OpenRead(output);
        Assert.NotNull(workbook.GetEntry("xl/workbook.xml"));
    }

    [Fact]
    public async Task Save_as_after_a_disk_conflict_rejects_a_hard_link_to_the_open_document()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        await app.RotateAsync();
        var external = ReplaceFromOutside(app, path);
        var alias = app.PathFor("alias.pdf");
        Assert.True(AppSignRedactTests.CreateHardLink(alias, path, IntPtr.Zero));
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.SaveAs);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), alias, null);

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(ErrorCatalog.PageOutputName, Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError))).Arguments[0]);
        Assert.Equal(2, app.Dialogs.Named(nameof(IDialogService.PickSavePdfFile)).Length);
        Assert.Equal(external, File.ReadAllBytes(alias));
        Assert.True(app.Model.IsDirty);
    }

    [Fact]
    public async Task Archive_over_an_externally_replaced_open_file_still_warns_on_the_next_save()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        ReplaceFromOutside(app, path);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Overwrite, ExternalFileSaveChoice.Cancel);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), path);
        await app.Model.SaveAsPdfACommand.ExecuteAsync(null);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        var archive = File.ReadAllBytes(path);
        Assert.Contains("pdfaid:part", System.Text.Encoding.Latin1.GetString(archive), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-*"));

        // The tab still holds the document from before the conversion.
        await app.RotateAsync();
        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, app.Dialogs.Named(ConflictPrompt).Length);
        Assert.Equal(archive, File.ReadAllBytes(path));
        Assert.True(app.Model.IsDirty);
    }

    [Fact]
    public async Task Archive_that_cannot_replace_the_target_keeps_it_and_leaves_no_temporary_file()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var target = app.PathFor("existing.pdf");
        byte[] before = [1, 2, 3];
        File.WriteAllBytes(target, before);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), target);

        // Others may write the file but not delete or replace it.
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            await app.Model.SaveAsPdfACommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(before, File.ReadAllBytes(target));
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-*"));
    }

    [Fact]
    public async Task Combine_rechecks_destination_after_preparing_to_write()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        var input = TestPdfFactory.CreateReportPdf(app.PathFor("input.pdf"));
        app.Dialogs.Answer(nameof(IDialogService.AskCombine), (object)new[] { input });
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), path);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Cancel);
        byte[]? external = null;
        app.Model.PropertyChanged += (_, args) =>
        {
            // Combine has confirmed the destination when it enters its busy scope.
            if (args.PropertyName == nameof(MainViewModel.IsBusy) && app.Model.IsBusy && external is null)
                external = ReplaceFromOutside(app, path);
        };

        await app.Model.CombineFilesCommand.ExecuteAsync(null);

        Assert.NotNull(external);
        Assert.Equal(external, File.ReadAllBytes(path));
        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.Equal(595, Assert.Single(app.Model.Pages).WidthPoints);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-*"));
    }

    [Fact]
    public async Task Combine_keeps_the_old_tab_version_when_opening_the_result_is_cancelled()
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        await app.RotateAsync();
        var input = TestPdfFactory.CreateReportPdf(app.PathFor("input.pdf"));
        var secondInput = TestPdfFactory.CreateTablePdf(app.PathFor("input2.pdf"));
        ReplaceFromOutside(app, path);
        app.Dialogs.Answer(nameof(IDialogService.AskCombine), (object)new[] { input, secondInput });
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), path);
        app.Dialogs.Answer(nameof(IDialogService.AskSaveChanges), SaveChangesChoice.Cancel);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Overwrite, ExternalFileSaveChoice.Cancel);

        await app.Model.CombineFilesCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskSaveChanges)));
        Assert.Equal(842, Assert.Single(app.Model.Pages).WidthPoints);
        Assert.True(app.Model.IsDirty);
        await using (var merged = await app.Engine.OpenAsync(path))
            Assert.Equal(2, merged.PageCount);
        var combinedBytes = File.ReadAllBytes(path);

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(combinedBytes, File.ReadAllBytes(path));
        Assert.Equal(2, app.Dialogs.Named(ConflictPrompt).Length);
        Assert.True(app.Model.IsDirty);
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_conflicting_restricted_save_requires_the_original_owner_password(bool replaceBeforeEdit, bool unlock)
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        const PdfPermissions permissions = PdfPermissions.Assemble | PdfPermissions.Copy;
        File.WriteAllBytes(path, PdfSecurity.Protect(File.ReadAllBytes(path), new("user", "owner", permissions)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "user");
        Assert.True(await app.OpenAsync(path));
        var external = replaceBeforeEdit ? ReplaceFromOutside(app, path) : null;
        app.Dialogs.Answer(nameof(IDialogService.ConfirmPassword), "user");
        await app.RotateAsync();
        external ??= ReplaceFromOutside(app, path);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Overwrite);
        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), "user", unlock ? "owner" : null);

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.Single(app.Dialogs.Named(nameof(IDialogService.ConfirmPassword)));
        var prompts = app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword));
        Assert.Equal(2, prompts.Length);
        Assert.Equal(false, prompts[0].Arguments[2]);
        Assert.Equal(true, prompts[1].Arguments[2]);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        if (!unlock)
        {
            Assert.True(app.Model.IsDirty);
            Assert.Equal(external, File.ReadAllBytes(path));
            return;
        }

        Assert.False(app.Model.IsDirty);
        await Assert.ThrowsAsync<PdfPasswordRequiredException>(() => app.Engine.OpenAsync(path));
        await using var user = await app.Engine.OpenAsync(path, "user");
        Assert.True(user.IsEncrypted);
        Assert.Equal(permissions, user.Permissions);
        Assert.Equal(842, Assert.Single(user.PageSizes).Width);
        await using var owner = await app.Engine.OpenAsync(path, "owner");
        Assert.Equal(PdfPermissions.All, owner.Permissions);
    }

    [Theory]
    [InlineData("save", ExternalFileSaveChoice.Cancel)]
    [InlineData("save", ExternalFileSaveChoice.SaveAs)]
    [InlineData("save", ExternalFileSaveChoice.Overwrite)]
    [InlineData("combine", ExternalFileSaveChoice.Cancel)]
    [InlineData("combine", ExternalFileSaveChoice.SaveAs)]
    [InlineData("combine", ExternalFileSaveChoice.Overwrite)]
    [InlineData("archive", ExternalFileSaveChoice.Cancel)]
    [InlineData("archive", ExternalFileSaveChoice.SaveAs)]
    [InlineData("archive", ExternalFileSaveChoice.Overwrite)]
    public void Writes_from_another_tab_respect_the_conflict_choice(string writer, ExternalFileSaveChoice choice)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(Loc.English);
            var first = new AppTestHarness();
            var second = new AppTestHarness();
            MainWindow? window = null;
            try
            {
                var target = first.CreatePdf();
                var source = second.CreatePdf();
                // Load the pages before attaching WPF bindings in the unshown window.
                WpfTestApp.Await(first.OpenAsync(target));
                WpfTestApp.Await(second.OpenAsync(source));
                Assert.True(first.Model.HasDocument);
                Assert.True(second.Model.HasDocument);
                window = new MainWindow(first.Model, () => second.Model);
                window.Tabs.Add(second.Model);
                WpfTestApp.Await(window.OpenInTabAsync(source));
                Assert.Equal(2, window.Tabs.Count);
                Assert.Same(second.Model, window.DataContext);
                var external = ReplaceFromOutside(first, target);
                var copy = second.PathFor("copy.pdf");
                second.Dialogs.Answer(ConflictPrompt, choice);
                second.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile),
                    Path.Combine(first.Folder, ".", Path.GetFileName(target)));
                if (choice == ExternalFileSaveChoice.SaveAs)
                    second.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), copy);

                switch (writer)
                {
                    case "save":
                        WpfTestApp.Await(second.Model.SaveAsCommand.ExecuteAsync(null));
                        break;
                    case "combine":
                        var input = TestPdfFactory.CreateReportPdf(second.PathFor("input.pdf"));
                        second.Dialogs.Answer(nameof(IDialogService.AskCombine), (object)new[] { input });
                        first.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);
                        WpfTestApp.Await(second.Model.CombineFilesCommand.ExecuteAsync(null));
                        break;
                    case "archive":
                        WpfTestApp.Await(second.Model.SaveAsPdfACommand.ExecuteAsync(null));
                        break;
                }

                Assert.Equal(Path.GetFileName(target), Assert.Single(second.Dialogs.Named(ConflictPrompt)).Arguments[0]);
                Assert.Empty(second.Dialogs.Named(nameof(IDialogService.ShowError)));
                if (choice != ExternalFileSaveChoice.Overwrite) Assert.Equal(external, File.ReadAllBytes(target));
                Assert.Equal(choice == ExternalFileSaveChoice.SaveAs, File.Exists(copy));
                if (choice != ExternalFileSaveChoice.Cancel)
                {
                    var saved = choice == ExternalFileSaveChoice.SaveAs ? copy : target;
                    WpfTestApp.Await(AssertReportAsync(second, saved));
                }
            }
            finally
            {
                window?.Close();
                WpfTestApp.Await(second.DisposeAsync().AsTask());
                WpfTestApp.Await(first.DisposeAsync().AsTask());
            }
            return true;
        });
    }

    [Theory]
    [InlineData(false, ExternalFileSaveChoice.Cancel)]
    [InlineData(true, ExternalFileSaveChoice.Cancel)]
    [InlineData(false, ExternalFileSaveChoice.Overwrite)]
    [InlineData(true, ExternalFileSaveChoice.Overwrite)]
    [InlineData(false, ExternalFileSaveChoice.SaveAs)]
    [InlineData(true, ExternalFileSaveChoice.SaveAs)]
    public async Task A_second_external_version_during_release_requires_a_new_choice(bool transform, ExternalFileSaveChoice choice)
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        await app.RotateAsync();
        ReplaceFromOutside(app, path);
        byte[]? lateVersion = null;
        void ChangeWhileReleasing(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(MainViewModel.HasDocument) || app.Model.HasDocument) return;
            app.Model.PropertyChanged -= ChangeWhileReleasing;
            lateVersion = ReplaceFromOutside(app, path);
        }
        app.Model.PropertyChanged += ChangeWhileReleasing;
        var copy = Path.Combine(Directory.CreateDirectory(app.PathFor("copies")).FullName, "late.pdf");
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Overwrite, choice);
        if (choice == ExternalFileSaveChoice.SaveAs)
            app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), copy);

        if (transform) await app.TransformToAsync(path);
        else await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(lateVersion);
        Assert.Equal(2, app.Dialogs.Named(ConflictPrompt).Length);
        Assert.True(app.Model.HasDocument);
        Assert.Equal(choice == ExternalFileSaveChoice.Cancel, app.Model.IsDirty);
        Assert.Equal(842, Assert.Single(app.Model.Pages).WidthPoints);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Empty(Directory.GetFiles(app.Folder, "*.yrk-*", SearchOption.AllDirectories));
        if (choice != ExternalFileSaveChoice.Overwrite) Assert.Equal(lateVersion, File.ReadAllBytes(path));
        if (choice != ExternalFileSaveChoice.Cancel)
            await AssertSavedEditsAsync(app, choice == ExternalFileSaveChoice.SaveAs ? copy : path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelling_after_document_release_keeps_pending_edits_and_undo(bool editText)
    {
        await using var app = new AppTestHarness();
        var path = editText ? TextEditAlignmentTests.CreateSource(app) : app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        var page = Assert.Single(app.Model.Pages);
        app.Model.IsActiveTab = true;

        app.Model.CurrentTool = AnnotationTool.Redact;
        Assert.True(app.Model.BeginPageGesture(page, new(.2, .3)));
        await app.Model.EndPageGesture(new(.4, .4));
        var mark = Assert.Single(page.RedactionMarks);

        Func<PageViewModel, IEnumerable<object>> pending;
        if (editText)
        {
            app.Model.CurrentTool = AnnotationTool.EditText;
            var document = AppTextEditTests.Document(app);
            var text = (await document.GetPageTextAsync(0)).Trim();
            var rect = Assert.Single(await document.FindTextAsync(0, text, PdfSearchOptions.None)).Rects[0];
            var line = new NormalizedPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            Assert.True(app.Model.BeginPageGesture(page, line));
            await app.Model.EndPageGesture(line);
            var edit = Assert.IsType<TextEditViewModel>(app.Model.ActiveTextEdit);
            app.Model.EndTextEdit(edit, string.Empty, cancel: false);
            pending = p => p.TextEdits;
        }
        else
        {
            app.Model.CurrentTool = AnnotationTool.FieldText;
            app.Dialogs.Answer(nameof(IDialogService.AskFormField), new FormFieldAnswer("Draft", null, false));
            Assert.True(app.Model.BeginPageGesture(page, new(.2, .6)));
            await app.Model.EndPageGesture(new(.5, .65));
            pending = p => p.NewFields;
        }
        var editOrField = Assert.Single(pending(page));
        Assert.True(app.Model.UndoCommand.CanExecute(null));

        byte[]? external = null;
        app.Model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.HasDocument) && !app.Model.HasDocument && external is null)
                external = ReplaceFromOutside(app, path);
        };
        app.Dialogs.Answer(nameof(IDialogService.AskYesNoDefaultNo), true);
        app.Dialogs.Answer(ConflictPrompt, ExternalFileSaveChoice.Cancel);

        await app.Model.SaveCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.NotNull(external);
        Assert.Equal(external, File.ReadAllBytes(path));
        Assert.Single(app.Dialogs.Named(ConflictPrompt));
        Assert.True(app.Model.IsDirty);
        var restoredPage = Assert.Single(app.Model.Pages);
        Assert.Same(editOrField, Assert.Single(pending(restoredPage)));
        Assert.Same(mark, Assert.Single(restoredPage.RedactionMarks));

        app.Model.UndoCommand.Execute(null);
        Assert.Empty(pending(restoredPage));
        app.Model.UndoCommand.Execute(null);
        Assert.Empty(restoredPage.RedactionMarks);
        app.Model.RedoCommand.Execute(null);
        app.Model.RedoCommand.Execute(null);
        Assert.Same(editOrField, Assert.Single(pending(restoredPage)));
        Assert.Same(mark, Assert.Single(restoredPage.RedactionMarks));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cancelling_a_staged_write_reports_a_locked_temporary_file_in_Thai(bool transform, bool cancelOperation)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(Loc.Thai);
            var app = new AppTestHarness();
            FileStream? locked = null;
            try
            {
                var path = app.CreatePdf();
                WpfTestApp.Await(app.OpenAsync(path));
                Assert.True(app.Model.HasDocument);
                WpfTestApp.Await(app.RotateAsync());
                byte[]? external = null;
                void LockTemporaryFile()
                {
                    var pattern = transform ? "*.yrk-writing" : "*.yrk-saving";
                    var tempPath = Assert.Single(Directory.GetFiles(app.Folder, pattern));
                    locked = File.Open(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                }

                app.Model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(MainViewModel.HasDocument) || app.Model.HasDocument || external is not null)
                        return;

                    external = ReplaceFromOutside(app, path);
                    if (cancelOperation)
                    {
                        LockTemporaryFile();
                        app.Model.CancelOperationCommand.Execute(null);
                    }
                };
                if (!cancelOperation)
                {
                    app.Dialogs.Answer(ConflictPrompt, new Func<object?[], object?>(_ =>
                    {
                        LockTemporaryFile();
                        return ExternalFileSaveChoice.Cancel;
                    }));
                }

                if (transform) WpfTestApp.Await(app.TransformToAsync(path));
                else WpfTestApp.Await(app.Model.SaveCommand.ExecuteAsync(null));

                Assert.NotNull(locked);
                Assert.Equal($"ลบไฟล์ชั่วคราวไม่สำเร็จ: {locked.Name}", app.Model.StatusMessage);
                Assert.True(File.Exists(locked.Name));
                Assert.Equal(external, File.ReadAllBytes(path));
                Assert.Equal(path, app.Model.DocumentPath);
                Assert.True(app.Model.IsDirty);
                Assert.Equal(cancelOperation ? 0 : 1, app.Dialogs.Named(ConflictPrompt).Length);
                Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
            }
            finally
            {
                locked?.Dispose();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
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
        File.Move(path, app.PathFor($"previous-{Guid.NewGuid():N}.pdf"));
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

    private static async Task AssertReportAsync(AppTestHarness app, string path)
    {
        await using var saved = await app.Engine.OpenAsync(path);
        Assert.Contains("Monthly report", await saved.GetPageTextAsync(0));
    }
}
