using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class EditingToolTests
{
    private static readonly NormalizedPoint Start = new(0.2, 0.7);
    private static readonly NormalizedPoint End = new(0.5, 0.8);

    [Theory]
    [InlineData(Loc.English, "Click on a line of text to edit it")]
    [InlineData(Loc.Thai, "คลิกที่บรรทัดข้อความเพื่อแก้ไข")]
    public void Edit_text_opens_a_line_on_each_document_tab(string language, string noTextStatus)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(language);
            var first = new AppTestHarness();
            var second = new AppTestHarness();
            var window = new MainWindow(first.Model, () => second.Model);
            try
            {
                var firstPath = first.CreatePdf();
                WpfTestApp.Await(window.OpenInTabAsync(firstPath));
                var editTab = Assert.IsType<RadioButton>(window.FindName("EditTab"));
                editTab.IsChecked = true;
                Assert.Equal(AnnotationTool.EditText, first.Model.CurrentTool);

                WpfTestApp.Await(window.OpenInTabAsync(second.CreatePdf()));
                Assert.True(editTab.IsChecked);
                var model = Assert.IsType<MainViewModel>(window.DataContext);
                Assert.Same(second.Model, model);
                ClickPage(model, new NormalizedPoint(.8, .8));
                Assert.Null(model.ActiveTextEdit);
                Assert.Equal(noTextStatus, model.StatusMessage);
                AssertLineOpens(model);

                WpfTestApp.Await(window.OpenInTabAsync(firstPath)); // Select the existing tab.
                Assert.Same(first.Model, window.DataContext);
                AssertLineOpens(first.Model);
            }
            finally
            {
                window.Close();
                WpfTestApp.Await(second.DisposeAsync().AsTask());
                WpfTestApp.Await(first.DisposeAsync().AsTask());
            }
            return true;
        });

        static void AssertLineOpens(MainViewModel model)
        {
            ClickPage(model, new NormalizedPoint(95d / 595, (842d - 767) / 842));
            var edit = Assert.IsType<TextEditViewModel>(model.ActiveTextEdit);
            Assert.True(edit.IsEditing);
            Assert.Equal("Monthly report", edit.Text);
        }

        static void ClickPage(MainViewModel model, NormalizedPoint point)
        {
            var page = Assert.Single(model.Pages);
            var select = model.TrySelectSavedItemAsync(page, point.X, point.Y);
            WpfTestApp.Await(select);
            Assert.False(select.Result);
            Assert.True(model.BeginPageGesture(page, point));
            WpfTestApp.Await(model.EndPageGesture(point));
        }
    }

    [Theory]
    [InlineData("th", AnnotationTool.Note, "ชื่อผู้เขียนความคิดเห็น", "ชื่อนี้จะถูกบันทึกลงในไฟล์ PDF พร้อมความคิดเห็นและรูปวาด ผู้ที่ได้รับไฟล์จะเห็นชื่อนี้ ปล่อยว่างเพื่อใช้ชื่อบัญชี Windows")]
    [InlineData("en", AnnotationTool.Rectangle, "Comment author name", "This name is saved in the PDF with your comments and drawings, and anyone who receives the file can see it. Leave it blank to use your Windows account name.")]
    public void Comment_author_setting_applies_to_new_annotations_only(string language, AnnotationTool tool, string label, string help)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(language);
            var app = new AppTestHarness();
            try
            {
                var opening = app.OpenAsync(app.CreatePdf());
                WpfTestApp.Await(opening);
                Assert.True(opening.Result);
                var model = app.Model;
                var page = model.Pages[0];

                string AddAnnotation()
                {
                    var ids = model.Comments.Select(comment => comment.Annotation.Id).ToHashSet();
                    model.CurrentTool = tool;
                    Assert.True(model.BeginPageGesture(page, Start));
                    WpfTestApp.Await(model.EndPageGesture(tool == AnnotationTool.Note ? Start : End));
                    return Assert.Single(model.Comments, comment => !ids.Contains(comment.Annotation.Id)).Annotation.Id;
                }

                var original = AddAnnotation();
                var settings = new PrivacyDialog(new MainViewModel.AboutModel(model));
                WpfTestApp.Layout(settings);
                var authorBox = Assert.IsType<TextBox>(settings.FindName("CommentAuthorNameBox"));
                Assert.Empty(authorBox.Text);
                Assert.Equal(label, AutomationProperties.GetName(authorBox));
                Assert.Equal(help, Assert.IsType<TextBlock>(settings.FindName("CommentAuthorNameHelp")).Text);
                authorBox.Text = "ผู้ตรวจทาน";
                settings.Close();
                Assert.Equal("ผู้ตรวจทาน", AppSettings.Load(app.PathFor("settings.json")).CommentAuthorName);

                var next = AddAnnotation();
                Assert.Equal(Environment.UserName, model.Comments.Single(comment => comment.Annotation.Id == original).Annotation.Author);
                Assert.Equal("ผู้ตรวจทาน", model.Comments.Single(comment => comment.Annotation.Id == next).Annotation.Author);
                Assert.Empty(wpf.Errors);
            }
            finally
            {
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
    }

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
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Step5_Changing_saved_drawing_style_rewrites_the_file(int undoRedo)
    {
        await using var app = new AppTestHarness();
        var path = app.CreatePdf();
        Assert.True(await app.OpenAsync(path));
        var model = app.Model;
        model.CurrentTool = AnnotationTool.Ellipse;
        Assert.True(model.BeginPageGesture(model.Pages[0], Start));
        await model.EndPageGesture(End);
        Assert.True(await app.SaveToAsync(path));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (model.Comments.Count == 0) await Task.Delay(10, timeout.Token);
        model.CurrentTool = AnnotationTool.Select;
        model.SelectedComment = Assert.Single(model.Comments);
        var original = model.SelectedComment.Annotation.DrawingStyle!.Value;
        model.StrokeWidth = 4;
        await model.DrawingStyleChangeTask;
        var changed = original with { Width = 4 };
        Assert.Equal(changed, model.SelectedComment!.Annotation.DrawingStyle);

        if (undoRedo > 0)
        {
            model.UndoCommand.Execute(null);
            await model.DrawingStyleChangeTask;
            Assert.Equal(original, model.SelectedComment!.Annotation.DrawingStyle);
        }

        if (undoRedo == 2)
        {
            model.RedoCommand.Execute(null);
            await model.DrawingStyleChangeTask;
            Assert.Equal(changed, model.SelectedComment!.Annotation.DrawingStyle);
        }

        Assert.True(await app.SaveToAsync(path));
        Assert.Equal(1, PdfPageRemoval.CountRevisions(File.ReadAllBytes(path)));
        Assert.Empty(app.Dialogs.Named("ShowError"));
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
