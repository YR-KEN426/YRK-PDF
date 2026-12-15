using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class AppGuideNamedDestinationTests
{
    public enum GuideTab { Unopened, Background, Current }

    [Theory]
    [InlineData(GuideTab.Unopened, false)]
    [InlineData(GuideTab.Background, false)]
    [InlineData(GuideTab.Current, false)]
    [InlineData(GuideTab.Unopened, true)]
    [InlineData(GuideTab.Background, true)]
    [InlineData(GuideTab.Current, true)]
    public void Opens_the_legal_chapter_after_layout(GuideTab guideTab, bool resize)
    {
        Sta.Run(() =>
        {
            using var wpf = new WpfTestApp(Loc.Thai);
            var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Assets", "Guide"));
            var path = Path.Combine(directory.FullName, Loc.IsThai ? "YRK-PDF-Guide-th.pdf" : "YRK-PDF-Guide-en.pdf");
            var backup = File.Exists(path) ? path + $".{Guid.NewGuid():N}.bak" : null;
            if (backup is not null)
                File.Move(path, backup);
            try
            {
                TestPdfFactory.CreateCatalogDestinationPdf(path);
                CheckNavigation(path, guideTab, resize);
            }
            finally
            {
                File.Delete(path);
                if (backup is not null)
                    File.Move(backup, path);
            }
            return true;
        });
    }

    private static void CheckNavigation(string path, GuideTab guideTab, bool resize)
    {
        var app = new AppTestHarness();
        var other = new AppTestHarness();
        var previousReadingPositions = ReadingPositions.FilePath;
        ReadingPositions.FilePath = app.PathFor("reading-positions.json");
        MainWindow? window = null;
        try
        {
            window = new MainWindow(app.Model, () => other.Model)
            {
                Width = 1280,
                Height = 800,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            window.Show();
            WpfTestApp.Pump();

            if (guideTab is not GuideTab.Unopened)
            {
                WpfTestApp.Await(window.OpenUserGuideAsync());
                WpfTestApp.Pump();
                Assert.Equal(path, app.Model.DocumentPath);
                Assert.Equal(0, app.Model.CurrentPageIndex);
                if (guideTab is GuideTab.Background)
                {
                    WpfTestApp.Await(window.OpenInTabAsync(other.CreatePdf()));
                    WpfTestApp.Pump();
                    Assert.Same(other.Model, window.DataContext);
                }
            }

            if (resize)
                window.Dispatcher.InvokeAsync(() => window.Width = 1000, DispatcherPriority.Render);
            WpfTestApp.Await(window.OpenUserGuideAsync("legal"));
            for (var i = 0; i < 3; i++)
                WpfTestApp.Pump();

            Assert.Same(app.Model, window.DataContext);
            Assert.Equal(path, app.Model.DocumentPath);
            Assert.Equal(2, app.Model.CurrentPageIndex);
            var scroller = Assert.IsType<ScrollViewer>(window.FindName("PageScroller"));
            Assert.True(scroller.ViewportHeight > 0);
            var viewport = WpfTestApp.Descendants(scroller).OfType<ScrollContentPresenter>().First();
            var pages = Assert.IsType<ItemsControl>(window.FindName("PageItems"));
            var targetPage = Assert.IsAssignableFrom<FrameworkElement>(pages.ItemContainerGenerator.ContainerFromIndex(2));
            Assert.InRange(targetPage.TranslatePoint(new Point(), viewport).Y, -1, 2 * MainViewModel.PageGap);
        }
        finally
        {
            try
            {
                window?.Close();
                WpfTestApp.Await(other.DisposeAsync().AsTask());
                WpfTestApp.Await(app.DisposeAsync().AsTask());
            }
            finally
            {
                ReadingPositions.FilePath = previousReadingPositions;
            }
        }
    }
}
