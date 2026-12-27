using System.Reflection;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Forms;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppFormTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Confirming_new_field_keeps_mark_on_replacement_page_and_warns_before_output(bool print)
    {
        await using var app = new AppTestHarness();
        await OpenAndMarkDraftAsync(app);
        var oldPage = app.Model.Pages[1];
        var bounds = Assert.Single(oldPage.RedactionMarks).Bounds;

        await ConfirmDraftAsync(app);

        Assert.False(app.Model.HasNewFields);
        Assert.Single(await AppTextEditTests.Document(app).GetFormFieldsAsync(1));
        var page = app.Model.Pages[1];
        Assert.NotSame(oldPage, page);
        Assert.Empty(oldPage.RedactionMarks);
        Assert.Empty(app.Model.Pages[0].RedactionMarks);
        var mark = Assert.Single(page.RedactionMarks);
        Assert.Same(page, mark.Page);
        Assert.Equal(bounds, mark.Bounds);
        Assert.True(app.Model.HasRedactionMarks);

        app.Dialogs.Calls.Clear();
        app.Dialogs.Answer(nameof(IDialogService.AskYesNo), false);
        app.Dialogs.Answer(nameof(IDialogService.AskYesNoDefaultNo), false);
        if (print)
        {
            await app.Model.PrintCommand.ExecuteAsync(null);
        }
        else
        {
            app.Dialogs.Answer(nameof(IDialogService.AskExport), new ExportSettings(ExportFormat.Png, [1]));
            await app.Model.ExportCommand.ExecuteAsync(null);
        }
        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskYesNoDefaultNo)));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failing_to_confirm_new_field_preserves_the_original_mark_once(bool failWrite)
    {
        await using var app = new AppTestHarness(failWriteMidway: failWrite, failWorkingCopyOpen: !failWrite);
        await OpenAndMarkDraftAsync(app);
        var page = app.Model.Pages[1];
        var mark = Assert.Single(page.RedactionMarks);

        await ConfirmDraftAsync(app);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.True(app.Model.HasNewFields);
        Assert.Same(page, app.Model.Pages[1]);
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
    }

    [Fact]
    public async Task Switching_tabs_during_new_field_confirmation_keeps_marks_in_their_own_tab()
    {
        await using var app = new AppTestHarness();
        await using var otherTab = new AppTestHarness();
        await OpenAndMarkDraftAsync(app);
        var bounds = Assert.Single(app.Model.Pages[1].RedactionMarks).Bounds;
        app.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsReopeningDocument) && app.Model.IsReopeningDocument)
            {
                app.Model.IsActiveTab = false;
                otherTab.Model.IsActiveTab = true;
            }
        };
        var other = otherTab.PathFor("other.pdf");
        File.WriteAllBytes(other, ThaiTextSearchTests.BuildPdf(["BT /F 18 Tf 35 350 Td (Other document) Tj ET"]));
        Assert.True(await otherTab.OpenAsync(other));

        await ConfirmDraftAsync(app);

        Assert.False(app.Model.IsActiveTab);
        Assert.True(otherTab.Model.IsActiveTab);
        Assert.False(otherTab.Model.HasRedactionMarks);
        Assert.Single(await AppTextEditTests.Document(app).GetFormFieldsAsync(1));
        Assert.Equal(bounds, Assert.Single(app.Model.Pages[1].RedactionMarks).Bounds);
    }

    [Fact]
    public async Task Opening_another_file_while_the_form_source_is_released_keeps_the_new_file_unmarked()
    {
        var releasing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseRelease = false;
        await using var app = new AppTestHarness(wrapOpenedDocument: document =>
        {
            var proxy = DispatchProxy.Create<IPdfDocument, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) =>
                method.Name == nameof(IAsyncDisposable.DisposeAsync) && pauseRelease
                    ? new ValueTask(PauseReleaseAsync(document)) : method.Invoke(document, args);
            return proxy;
        });
        await OpenAndMarkDraftAsync(app);
        var other = app.PathFor("replacement.pdf");
        File.WriteAllBytes(other, ThaiTextSearchTests.BuildPdf(["BT /F 18 Tf 35 350 Td (Replacement file) Tj ET"]));

        pauseRelease = true;
        var confirmation = ConfirmDraftAsync(app);
        try
        {
            await releasing.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(await app.OpenAsync(other));
        }
        finally
        {
            resume.TrySetResult();
            await confirmation;
        }

        Assert.Equal(other, app.Model.DocumentPath);
        Assert.False(app.Model.HasRedactionMarks);
        Assert.Empty(Assert.Single(app.Model.Pages).RedactionMarks);

        async Task PauseReleaseAsync(IPdfDocument document)
        {
            pauseRelease = false;
            await document.DisposeAsync();
            releasing.SetResult();
            await resume.Task;
        }
    }

    private static async Task OpenAndMarkDraftAsync(AppTestHarness app)
    {
        var file = app.PathFor("form-source.pdf");
        File.WriteAllBytes(file, ThaiTextSearchTests.BuildPdf([
            "BT /F 18 Tf 35 350 Td (First test page) Tj ET",
            "BT /F 18 Tf 35 350 Td (Second test page) Tj ET"]));
        Assert.True(await app.OpenAsync(file));
        var page = app.Model.Pages[1];
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.Redact;
        Assert.True(app.Model.BeginPageGesture(page, new(.2, .3)));
        await app.Model.EndPageGesture(new(.4, .4));
        app.Model.CurrentTool = AnnotationTool.FieldText;
        app.Dialogs.Answer(nameof(IDialogService.AskFormField), new FormFieldAnswer("Example field", null, false));
        typeof(MainViewModel).GetMethod("EndFieldGesture", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(app.Model, [page, new NormalizedPoint(.1, .5), new NormalizedPoint(.5, .55), false]);
        Assert.True(app.Model.HasNewFields);
    }

    [Theory]
    [InlineData(.2, "Example field")]
    [InlineData(.7, null)]
    public async Task First_click_requests_focus_only_inside_text_draft(double x, string? expected)
    {
        await using var app = new AppTestHarness();
        await OpenAndMarkDraftAsync(app);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsBusy) && !app.Model.IsBusy)
                finished.TrySetResult();
        };
        Assert.False(app.Model.BeginPageGesture(app.Model.Pages[1], new(x, .52)));
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var page = app.Model.Pages[1];
        if (page.Fields.Count == 0)
            await (Task)typeof(MainViewModel).GetMethod("LoadFormFieldsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(app.Model, [AppTextEditTests.Document(app), page])!;
        var widget = Assert.Single(page.Fields);
        Assert.Equal(expected, app.Model.TakeFieldFocus(widget) ? widget.Field.Name : null);
        Assert.False(app.Model.TakeFieldFocus(widget));
    }

    private static Task ConfirmDraftAsync(AppTestHarness app) =>
        (Task)typeof(MainViewModel).GetMethod("ApplyNewFieldsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(app.Model, null)!;

    [Theory]
    [InlineData("Example form value")]
    [InlineData("ค่าฟอร์มภาษาไทย")]
    public async Task Fill_form_through_viewmodel_save_and_reopen_keeps_value(string value)
    {
        await using var app = new AppTestHarness();
        var source = app.PathFor("form.pdf");
        File.WriteAllBytes(source, PdfFormBuilder.AddFields(File.ReadAllBytes(app.CreatePdf()),
            [new(0, new(.1, .4, .5, .04), PdfNewFieldKind.Text, "Example")]));
        Assert.True(await app.OpenAsync(source));
        // Load through the app's field pipeline, including its edit callback.
        await (Task)typeof(MainViewModel).GetMethod("LoadFormFieldsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(app.Model, [AppTextEditTests.Document(app), app.Model.Pages[0]])!;
        var field = Assert.Single(app.Model.Pages[0].Fields, f => f.Field.Name == "Example");
        field.Text = value;
        Assert.True(app.Model.IsDirty);
        var output = app.PathFor("filled.pdf");
        Assert.True(await app.SaveToAsync(output));
        Assert.True(await app.OpenAsync(output));
        Assert.Equal(value, Assert.Single(await AppTextEditTests.Document(app).GetFormFieldsAsync(0)).Value);
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Theory]
    [InlineData("Example field")]
    [InlineData("ช่องใหม่ภาษาไทย")]
    public async Task New_field_gesture_uses_MainViewModel_Forms_and_saves_real_widget(string name)
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        app.Model.CurrentTool = AnnotationTool.FieldText;
        app.Dialogs.Answer("AskFormField", new FormFieldAnswer(name, null, false));
        // Exercise the Forms partial's gesture endpoint, rather than calling Core.AddFields directly.
        typeof(MainViewModel).GetMethod("EndFieldGesture", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(app.Model, [app.Model.Pages[0], new NormalizedPoint(.1, .5), new NormalizedPoint(.5, .55), false]);
        Assert.True(app.Model.HasNewFields);
        var output = app.PathFor("new-field.pdf");
        Assert.True(await app.SaveToAsync(output));
        Assert.True(await app.OpenAsync(output));
        var field = Assert.Single(await AppTextEditTests.Document(app).GetFormFieldsAsync(0));
        Assert.Equal(name, field.Name);
        Assert.Equal(PdfFormFieldType.Text, field.Type);
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public void RecentFiles_storage_and_clock_scopes_are_isolated_and_preserve_paths_only_format()
    {
        var folder = Directory.CreateTempSubdirectory("yrk-recent-seam-");
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        try
        {
            using var outer = RecentFiles.UseStorage(Path.Combine(folder.FullName, "recent.json"), () => now);
            RecentFiles.Add(@"C:\Example\first.pdf");
            var list = RecentFiles.Items;
            Assert.Equal(now, RecentFiles.UtcNow);
            using (RecentFiles.UseStorage(Path.Combine(folder.FullName, "other.json"), () => now.AddDays(1)))
            {
                Assert.Empty(RecentFiles.Items);
                RecentFiles.Add(@"C:\Example\second.pdf");
                Assert.Equal(now.AddDays(1), RecentFiles.UtcNow);
            }
            Assert.Same(list, RecentFiles.Items);
            Assert.Equal(@"C:\Example\first.pdf", Assert.Single(list).Path);
            Assert.Equal(new[] { @"C:\Example\first.pdf" }, System.Text.Json.JsonSerializer.Deserialize<string[]>(
                File.ReadAllText(Path.Combine(folder.FullName, "recent.json"))));
            using var reload = RecentFiles.UseStorage(Path.Combine(folder.FullName, "recent.json"));
            Assert.Equal(@"C:\Example\first.pdf", Assert.Single(RecentFiles.Items).Path);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task RecentFiles_scope_restores_parent_when_disposed_after_await()
    {
        var folder = Directory.CreateTempSubdirectory("yrk-recent-async-");
        try
        {
            using var parent = RecentFiles.UseStorage(Path.Combine(folder.FullName, "parent.json"));
            RecentFiles.Add(@"C:\Example\parent.pdf");
            var child = RecentFiles.UseStorage(Path.Combine(folder.FullName, "child.json"));
            RecentFiles.Add(@"C:\Example\child.pdf");
            await DisposeInChildContext();
            Assert.Equal(@"C:\Example\parent.pdf", Assert.Single(RecentFiles.Items).Path);
            async Task DisposeInChildContext() { await Task.Yield(); child.Dispose(); }
        }
        finally { folder.Delete(true); }
    }
}
