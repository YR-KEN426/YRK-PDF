using System.Diagnostics;
using System.Reflection;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Testing;
using static Yrk.PdfStudio.Core.Tests.PageReviewTestSupport;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class ReferencePointTests
{
    // Pages are 720 × 720 points: a tenth of a page is 72 pt = 25.4 mm on paper.
    private static readonly NormalizedPoint Origin = new(.2, .6);

    /// <param name="viewports">Per page: left and right edge (points), unit and units per point.</param>
    private static async Task<AppTestHarness> OpenAsync(int pages = 1, int rotation = 0, params (int X0, int X1, string Unit, double Factor)[] viewports)
    {
        var app = new AppTestHarness();
        app.Model.SnapEnabled = false;
        SetUnit(app, "mm");
        var path = app.PathFor("drawing.pdf");
        var document = CosDocument.Load(AppRedactionPageTests.BuildMeasurablePdf(Enumerable.Repeat("0 0 m 9 9 l S", pages).ToArray()));
        foreach (var page in document.GetPages())
        {
            page.Dictionary["MediaBox"] = Box(0, 0, 720, 720);
            page.Dictionary["CropBox"] = null;
            page.Dictionary["Rotate"] = new CosInteger(rotation);
            page.Dictionary["VP"] = viewports.Length == 0 ? null : new CosArray(viewports.Select(v => (CosObject)new CosDictionary()
                .Set("BBox", Box(v.X0, 0, v.X1, 720))
                .Set("Measure", new CosDictionary().Set("Subtype", new CosName("RL")).Set("X", new CosArray([new CosDictionary()
                    .Set("U", CosString.FromText(v.Unit)).Set("C", new CosReal(v.Factor))])))));
        }

        await File.WriteAllBytesAsync(path, CosCompactWriter.Write(document));
        Assert.True(await app.OpenAsync(path));
        return app;

        static CosArray Box(params int[] values) => new(values.Select(v => (CosObject)new CosInteger(v)));
    }

    // Not through the property, which would save the unit in the settings of whoever runs the tests.
    private static void SetUnit(AppTestHarness app, string unit)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MainViewModel).GetField("_measureUnit", hidden)!.SetValue(app.Model, unit);
        typeof(MainViewModel).GetMethod("RefreshReferenceResult", hidden)!.Invoke(app.Model, null);
    }

    private static async Task ClickAsync(AppTestHarness app, int page, NormalizedPoint point, NormalizedPoint? end = null)
    {
        app.Model.BeginPageGesture(app.Model.Pages[page], point);
        if (end is { } to) app.Model.UpdatePageGesture(to);
        await app.Model.EndPageGesture(end ?? point);
    }

    private static async Task SetAsync(AppTestHarness app, int page = 0, NormalizedPoint? point = null)
    {
        app.Model.CurrentTool = AnnotationTool.MeasureOrigin;
        await ClickAsync(app, page, point ?? Origin);
        Assert.True(app.Model.HasReference);
        Assert.Equal(AnnotationTool.MeasureDistance, app.Model.CurrentTool);
    }

    private static async Task ReadsAsync(AppTestHarness app, string expected, NormalizedPoint? point = null, int page = 0)
    {
        if (point is { } p) app.Model.HoverPage(app.Model.Pages[page], p);
        var time = Stopwatch.StartNew();
        while (!app.Model.ReferenceResult.Contains(expected, StringComparison.Ordinal) && time.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(10);
        Assert.Contains(expected, app.Model.ReferenceResult);
    }

    private static async Task DeleteAsync(AppTestHarness app, int page)
    {
        app.Dialogs.Answer(nameof(IDialogService.Confirm), true);
        await app.Model.DeletePagesAsync([page]);
    }

    private static Task StepAsync(AppTestHarness app, bool redo = false) => UndoRedo(app, redo);

    private static void At(AppTestHarness app, int page, double x, double y)
    {
        var point = Assert.Single(app.Model.Pages, p => p.HasReferencePoint);
        Assert.Equal(page, point.Index);
        Assert.Equal(x, point.ReferencePoint!.Value.X, 6);
        Assert.Equal(y, point.ReferencePoint!.Value.Y, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task Coordinates_follow_the_page_as_displayed(int rotation)
    {
        await using var app = await OpenAsync(rotation: rotation);
        await SetAsync(app);
        await ReadsAsync(app, "X 76.20 mm · Y 101.6 mm · distance 127.0 mm (1:1 on paper)", new(.5, .2));
        await ReadsAsync(app, "X -25.40 mm · Y -25.40 mm · distance 35.92 mm", new(.1, .7));
        await ReadsAsync(app, "X 0.000 mm · Y 0.000 mm · distance 0.000 mm", Origin);
        Assert.False(app.Model.IsDirty);
    }

    [Fact]
    public async Task Unit_and_scale_changes_update_the_numbers_at_once()
    {
        await using var app = await OpenAsync();
        await SetAsync(app);
        await ReadsAsync(app, "X 76.20 mm", new(.5, .2));
        app.Model.MeasureScale = app.Model.MeasureScales.Single(s => s.Name == "1:100");
        await ReadsAsync(app, "X 7,620 mm · Y 10,160 mm · distance 12,700 mm (1:100)");
        SetUnit(app, "m");
        await ReadsAsync(app, "X 7.62 m · Y 10.16 m · distance 12.70 m (1:100)");
    }

    [Theory]
    [InlineData("mm", 304.8, "ft", 1, "X 131,674 mm")] // The same real size in other units compares.
    [InlineData("mm", 304.8, "ft", 2, "Cannot compare")]
    [InlineData("", 2, "", 2, "Cannot compare")]
    [InlineData("px", 2, "px", 2, "Cannot compare")]
    public async Task Two_viewports_compare_only_at_the_same_real_scale(string unitA, double factorA, string unitB, double factorB, string expected)
    {
        await using var app = await OpenAsync(viewports: [(0, 300, unitA, factorA), (400, 720, unitB, factorB)]);
        await SetAsync(app);
        await ReadsAsync(app, expected, new(.8, .6));
        await ReadsAsync(app, "Cannot compare", new(.5, .6)); // Between the viewports.
        app.Model.MeasureScale = app.Model.MeasureScales.Single(s => s.Name == "1:1");
        await ReadsAsync(app, "X 152.4 mm", new(.8, .6)); // A chosen scale holds for the whole page.
    }

    [Theory]
    [InlineData("", "X 144.0 mm")]
    [InlineData("px", "X 144.0 px")]
    public async Task One_viewport_without_a_known_unit_reads_like_the_distance_tool(string unit, string expected)
    {
        await using var app = await OpenAsync(viewports: (0, 720, unit, 2));
        await SetAsync(app);
        await ReadsAsync(app, expected, new(.3, .6));
    }

    [Fact]
    public async Task Click_selects_drag_moves_and_delete_removes_with_undo()
    {
        await using var app = await OpenAsync(pages: 2);
        await SetAsync(app);
        await ReadsAsync(app, "another page", new(.5, .5), page: 1);

        await ClickAsync(app, 0, Origin);
        Assert.True(app.Model.Pages[0].IsReferenceSelected);
        await ClickAsync(app, 0, Origin, new(.4, .3));
        At(app, 0, .4, .3);
        app.Model.UndoCommand.Execute(null);
        At(app, 0, .2, .6);
        app.Model.RedoCommand.Execute(null);
        At(app, 0, .4, .3);

        app.Model.BeginPageGesture(app.Model.Pages[0], new(.4, .3));
        app.Model.UpdatePageGesture(new(.9, .9));
        app.Model.CancelPageGesture();
        At(app, 0, .4, .3);

        app.Model.DeleteSelectedCommand.Execute(null);
        Assert.False(app.Model.HasReference);
        Assert.DoesNotContain(app.Model.Pages, p => p.HasReferencePoint);
        Assert.Equal(string.Empty, app.Model.ReferenceResult);
        Assert.NotEqual(string.Empty, app.Model.MeasureResult);
        app.Model.UndoCommand.Execute(null);
        At(app, 0, .4, .3);
        Assert.Equal(string.Empty, app.Model.MeasureResult); // It no longer says "removed".
        app.Model.ClearReferenceCommand.Execute(null);
        Assert.False(app.Model.HasReference);

        app.Model.DeleteSelectedCommand.Execute(null); // Nothing is selected: nothing else happens.
        Assert.False(app.Model.IsDirty);
        await app.Model.CloseTabAsync();
        Assert.Empty(app.Dialogs.Named("AskSaveChanges"));
    }

    [Theory]
    [InlineData("move", 2, .2, .6)]
    [InlineData("rotate", 0, .4, .2)]
    [InlineData("delete other", 0, .2, .6)]
    public async Task Point_stays_with_its_page_through_page_changes(string action, int page, double x, double y)
    {
        await using var app = await OpenAsync(pages: 3);
        var start = action == "delete other" ? 1 : 0;
        await SetAsync(app, start);
        switch (action)
        {
            case "move": await app.Model.MovePagesAsync([0], 2); break;
            case "rotate": await app.Model.RotatePagesAsync([0], 1); break;
            default: await DeleteAsync(app, 0); break;
        }

        At(app, page, x, y);
        await StepAsync(app);
        At(app, start, .2, .6);
        await StepAsync(app, redo: true);
        At(app, page, x, y);
        await ReadsAsync(app, "X 25.40 mm", new(x + .1, y), page);
    }

    [Fact]
    public async Task Deleting_its_page_drops_the_point_and_no_step_puts_it_elsewhere()
    {
        await using var app = await OpenAsync(pages: 3);
        await SetAsync(app, 1);
        await DeleteAsync(app, 1);
        Assert.False(app.Model.HasReference);
        await StepAsync(app);
        Assert.DoesNotContain(app.Model.Pages, p => p.HasReferencePoint);
        Assert.False(app.Model.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task After_a_save_the_point_keeps_its_page_in_later_page_changes()
    {
        await using var app = await OpenAsync(pages: 3);
        await app.Model.RotatePagesAsync([2], 1);
        await SetAsync(app, 2);
        await DeleteAsync(app, 0);
        Assert.True(await app.SaveToAsync(app.PathFor("saved.pdf")));
        At(app, 1, .2, .6);
        await app.Model.MovePagesAsync([1], 0);
        At(app, 0, .2, .6);
        await app.Model.RotatePagesAsync([0], 1);
        At(app, 0, .4, .2);
    }

    [Fact]
    public async Task A_moved_page_keeps_its_own_scale()
    {
        await using var app = await OpenAsync(pages: 2, viewports: (0, 720, "mm", 10));
        var path = app.PathFor("two-scales.pdf");
        var document = CosDocument.Load(await File.ReadAllBytesAsync(app.Model.DocumentPath!));
        document.GetPages()[1].Dictionary["VP"] = null;
        await File.WriteAllBytesAsync(path, CosCompactWriter.Write(document));
        Assert.True(await app.OpenAsync(path));
        await SetAsync(app);
        await ReadsAsync(app, "X 720.0 mm", new(.3, .6)); // The scales of the file as opened are read now.
        await app.Model.MovePagesAsync([0], 1);
        await ReadsAsync(app, "X 720.0 mm", new(.3, .6), page: 1);
        await StepAsync(app);
        await ReadsAsync(app, "X 720.0 mm", new(.3, .6));
    }

    [Fact]
    public async Task A_turned_page_turns_its_scale_areas()
    {
        await using var app = await OpenAsync(viewports: (0, 360, "mm", 10));
        await SetAsync(app);
        await ReadsAsync(app, "X 720.0 mm", new(.3, .6));
        await app.Model.RotatePagesAsync([0], 1); // The left half is the top half now.
        await ReadsAsync(app, "X 2,880 mm", new(.8, .2));
        await ReadsAsync(app, "Cannot compare", new(.4, .8));
    }

    [Fact]
    public async Task Nothing_is_compared_outside_the_only_scale_area()
    {
        await using var app = await OpenAsync(viewports: (360, 720, "mm", 10));
        await SetAsync(app);
        await ReadsAsync(app, "Cannot compare", new(.3, .6));
    }

    [Fact]
    public async Task Undo_after_trimming_does_not_bring_an_old_point_back()
    {
        await using var app = await OpenAsync();
        await SetAsync(app);
        await SetAsync(app, point: new(.5, .5));
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MainViewModel).GetMethod("ForgetReference", hidden)!.Invoke(app.Model, null); // As trimming and straightening do.
        app.Model.UndoCommand.Execute(null);
        app.Model.UndoCommand.Execute(null);
        Assert.False(app.Model.HasReference);
        app.Model.RedoCommand.Execute(null);
        Assert.False(app.Model.HasReference);
    }

    [Fact]
    public async Task Selecting_the_point_or_a_comment_leaves_the_other_so_Delete_takes_the_right_one()
    {
        await using var app = await OpenAsync();
        app.Model.IsActiveTab = true;
        app.Model.CurrentTool = AnnotationTool.Rectangle;
        await ClickAsync(app, 0, new(.6, .1), new(.8, .3));
        var comment = Assert.Single(app.Model.Comments);
        await SetAsync(app);
        app.Model.SelectedComment = comment;
        await ClickAsync(app, 0, Origin);
        Assert.True(app.Model.Pages[0].IsReferenceSelected);
        Assert.Null(app.Model.SelectedComment);
        app.Model.SelectedComment = comment;
        Assert.False(app.Model.Pages[0].IsReferenceSelected);
        await ClickAsync(app, 0, Origin);
        app.Model.DeleteSelectedCommand.Execute(null);
        Assert.False(app.Model.HasReference);
        Assert.Single(app.Model.Comments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reopening_the_same_pages_never_leaves_the_point_on_an_old_page(bool keepVersions)
    {
        await using var app = await OpenAsync();
        await SetAsync(app);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MainViewModel).GetField("_keepVersions", hidden)!.SetValue(app.Model, keepVersions); // As unlocking as the owner does.
        Assert.True(await (Task<bool>)typeof(MainViewModel).GetMethod("ReplaceDocumentAsync", hidden)!
            .Invoke(app.Model, [app.Model.DocumentPath!, null, null, keepVersions, null, null, true, null])!);
        typeof(MainViewModel).GetField("_keepVersions", hidden)!.SetValue(app.Model, false);
        Assert.Equal(keepVersions, app.Model.HasReference);
        if (keepVersions) At(app, 0, .2, .6);
        else Assert.DoesNotContain(app.Model.Pages, p => p.HasReferencePoint);
    }

    [Fact]
    public async Task An_edit_that_reopens_the_pages_keeps_the_point_and_so_do_undo_and_redo()
    {
        await using var app = await OpenAsync(pages: 2);
        await app.Model.RotatePagesAsync([1], 1);
        await SetAsync(app, 1);
        var apply = typeof(MainViewModel).GetMethod("ApplyNowAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)apply.Invoke(app.Model, ["Working", "Done", ErrorCatalog.EditUndo, new Func<bool>(() => true), null, false])!;
        Assert.Empty(app.Dialogs.Named("ShowError"));
        At(app, 1, .2, .6);
        await StepAsync(app);
        At(app, 1, .2, .6);
        await StepAsync(app, redo: true);
        At(app, 1, .2, .6);
        await app.Model.RotatePagesAsync([1], 1);
        At(app, 1, .4, .2);
    }

    [Fact]
    public void Measurements_can_start_and_be_corrected_at_the_point() => Sta.Run(() =>
    {
        using var wpf = new WpfTestApp("en"); // Dragging a line reads the keyboard (Shift).
        WpfTestApp.Await(MeasureFromThePointAsync());
        Assert.Empty(wpf.Errors);
        return true;
    });

    private static async Task MeasureFromThePointAsync()
    {
        await using var app = await OpenAsync();
        await SetAsync(app);
        await ClickAsync(app, 0, Origin, new(.6, .6));
        var line = Assert.Single(app.Model.Pages[0].Measurements);
        typeof(MainViewModel).GetMethod("SelectMeasurement", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app.Model, [line]);
        await ClickAsync(app, 0, Origin, new(.3, .5));
        Assert.Equal(new NormalizedPoint(.3, .5), Assert.Single(app.Model.Pages[0].Measurements).Points[0]);
        At(app, 0, .2, .6);

        app.Model.CurrentTool = AnnotationTool.MeasureArea;
        await ClickAsync(app, 0, Origin);
        Assert.False(app.Model.Pages[0].IsReferenceSelected);
        var draft = (List<NormalizedPoint>)typeof(MainViewModel).GetField("_draftPoints", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app.Model)!;
        Assert.Equal(Origin, Assert.Single(draft));
    }

    [Fact]
    public async Task Opening_another_file_forgets_the_point()
    {
        await using var app = await OpenAsync();
        await SetAsync(app);
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        Assert.False(app.Model.HasReference);
        Assert.Equal(string.Empty, app.Model.ReferenceResult);
    }
}
