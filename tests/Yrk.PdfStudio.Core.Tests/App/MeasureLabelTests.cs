using System.Windows;
using System.Windows.Controls;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class MeasureLabelTests
{
    [Fact]
    public void A_result_near_the_edge_stays_inside_the_page_at_every_zoom_and_can_be_clicked_there()
    {
        Sta.Run(() =>
        {
            using var host = new WpfTestApp("en");
            var app = new AppTestHarness();
            MainWindow? window = null;
            try
            {
                WpfTestApp.Await(app.OpenAsync(app.CreatePdf()));
                window = new MainWindow(app.Model, () => throw new InvalidOperationException("Unexpected new tab"))
                {
                    Width = 1000, Height = 800, Left = -32000, Top = -32000,
                    ShowActivated = false, ShowInTaskbar = false,
                };
                window.Show();
                WpfTestApp.Layout(window);
                var page = app.Model.Pages[0];
                app.Model.SnapEnabled = false;
                Measure(app.Model, page, new(.90, .98), new(.999, .999));
                Measure(app.Model, page, new(.1, .1), new(.3, .1));

                foreach (var zoom in new[] { .5, 1.0, 2.5 })
                {
                    typeof(MainViewModel).GetMethod("SetZoom", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(app.Model, [zoom]);
                    WpfTestApp.Layout(window);
                    var pixel = app.Model.OverlayUnit; // WPF rounds layout to whole pixels.
                    var corner = LabelBounds(window, page.Measurements[0]);
                    Assert.True(corner.Right <= page.WidthPoints + pixel && corner.Bottom <= page.HeightPoints + pixel, $"{zoom}: {corner}");
                    Assert.True(corner.Left < page.Measurements[0].LabelLeft, "The label did not have to move.");
                    // A label with room keeps its place.
                    var middle = LabelBounds(window, page.Measurements[1]);
                    Assert.InRange(middle.Left - page.Measurements[1].LabelLeft, -pixel, pixel);
                    Assert.InRange(middle.Top - page.Measurements[1].LabelTop, -pixel, pixel);

                    // The label is clicked where it is drawn, also in the part that moved.
                    Click(app.Model, page, new((corner.Left + 3 * app.Model.OverlayUnit) / page.WidthPoints, (corner.Top + corner.Height / 2) / page.HeightPoints));
                    Assert.True(page.Measurements[0].IsSelected, $"Not selected at {zoom}");
                    Click(app.Model, page, new(.5, .5));
                    Assert.False(page.Measurements[0].IsSelected);
                    Click(app.Model, page, new((corner.Left - 3 * app.Model.OverlayUnit) / page.WidthPoints, (corner.Top + corner.Height / 2) / page.HeightPoints));
                    Assert.False(page.Measurements[0].IsSelected, $"Selected beside the label at {zoom}");
                }

                // Rotation bindings of the page overlays have no governing element during the first layout; known benign noise.
                var errors = host.Errors.Where(e => !e.Contains("Cannot find governing") && !e.StartsWith("System.Windows.Data Error: 2 :", StringComparison.Ordinal));
                Assert.Empty(errors);
            }
            finally
            {
                window?.Close();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }

            return true;
        });
    }

    [Fact]
    public void The_scale_list_follows_the_language_while_a_file_is_open()
    {
        Sta.Run(() =>
        {
            using var host = new WpfTestApp("th");
            var app = new AppTestHarness();
            MainWindow? window = null;
            try
            {
                WpfTestApp.Await(app.OpenAsync(app.CreatePdf()));
                window = new MainWindow(app.Model, () => throw new InvalidOperationException("Unexpected new tab"))
                {
                    Width = 1000, Height = 800, Left = -32000, Top = -32000,
                    ShowActivated = false, ShowInTaskbar = false,
                };
                window.Show();
                ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("MeasureTab")).IsChecked = true;
                WpfTestApp.Layout(window);
                var list = WpfTestApp.Descendants(window).OfType<ComboBox>().Single(c => ReferenceEquals(c.ItemsSource, app.Model.MeasureScales));
                Assert.Equal("ตามแบบ", Shown(list));

                Loc.Language = Loc.English;
                WpfTestApp.Layout(window);
                Assert.Equal("From the drawing", Shown(list));
                Assert.Same(app.Model.MeasureScales[0], app.Model.MeasureScale);
                Assert.Same(app.Model.MeasureScale, list.SelectedItem);

                list.SelectedIndex = 2;
                Loc.Language = Loc.Thai;
                WpfTestApp.Layout(window);
                Assert.Same(app.Model.MeasureScales[2], app.Model.MeasureScale);
                Assert.Equal(app.Model.MeasureScale.Name, Shown(list));
            }
            finally
            {
                window?.Close();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }

            return true;
        });
    }

    private static string Shown(ComboBox list) => WpfTestApp.Descendants(list).OfType<TextBlock>().First(t => t.IsVisible && t.Text.Length > 0).Text;

    private static void Measure(MainViewModel model, PageViewModel page, NormalizedPoint from, NormalizedPoint to)
    {
        model.CurrentTool = AnnotationTool.MeasureDistance;
        model.BeginPageGesture(page, from);
        WpfTestApp.Await(model.EndPageGesture(to));
    }

    private static void Click(MainViewModel model, PageViewModel page, NormalizedPoint point)
    {
        model.BeginPageGesture(page, point);
        WpfTestApp.Await(model.EndPageGesture(point));
    }

    private static Rect LabelBounds(MainWindow window, MeasurementViewModel measurement)
    {
        var label = WpfTestApp.Descendants(window).OfType<Border>()
            .Single(b => b.DataContext == measurement && b.Child is TextBlock text && text.Text == measurement.Result);
        return label.TransformToAncestor((Canvas)label.Parent).TransformBounds(new Rect(label.RenderSize));
    }
}
