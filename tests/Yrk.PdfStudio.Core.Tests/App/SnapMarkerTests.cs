using System.Diagnostics;
using System.Windows.Media;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class SnapMarkerTests
{
    [Fact]
    public void A_page_without_lines_says_so_and_a_page_with_lines_does_not()
    {
        Sta.Run(() =>
        {
            using var host = new WpfTestApp("en");
            var app = new AppTestHarness();
            try
            {
                var empty = app.PathFor("empty.pdf");
                var lines = app.PathFor("lines.pdf");
                SnapBenchmark.WritePdf(empty, "");
                SnapBenchmark.WritePdf(lines, "1000 6000 m 9000 6000 l 3000 1000 m 3000 9000 l S");
                const string hint = "This page has no lines to snap to.";
                string Hover(bool until)
                {
                    var time = Stopwatch.StartNew();
                    do
                    {
                        app.Model.HoverPage(app.Model.Pages[0], new(.3001, .4001));
                        WpfTestApp.Pump();
                    }
                    while ((until ? app.Model.MeasureResult != hint : app.Model.Pages[0].SnapMarker is null) && time.Elapsed < TimeSpan.FromSeconds(10));
                    return app.Model.MeasureResult;
                }

                WpfTestApp.Await(app.OpenAsync(empty));
                app.Model.CurrentTool = Yrk.PdfStudio.App.ViewModels.AnnotationTool.MeasureDistance;
                Assert.Equal(hint, Hover(true));
                app.Model.SnapEnabled = false;
                Assert.Equal(string.Empty, app.Model.MeasureResult);
                app.Model.SnapEnabled = true;
                Assert.Equal(hint, Hover(true));

                // A result replaces the hint and stays.
                app.Model.BeginPageGesture(app.Model.Pages[0], new(.2, .2));
                WpfTestApp.Await(app.Model.EndPageGesture(new(.6, .2)));
                var result = app.Model.MeasureResult;
                Assert.NotEqual(hint, result);
                app.Model.HoverPage(app.Model.Pages[0], new(.3001, .4001)); WpfTestApp.Pump();
                Assert.Equal(result, app.Model.MeasureResult);
                app.Model.ClearMeasurementsCommand.Execute(null);

                WpfTestApp.Await(app.OpenAsync(lines));
                app.Model.CurrentTool = Yrk.PdfStudio.App.ViewModels.AnnotationTool.MeasureDistance;
                Assert.NotEqual(hint, Hover(false));
                Assert.NotNull(app.Model.Pages[0].SnapMarker);
            }
            finally { WpfTestApp.Await(app.DisposeAsync().AsTask()); }
            return true;
        });
    }

    [Fact]
    public void Grid_markers_are_distinct_and_disabling_removes_the_hit()
    {
        Sta.Run(() =>
        {
            using var host = new WpfTestApp("en");
            System.Windows.Application.Current.Resources.MergedDictionaries[1] = ThemeTestResources.Create("HighContrast");
            var app = new AppTestHarness();
            try
            {
                var path = app.PathFor("grid.pdf");
                SnapBenchmark.WritePdf(path, "1000 6000 m 9000 6000 l 3000 1000 m 3000 9000 l S");
                WpfTestApp.Await(app.OpenAsync(path));
                var page = app.Model.Pages[0];
                var shapes = new HashSet<string>();
                var timeout = Stopwatch.StartNew();
                while (page.SnapMarker == null && timeout.Elapsed < TimeSpan.FromSeconds(10))
                {
                    app.Model.Snap(page, new(.3001, .4001));
                    WpfTestApp.Pump();
                }

                void Check(NormalizedPoint expected, NormalizedPoint? origin = null)
                {
                    var cursor = new NormalizedPoint(expected.X + .0001, expected.Y + .0001);
                    var hit = app.Model.Snap(page, cursor, origin);
                    Assert.NotEqual(cursor, hit);
                    Assert.NotNull(page.SnapMarker);
                    Assert.True(page.SnapMarker.IsFrozen);
                    Assert.True(page.SnapMarkerHaloThickness > page.SnapMarkerThickness);
                    Assert.True(shapes.Add(PathGeometry.CreateFromGeometry(page.SnapMarker).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    app.Model.SnapEnabled = false;
                    Assert.Null(page.SnapMarker);
                    Assert.Equal(cursor, app.Model.Snap(page, cursor, origin));
                    Assert.Null(page.SnapMarker);
                    app.Model.SnapEnabled = true;
                }

                Check(new(.3, .4));
                Check(new(.1, .4));
                Check(new(.5, .4));
                Check(new(.7, .4), new(.2, .4));
                Check(new(.7, .4), new(.7, .1));

                // The reference point goes to the same drawing points.
                app.Model.CurrentTool = Yrk.PdfStudio.App.ViewModels.AnnotationTool.MeasureOrigin;
                app.Model.BeginPageGesture(page, new(.3002, .4002));
                WpfTestApp.Await(app.Model.EndPageGesture(new(.3002, .4002)));
                Assert.Equal(new NormalizedPoint(.3, .4), new NormalizedPoint(Math.Round(page.ReferencePoint!.Value.X, 6), Math.Round(page.ReferencePoint!.Value.Y, 6)));
            }
            finally
            {
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
    }
}
