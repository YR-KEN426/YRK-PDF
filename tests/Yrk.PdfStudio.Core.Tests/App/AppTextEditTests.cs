using System.Reflection;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppTextEditTests
{
    [Theory]
    [InlineData(AnnotationTool.Select)]
    [InlineData(AnnotationTool.Snapshot)]
    [InlineData(AnnotationTool.Highlight)]
    public async Task Choosing_another_tool_right_after_a_line_opens_closes_its_editor(AnnotationTool next)
    {
        // B-046: the line opened just before the tool changed, so its editor never had the keyboard.
        await using var app = new AppTestHarness(wrapOpenedDocument: document =>
        {
            var proxy = DispatchProxy.Create<IPdfDocument, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) =>
                method.Name == nameof(IPdfDocument.GetTextLineAtAsync)
                    ? Task.FromResult<PdfTextLine?>(new(0, "Line", new NormalizedRect(.2, .3, .2, .05), new NormalizedPoint(.2, .3),
                        12, new PdfColor(0, 0, 0), "Arial", false, false))
                    : method.Invoke(document, args);
            return proxy;
        });
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.EditText;
        var page = app.Model.Pages[0];
        var point = new NormalizedPoint(.25, .32);
        Assert.True(app.Model.BeginPageGesture(page, point));
        await app.Model.EndPageGesture(point);
        var opened = Assert.Single(page.TextEdits);
        Assert.True(opened.IsEditing);

        app.Model.CurrentTool = next;

        Assert.False(opened.IsEditing);
        Assert.Empty(page.TextEdits);
        Assert.False(app.Model.HasTextEdits);
    }

    [Theory]
    [InlineData("tool")]
    [InlineData("tool round trip")]
    [InlineData("tab")]
    [InlineData("tab round trip")]
    [InlineData("newer click")]
    public async Task Delayed_text_hit_does_not_open_a_stale_editor(string change)
    {
        var pending = new TaskCompletionSource<PdfTextLine?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var latest = new NormalizedPoint(.4, .6);
        await using var app = new AppTestHarness(wrapOpenedDocument: document =>
        {
            var proxy = DispatchProxy.Create<IPdfDocument, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) =>
                method.Name == nameof(IPdfDocument.GetTextLineAtAsync)
                    ? ((NormalizedPoint)args![1]! == latest ? Task.FromResult<PdfTextLine?>(Line("New line", latest)) : pending.Task)
                    : method.Invoke(document, args);
            return proxy;
        });
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.EditText;
        var page = app.Model.Pages[0];
        var point = new NormalizedPoint(.2, .3);
        Assert.True(app.Model.BeginPageGesture(page, point));
        var delayed = app.Model.EndPageGesture(point);
        Assert.False(delayed.IsCompleted);

        TextEditViewModel? current = null;
        switch (change)
        {
            case "tool":
            case "tool round trip":
                app.Model.CurrentTool = AnnotationTool.Select;
                if (change == "tool round trip") app.Model.CurrentTool = AnnotationTool.EditText;
                break;
            case "tab":
            case "tab round trip":
                app.Model.IsActiveTab = false;
                if (change == "tab round trip") app.Model.IsActiveTab = true;
                break;
            case "newer click":
                Assert.True(app.Model.BeginPageGesture(page, latest));
                await app.Model.EndPageGesture(latest);
                current = Assert.IsType<TextEditViewModel>(app.Model.ActiveTextEdit);
                break;
        }

        pending.SetResult(Line("Old line", point));
        await delayed;

        Assert.Same(current, app.Model.ActiveTextEdit);

        static PdfTextLine Line(string text, NormalizedPoint at) =>
            new(0, text, new NormalizedRect(at.X, at.Y, .2, .05), at, 12, new PdfColor(0, 0, 0), "Arial", false, false);
    }

    [Theory]
    [InlineData("Example added text")]
    [InlineData("ข้อความภาษาไทยทดสอบ")]
    public async Task AddTextCommand_save_and_reopen_keeps_extractable_text(string text)
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        Add(app, text);
        var output = app.PathFor("added.pdf");
        Assert.True(await app.SaveToAsync(output));
        Assert.True(await app.OpenAsync(output));
        Assert.Contains(text, await Document(app).GetPageTextAsync(0));
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Theory]
    [InlineData("Old example words", "New replacement words")]
    [InlineData("ข้อความเก่าตัวอย่าง", "ข้อความใหม่แทนที่")]
    public async Task BeginEditText_replaces_existing_added_text_in_saved_pdf(string oldText, string newText)
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var item = Add(app, oldText);
        app.Model.BeginEditText(item);
        Assert.True(item.IsEditing);
        app.Model.CommitText(item, newText);
        var output = app.PathFor("edited.pdf");
        Assert.True(await app.SaveToAsync(output));
        Assert.True(await app.OpenAsync(output));
        var extracted = await Document(app).GetPageTextAsync(0);
        Assert.Contains(newText, extracted);
        Assert.DoesNotContain(oldText, extracted);
        Assert.Empty(app.Dialogs.Named("ShowError"));
    }

    [Fact]
    public async Task Undo_added_text_removes_it_from_page_and_saved_pdf()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var item = Add(app, "UNDO-EXAMPLE");
        app.Model.UndoCommand.Execute(null);
        Assert.DoesNotContain(item, app.Model.Pages[0].Items);
        var output = app.PathFor("undo.pdf");
        Assert.True(await app.SaveToAsync(output));
        Assert.True(await app.OpenAsync(output));
        Assert.DoesNotContain("UNDO-EXAMPLE", await Document(app).GetPageTextAsync(0));
    }

    private static PlacedItemViewModel Add(AppTestHarness app, string text)
    {
        app.Model.AddTextCommand.Execute(null);
        app.Model.OnPageClicked(app.Model.Pages[0], .2, .6);
        var item = Assert.Single(app.Model.Pages[0].Items);
        app.Model.CommitText(item, text);
        return item;
    }

    internal static IPdfDocument Document(AppTestHarness app) => (IPdfDocument)typeof(MainViewModel)
        .GetField("_document", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app.Model)!;
}
