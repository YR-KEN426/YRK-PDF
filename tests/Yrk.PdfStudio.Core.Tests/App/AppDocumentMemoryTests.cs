using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AppDocumentMemoryTests
{
    [Fact]
    public void Large_document_close_clears_retained_page_bitmaps_but_reopen_and_small_close_keep_them()
    {
        Sta.Run(() =>
        {
            using var host = new WpfTestApp("en");
            var app = new AppTestHarness();
            try
            {
                var large = CreatePdf(app, "large.pdf", 51);
                Open(app, large);
                var image = Bitmap();
                var reopeningPages = app.Model.Pages.ToArray();
                SetBitmaps(reopeningPages, image);
                Invoke(app.Model, "BeginDocumentReopen");
                try
                {
                    WpfTestApp.Await((Task)Invoke(app.Model, "ReleaseDocumentAsync")!);
                    Assert.All(reopeningPages, page => AssertBitmaps(page, image));
                }
                finally { Invoke(app.Model, "EndDocumentReopen"); }

                Open(app, large);
                var closedPages = app.Model.Pages.ToArray();
                SetBitmaps(closedPages, image);
                var collections = GC.CollectionCount(2);
                WpfTestApp.Await(app.Model.CloseTabAsync(keepAlive: true));
                Assert.Empty(app.Model.Pages);
                Assert.All(closedPages, page =>
                {
                    Assert.Null(page.Image);
                    Assert.Null(page.Thumbnail);
                });
                Assert.True(GC.CollectionCount(2) > collections);

                Open(app, CreatePdf(app, "small.pdf", 50));
                var smallPages = app.Model.Pages.ToArray();
                SetBitmaps(smallPages, image);
                WpfTestApp.Await(app.Model.CloseTabAsync(keepAlive: true));
                Assert.All(smallPages, page => AssertBitmaps(page, image));
            }
            finally { WpfTestApp.Await(app.DisposeAsync().AsTask()); }
            return true;
        });
    }

    [Fact]
    public void Thumbnail_scroll_releases_distant_bitmaps_keeps_margin_and_reloads_on_return()
    {
        Sta.Run(() =>
        {
            using var host = new WpfTestApp("en");
            var app = new AppTestHarness();
            MainWindow? window = null;
            try
            {
                Open(app, CreatePdf(app, "thumbnails.pdf", 100));
                window = new MainWindow(app.Model, () => throw new InvalidOperationException("Unexpected new tab"))
                {
                    Width = 1000, Height = 800, Left = -32000, Top = -32000,
                    ShowActivated = false, ShowInTaskbar = false,
                };
                window.Show();
                WpfTestApp.Layout(window);
                var list = (ListBox)window.FindName("ThumbnailList");
                var image = Bitmap();
                foreach (var page in app.Model.Pages) page.Thumbnail = image;
                list.ScrollIntoView(app.Model.Pages[50]);
                WpfTestApp.Layout(window);
                var panel = WpfTestApp.Descendants(list).OfType<VirtualizingStackPanel>().Single();
                var realized = panel.Children.OfType<ListBoxItem>()
                    .Where(item => item.TranslatePoint(new Point(), list).Y + item.ActualHeight > 0
                        && item.TranslatePoint(new Point(), list).Y < list.ActualHeight)
                    .Select(item => (PageViewModel)item.DataContext).ToArray();
                Assert.NotEmpty(realized);
                var first = realized.Min(page => page.Index);
                var last = realized.Max(page => page.Index);
                Assert.InRange(first, 21, 50);
                Assert.All(app.Model.Pages.Where(page => page.Index < first - 20 || page.Index > last + 20),
                    page => Assert.Null(page.Thumbnail));
                Assert.Same(image, app.Model.Pages[first - 20].Thumbnail);
                Assert.Same(image, app.Model.Pages[last + 20].Thumbnail);

                list.ScrollIntoView(app.Model.Pages[0]);
                WpfTestApp.Layout(window);
                var timer = Stopwatch.StartNew();
                while (app.Model.Pages[0].Thumbnail is null && timer.Elapsed < TimeSpan.FromSeconds(10))
                {
                    WpfTestApp.Pump();
                    Thread.Sleep(10);
                }
                Assert.NotNull(app.Model.Pages[0].Thumbnail);
                Assert.NotSame(image, app.Model.Pages[0].Thumbnail);
                Assert.Empty(host.Errors);
            }
            finally
            {
                window?.Close();
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            return true;
        });
    }

    private static object? Invoke(MainViewModel model, string name) => typeof(MainViewModel)
        .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(model, null);

    private static void Open(AppTestHarness app, string path)
    {
        var opening = app.OpenAsync(path);
        WpfTestApp.Await(opening);
        Assert.True(opening.Result);
    }

    private static string CreatePdf(AppTestHarness app, string name, int pages)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        for (var i = 0; i < pages; i++) document.AddPage();
        var path = app.PathFor(name);
        document.Save(path);
        return path;
    }

    private static BitmapSource Bitmap()
    {
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static void SetBitmaps(IEnumerable<PageViewModel> pages, ImageSource image)
    {
        foreach (var page in pages)
        {
            page.SetImage(image, 1);
            page.Thumbnail = image;
        }
    }

    private static void AssertBitmaps(PageViewModel page, ImageSource image)
    {
        Assert.Same(image, page.Image);
        Assert.Same(image, page.Thumbnail);
    }
}
