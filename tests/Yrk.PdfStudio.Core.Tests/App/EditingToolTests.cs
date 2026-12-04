using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class EditingToolTests
{
    private static readonly NormalizedPoint Start = new(0.2, 0.7);
    private static readonly NormalizedPoint End = new(0.5, 0.8);

    [Fact]
    public void Window_consumes_escape_only_while_an_editing_tool_is_active()
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(Loc.English);
            var app = new AppTestHarness();
            var window = new MainWindow(app.Model, () => throw new NotSupportedException());
            try
            {
                var handle = new WindowInteropHelper(window).EnsureHandle();
                var source = HwndSource.FromHwnd(handle)!;
                var opening = app.OpenAsync(app.CreatePdf());
                WpfTestApp.Await(opening);
                Assert.True(opening.Result);
                var searchBox = Assert.IsAssignableFrom<UIElement>(window.FindName("SearchBox"));

                app.Model.CurrentTool = AnnotationTool.Rectangle;
                Assert.True(PressEscape().Handled);
                Assert.Equal(AnnotationTool.Select, app.Model.CurrentTool);
                Assert.False(PressEscape().Handled); // The original handler can now receive Escape.
                Assert.True(app.Model.HasDocument);
                Assert.Empty(wpf.Errors);

                KeyEventArgs PressEscape()
                {
                    var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent,
                    };
                    searchBox.RaiseEvent(key);
                    return key;
                }
            }
            finally
            {
                window.Close();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
    }

    [Theory]
    [InlineData(AnnotationTool.Pen)]
    [InlineData(AnnotationTool.Rectangle)]
    [InlineData(AnnotationTool.Ellipse)]
    [InlineData(AnnotationTool.Arrow)]
    [InlineData(AnnotationTool.Line)]
    public void Escape_releases_drawing_tool_and_mouse_up_does_not_commit(AnnotationTool tool)
    {
        Sta.Run(() =>
        {
            var app = new AppTestHarness();
            try
            {
                var opening = app.OpenAsync(app.CreatePdf());
                WpfTestApp.Await(opening);
                Assert.True(opening.Result);
                var model = app.Model;
                var page = model.Pages[0];
                model.CurrentTool = tool;
                Assert.True(model.BeginPageGesture(page, Start));
                model.UpdatePageGesture(End);
                Assert.NotNull(page.Preview);

                Assert.True(model.TryCancelEditingTool());
                Assert.Equal(AnnotationTool.Select, model.CurrentTool);
                Assert.Null(page.Preview);
                WpfTestApp.Await(model.EndPageGesture(End));
                Assert.Empty(model.Comments);
                Assert.False(model.UndoCommand.CanExecute(null));
                Assert.False(model.TryCancelEditingTool());

                model.CurrentTool = tool;
                Assert.True(model.TryCancelEditingTool()); // A selected tool without a drag also consumes Escape.
                Assert.Equal(AnnotationTool.Select, model.CurrentTool);
                return true;
            }
            finally
            {
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Escape_cancels_signature_and_amount_words_placement(bool signature)
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var model = app.Model;
        model.CurrentTool = AnnotationTool.Arrow;
        if (signature)
        {
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            image.Freeze();
            model.PlaceSignatureCommand.Execute(new SavedSignature("test", SignatureArt.FromImage(image)));
        }
        else
        {
            app.Dialogs.Answer(nameof(IDialogService.AskAmountWords), "One hundred baht");
            model.AmountWordsCommand.Execute(null);
        }

        Assert.True(model.IsPlacing);
        Assert.True(model.TryCancelEditingTool());
        Assert.False(model.IsPlacing);
        Assert.Equal(AnnotationTool.Select, model.CurrentTool);
        var page = model.Pages[0];
        model.OnPageClicked(page, End.X, End.Y);
        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task Toolbar_changes_selected_drawing_and_undo_redo_restores_its_style()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var model = app.Model;
        model.CurrentTool = AnnotationTool.Ellipse;
        var page = model.Pages[0];
        Assert.True(model.BeginPageGesture(page, Start));
        await model.EndPageGesture(End);
        model.CurrentTool = AnnotationTool.Select;
        model.SelectedComment = Assert.Single(model.Comments);
        var id = model.SelectedComment.Annotation.Id;
        var original = model.SelectedComment.Annotation.DrawingStyle!.Value;
        var blue = MainViewModel.Palette[2];
        var recolored = original with { Color = new PdfColor(blue.R, blue.G, blue.B) };
        var thicker = recolored with { Width = 4 };

        model.SetColorCommand.Execute(blue);
        await model.DrawingStyleChangeTask;
        AssertStyle(recolored);
        model.StrokeWidth = 4;
        await model.DrawingStyleChangeTask;
        AssertStyle(thicker);

        model.UndoCommand.Execute(null);
        await model.DrawingStyleChangeTask;
        AssertStyle(recolored);
        model.UndoCommand.Execute(null);
        await model.DrawingStyleChangeTask;
        AssertStyle(original);
        model.RedoCommand.Execute(null);
        await model.DrawingStyleChangeTask;
        AssertStyle(recolored);
        model.RedoCommand.Execute(null);
        await model.DrawingStyleChangeTask;
        AssertStyle(thicker);

        void AssertStyle(PdfDrawingStyle style)
        {
            var selected = Assert.IsType<CommentViewModel>(model.SelectedComment);
            Assert.Equal(id, selected.Annotation.Id);
            Assert.Equal(style, selected.Annotation.DrawingStyle);
            Assert.Equal(Color.FromRgb(style.Color.R, style.Color.G, style.Color.B), Assert.IsType<SolidColorBrush>(selected.Brush).Color);
        }
    }

    [Theory]
    [InlineData(PdfAnnotationKind.Ink, PdfInkKind.Line, "Line", "เส้น")]
    [InlineData(PdfAnnotationKind.Ink, PdfInkKind.Arrow, "Arrow", "ลูกศร")]
    [InlineData(PdfAnnotationKind.Ink, PdfInkKind.Pen, "Pen", "ปากกา")]
    [InlineData(PdfAnnotationKind.Square, PdfInkKind.Pen, "Rectangle", "สี่เหลี่ยม")]
    [InlineData(PdfAnnotationKind.Circle, PdfInkKind.Pen, "Ellipse", "วงรี")]
    public void Comment_labels_are_localized(PdfAnnotationKind kind, PdfInkKind inkKind, string english, string thai)
    {
        var previous = Loc.Language;
        try
        {
            var annotation = new PdfAnnotation(0, 0, "", kind, default, null, "", "", "") { InkKind = inkKind };
            var comment = new CommentViewModel(annotation);
            Loc.Language = Loc.English;
            Assert.Equal(english, comment.KindLabel);
            Loc.Language = Loc.Thai;
            Assert.Equal(thai, comment.KindLabel);
        }
        finally
        {
            Loc.Language = previous;
        }
    }

    [Theory]
    [InlineData(180, 160, -30, -30)]
    [InlineData(-50, 5, 70, 15)]
    [InlineData(50, 90, 0, 0)]
    public void Floating_actions_stay_in_the_visible_viewport(double x, double y, double dx, double dy)
    {
        var viewport = new Rect(20, 20, 200, 130);
        var bar = new Rect(x, y, 70, 20);
        var offset = MainWindow.ClampItemActionsOffset(bar, viewport);
        Assert.Equal(new Vector(dx, dy), offset);
        bar.Offset(offset);
        Assert.True(viewport.Contains(bar));
    }

    [Fact]
    public async Task Long_amount_words_fit_the_page_at_its_bottom_right_corner()
    {
        await using var app = new AppTestHarness();
        Assert.True(await app.OpenAsync(app.CreatePdf()));
        var model = app.Model;
        var words = string.Concat(Enumerable.Repeat("เก้าล้านเก้าแสนเก้าหมื่นเก้าพันเก้าร้อยเก้าสิบเก้า", 5)) + "บาทถ้วน";
        app.Dialogs.Answer(nameof(IDialogService.AskAmountWords), words);
        model.AmountWordsCommand.Execute(null);
        var page = model.Pages[0];
        model.OnPageClicked(page, 0.99, 0.99);

        var item = Assert.Single(page.Items);
        Assert.Equal(words, item.Text);
        Assert.InRange(item.Bounds.X + item.Bounds.Width, 0.99, 1);
        Assert.InRange(item.Bounds.Y + item.Bounds.Height, 0.97, 1);
        Assert.Equal(item.Width, item.TextEditorMaxWidth);
        Assert.InRange(TextRendering.Measure(item.Text, item.Style).Width, 0, page.WidthPoints + 0.01);
    }
}
