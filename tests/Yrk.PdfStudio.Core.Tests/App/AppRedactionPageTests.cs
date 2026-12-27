using System.Reflection;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Security;
using static Yrk.PdfStudio.Core.Tests.PageReviewTestSupport;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class AppRedactionPageTests
{
    private const string Secret = "Secret target";
    private const string PublicText = "Public text";
    private static readonly NormalizedRect Original = new(.08, .08, .6, .08); // Wide enough to cover every glyph of the text, so the page is not turned into an image.
    private static readonly NormalizedRect Clockwise = new(.84, .08, .08, .6);

    [Theory]
    [InlineData("delete", 1)]
    [InlineData("rotate", 2)]
    [InlineData("move", 1)]
    [InlineData("insert", 3)]
    public async Task Mark_follows_its_page_through_other_page_changes_and_applies_to_that_page(string action, int index)
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        var oldPage = app.Model.Pages[2];
        var mark = await MarkAsync(app, 2, Original);

        switch (action)
        {
            case "delete": await DeleteAsync(app, 0); break;
            case "rotate": await app.Model.RotatePagesAsync([0], 1); break;
            case "move": await app.Model.MovePagesAsync([0], 2); break;
            case "insert":
                app.Dialogs.Answer(nameof(IDialogService.PickPdfFile), WritePdf(app, "insert.pdf", Drawing("Inserted page")));
                await app.Model.InsertPagesFromFileAsync(0);
                break;
        }

        Assert.NotSame(oldPage, app.Model.Pages[index]);
        Assert.Empty(oldPage.RedactionMarks);
        AssertOnlyMark(app, mark, index, Original);
        await StepAsync(app);
        AssertOnlyMark(app, mark, 2, Original);
        await StepAsync(app, redo: true);
        AssertOnlyMark(app, mark, index, Original);
        await AssertAppliedAsync(app, index);
    }

    [Theory]
    [InlineData(1, .84, .08, .08, .6)]
    [InlineData(2, .32, .84, .6, .08)]
    [InlineData(3, .08, .32, .08, .6)]
    [InlineData(-1, .08, .32, .08, .6)]
    public async Task Rotated_mark_redacts_the_same_text(int turns, double x, double y, double width, double height)
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        var mark = await MarkAsync(app, 2, Original);

        await app.Model.RotatePagesAsync([2], turns);

        AssertOnlyMark(app, mark, 2, new(x, y, width, height));
        await AssertAppliedAsync(app, 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mark_created_on_a_rotated_page_tracks_its_content_after_another_rotation(bool fromSearch)
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        await app.Model.RotatePagesAsync([2], 1);
        RedactionMarkViewModel mark;
        if (fromSearch)
        {
            app.Model.SearchText = Secret;
            await app.Model.MarkSearchResultsCommand.ExecuteAsync(null);
            mark = Assert.Single(app.Model.Pages[2].RedactionMarks);
        }
        else mark = await MarkAsync(app, 2, Clockwise);

        await app.Model.RotatePagesAsync([2], -1);

        if (!fromSearch) AssertOnlyMark(app, mark, 2, Original);
        else Assert.Same(mark, Assert.Single(app.Model.Pages[2].RedactionMarks));
        await AssertAppliedAsync(app, 2);
    }

    [Fact]
    public async Task Undo_and_redo_of_page_deletion_park_and_restore_the_same_mark()
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        var removed = app.Model.Pages[2];
        var mark = await MarkAsync(app, 2, Original);

        await DeleteAsync(app, 2);
        Assert.Empty(removed.RedactionMarks);
        AssertUnmarked(app);
        await StepAsync(app);
        AssertOnlyMark(app, mark, 2, Original);
        await StepAsync(app, redo: true);
        AssertUnmarked(app);
        await StepAsync(app);
        AssertOnlyMark(app, mark, 2, Original);
        await StepAsync(app);
        AssertUnmarked(app);
    }

    [Fact]
    public async Task Undo_and_redo_interleave_mark_edits_and_rotation_without_duplicates()
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        var mark = await MarkAsync(app, 2, Original);

        await app.Model.RotatePagesAsync([2], 1);
        AssertOnlyMark(app, mark, 2, Clockwise);
        await StepAsync(app);
        AssertOnlyMark(app, mark, 2, Original);
        await StepAsync(app);
        AssertUnmarked(app);
        await StepAsync(app, redo: true);
        AssertOnlyMark(app, mark, 2, Original);
        await StepAsync(app, redo: true);
        AssertOnlyMark(app, mark, 2, Clockwise);

        app.Model.RemoveRedactionMarkCommand.Execute(mark);
        AssertUnmarked(app);
        await app.Model.RotatePagesAsync([2], -1);
        await StepAsync(app);
        AssertUnmarked(app);
        await StepAsync(app);
        AssertOnlyMark(app, mark, 2, Clockwise);
        app.Model.ClearRedactionMarksCommand.Execute(null);
        AssertUnmarked(app);
        await StepAsync(app);
        AssertOnlyMark(app, mark, 2, Clockwise);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Partial_page_tool_failure_parks_marks_when_page_identities_are_unknown(int deletedIndex)
    {
        await using var app = new AppTestHarness(wrapOpenedDocument: document =>
        {
            var proxy = DispatchProxy.Create<IPdfDocument, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) =>
                method.Name == nameof(IPdfDocument.DeletePagesAsync) ? DeleteOneThenFailAsync(document) : method.Invoke(document, args);
            return proxy;
        });
        await OpenMarkedDocumentAsync(app);
        var oldPage = app.Model.Pages[0];
        await MarkAsync(app, 0, Original);
        var removed = await MarkAsync(app, 2, Original);

        await DeleteAsync(app, deletedIndex, 1);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Equal(2, app.Model.Pages.Count);
        Assert.Contains(deletedIndex == 0 ? "Page two" : "Page one", await Document(app).GetPageTextAsync(0));
        Assert.Empty(oldPage.RedactionMarks);
        Assert.Empty(removed.Page.RedactionMarks);
        AssertUnmarked(app);
        await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.PickSavePdfFile)));
        await app.Model.RotatePagesAsync([1], 1);
        AssertUnmarked(app);
        // The pages have new identities: a new mark follows its page, and no old mark comes back.
        var fresh = await MarkAsync(app, 0, Original);
        await app.Model.MovePagesAsync([0], 1);
        AssertOnlyMark(app, fresh, 1, Original);

        async Task DeleteOneThenFailAsync(IPdfDocument document)
        {
            await document.DeletePagesAsync([deletedIndex]);
            throw new PdfException("Simulated failure after removing one page.");
        }
    }

    [Fact]
    public async Task Partial_rotation_failure_turns_only_the_marks_on_pages_that_turned()
    {
        await using var app = new AppTestHarness(wrapOpenedDocument: document =>
        {
            var proxy = DispatchProxy.Create<IPdfDocument, SignatureSecurityTests.TestProxy>();
            ((SignatureSecurityTests.TestProxy)(object)proxy).Handle = (method, args) =>
                method.Name == nameof(IPdfDocument.RotatePagesAsync)
                    ? RotateUntilLastPageAsync(document, (IReadOnlyList<int>)args![0]!, (int)args[1]!) : method.Invoke(document, args);
            return proxy;
        });
        await OpenMarkedDocumentAsync(app);
        var turned = await MarkAsync(app, 0, Original);
        var failed = await MarkAsync(app, 2, Original);

        await app.Model.RotatePagesAsync([0, 2], 1);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        Assert.Same(turned, Assert.Single(app.Model.Pages[0].RedactionMarks));
        Assert.Equal(Clockwise.X, turned.Bounds.X, 10);
        Assert.Equal(Clockwise.Height, turned.Bounds.Height, 10);
        Assert.Same(failed, Assert.Single(app.Model.Pages[2].RedactionMarks));
        Assert.Equal(Original.X, failed.Bounds.X, 10);
        Assert.Equal(Original.Height, failed.Bounds.Height, 10);

        static async Task RotateUntilLastPageAsync(IPdfDocument document, IReadOnlyList<int> pages, int turns)
        {
            foreach (var page in pages)
            {
                if (page == 2) throw new PdfException("Simulated failure on the last page.");
                await document.RotatePagesAsync([page], turns);
            }
        }
    }

    [Fact]
    public async Task Form_version_undo_and_redo_keep_marks_and_restore_their_rotation()
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        var mark = await MarkAsync(app, 2, Original);

        await ReviewP2aVersionReadingMarksTests.EditForm(app, "First field");
        var confirmed = Assert.Single(app.Model.Pages[2].RedactionMarks);
        await app.Model.RotatePagesAsync([2], 1);
        await ReviewP2aVersionReadingMarksTests.EditForm(app, "Second field");
        await StepAsync(app);

        Assert.Single(await Document(app).GetFormFieldsAsync(0));
        AssertOnlyMark(app, confirmed, 2, Original);
        await StepAsync(app, redo: true);
        Assert.Equal(2, (await Document(app).GetFormFieldsAsync(0)).Count);
        AssertOnlyMark(app, mark, 2, Clockwise);
    }

    [Fact]
    public async Task Undoing_form_version_with_an_inserted_page_does_not_reuse_its_mark_identity()
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        await ReviewP2aVersionReadingMarksTests.EditForm(app, "First field");
        app.Dialogs.Answer(nameof(IDialogService.PickPdfFile), WritePdf(app, "first.pdf", Drawing("First inserted page")));
        await app.Model.InsertPagesFromFileAsync(1);
        var mark = await MarkAsync(app, 1, Original);
        await ReviewP2aVersionReadingMarksTests.EditForm(app, "Second field");
        AssertOnlyMark(app, mark, 1, Original);

        await StepAsync(app);
        Assert.Equal(3, app.Model.Pages.Count);
        AssertUnmarked(app);
        await StepAsync(app, redo: true);
        Assert.Equal(4, app.Model.Pages.Count);
        AssertOnlyMark(app, mark, 1, Original);
        await StepAsync(app);
        AssertUnmarked(app);
        app.Dialogs.Answer(nameof(IDialogService.PickPdfFile), WritePdf(app, "second.pdf", Drawing("Second inserted page")));
        await app.Model.InsertPagesFromFileAsync(1);

        Assert.Contains("Second inserted page", await Document(app).GetPageTextAsync(1));
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        AssertUnmarked(app);
    }

    [Fact]
    public async Task Owner_unlock_keeps_a_parked_mark_until_undo_restores_its_page()
    {
        await using var app = new AppTestHarness();
        var path = WritePdf(app, "protected.pdf", Drawing("Page one"), Drawing("Page two"));
        File.WriteAllBytes(path, PdfSecurity.Protect(File.ReadAllBytes(path),
            new PdfProtection("reader", "owner", PdfPermissions.All & ~PdfPermissions.Print)));
        app.Dialogs.Answer(nameof(IDialogService.PromptPassword), "reader");
        Assert.True(await app.OpenAsync(path));
        Assert.False(Document(app).Permissions.HasFlag(PdfPermissions.Print));
        var mark = await MarkAsync(app, 0, Original);
        app.Dialogs.Answer(nameof(IDialogService.ConfirmPassword), "reader");
        await DeleteAsync(app, 0);
        AssertUnmarked(app);

        app.Dialogs.Answer(nameof(IDialogService.AskOwnerPassword), "owner");
        app.Dialogs.Answer(nameof(IDialogService.AskPrint), (object?)null);
        await app.Model.PrintCommand.ExecuteAsync(null);

        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskOwnerPassword)));
        Assert.Single(app.Dialogs.Named(nameof(IDialogService.AskPrint)));
        Assert.Equal(PdfPermissions.All, Document(app).Permissions);
        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        AssertUnmarked(app);
        await StepAsync(app);
        Assert.Contains("Page one", await Document(app).GetPageTextAsync(0));
        AssertOnlyMark(app, mark, 0, Original);
    }

    [Fact]
    public async Task Opening_another_file_clears_live_and_parked_marks_and_rotation()
    {
        await using var app = new AppTestHarness();
        await OpenMarkedDocumentAsync(app);
        await app.Model.RotatePagesAsync([0], 1);
        await MarkAsync(app, 0, Clockwise);
        var removed = await MarkAsync(app, 2, Original);
        await DeleteAsync(app, 2);
        Assert.True(app.Model.HasRedactionMarks);
        Assert.Empty(removed.Page.RedactionMarks);

        await OpenMarkedDocumentAsync(app, "replacement.pdf");

        AssertUnmarked(app);
        Assert.False(app.Model.UndoCommand.CanExecute(null));
        await app.Model.RotatePagesAsync([0], 1);
        AssertUnmarked(app);
        var newMark = await MarkAsync(app, 0, Clockwise);
        await app.Model.RotatePagesAsync([0], -1);
        AssertOnlyMark(app, newMark, 0, Original);
    }

    // Fonts with known widths: the redactor removes their glyphs piece by piece instead of turning the page into an image.
    internal static byte[] BuildMeasurablePdf(string[] drawings)
    {
        var document = new CosNewDocument();
        var pages = document.Reserve();
        var font = new CosDictionary().Set("Type", new CosName("Font")).Set("Subtype", new CosName("Type1"))
            .Set("BaseFont", new CosName("Helvetica")).Set("FirstChar", new CosInteger(32)).Set("LastChar", new CosInteger(126))
            .Set("Widths", new CosArray(Enumerable.Range(32, 95).Select(_ => new CosInteger(600))));
        var fontRef = document.Add(font);
        var kids = drawings.Select(drawing => document.Add(new CosDictionary().Set("Type", new CosName("Page"))
            .Set("Parent", pages).Set("MediaBox", CosArray.FromNumbers(0, 0, 300, 400))
            .Set("Resources", new CosDictionary().Set("Font", new CosDictionary().Set("F", fontRef)))
            .Set("Contents", document.Add(CosPageEdit.Stream(System.Text.Encoding.ASCII.GetBytes(drawing)))))).ToArray();
        document.Set(pages, new CosDictionary().Set("Type", new CosName("Pages"))
            .Set("Count", new CosInteger(kids.Length)).Set("Kids", new CosArray(kids)));
        return document.Build(document.Add(new CosDictionary().Set("Type", new CosName("Catalog")).Set("Pages", pages)));
    }

    private static string Drawing(string text) => $"BT /F 18 Tf 35 350 Td ({text}) Tj ET";

    private static string WritePdf(AppTestHarness app, string name, params string[] pages)
    {
        var path = app.PathFor(name);
        File.WriteAllBytes(path, BuildMeasurablePdf(pages));
        return path;
    }

    private static async Task OpenMarkedDocumentAsync(AppTestHarness app, string name = "source.pdf") =>
        Assert.True(await app.OpenAsync(WritePdf(app, name, Drawing("Page one"), Drawing("Page two"),
            Drawing(Secret) + $" BT /F 18 Tf 130 120 Td ({PublicText}) Tj ET")));

    private static async Task<RedactionMarkViewModel> MarkAsync(AppTestHarness app, int pageIndex, NormalizedRect bounds)
    {
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.Redact;
        var page = app.Model.Pages[pageIndex];
        Assert.True(app.Model.BeginPageGesture(page, new(bounds.X, bounds.Y)));
        await app.Model.EndPageGesture(new(bounds.X + bounds.Width, bounds.Y + bounds.Height));
        return Assert.Single(page.RedactionMarks);
    }

    private static async Task DeleteAsync(AppTestHarness app, params int[] indices)
    {
        app.Dialogs.Answer(nameof(IDialogService.Confirm), true);
        await app.Model.DeletePagesAsync(indices);
    }

    private static async Task StepAsync(AppTestHarness app, bool redo = false)
    {
        Assert.True((redo ? app.Model.RedoCommand : app.Model.UndoCommand).CanExecute(null));
        await UndoRedo(app, redo);
    }

    private static void AssertOnlyMark(AppTestHarness app, RedactionMarkViewModel mark, int index, NormalizedRect bounds)
    {
        Assert.True(app.Model.HasRedactionMarks);
        Assert.Same(mark, Assert.Single(app.Model.Pages.SelectMany(page => page.RedactionMarks)));
        var page = app.Model.Pages[index];
        Assert.Same(mark, Assert.Single(page.RedactionMarks));
        Assert.Same(page, mark.Page);
        Assert.Equal(bounds.X, mark.Bounds.X, 10);
        Assert.Equal(bounds.Y, mark.Bounds.Y, 10);
        Assert.Equal(bounds.Width, mark.Bounds.Width, 10);
        Assert.Equal(bounds.Height, mark.Bounds.Height, 10);
    }

    private static void AssertUnmarked(AppTestHarness app)
    {
        Assert.False(app.Model.HasRedactionMarks);
        Assert.All(app.Model.Pages, page => Assert.Empty(page.RedactionMarks));
    }

    private static async Task AssertAppliedAsync(AppTestHarness app, int pageIndex)
    {
        var before = await Document(app).GetPageTextAsync(pageIndex);
        Assert.Contains(Secret, before);
        Assert.Contains(PublicText, before);
        var path = app.PathFor("redacted.pdf");
        app.Dialogs.Answer(nameof(IDialogService.Confirm), true);
        app.Dialogs.Answer(nameof(IDialogService.PickSavePdfFile), path);
        await app.Model.ApplyRedactionsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Named(nameof(IDialogService.ShowError)));
        await using var output = await app.Engine.OpenAsync(path);
        var after = await output.GetPageTextAsync(pageIndex);
        Assert.DoesNotContain(Secret, after);
        Assert.Contains(PublicText, after);
    }
}
