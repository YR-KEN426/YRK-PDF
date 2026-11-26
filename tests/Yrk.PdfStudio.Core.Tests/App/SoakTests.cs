using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Xunit.Abstractions;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class SoakTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private sealed class SoakFactAttribute : FactAttribute
    {
        public SoakFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("YRK_SOAK") != "1") Skip = "Set YRK_SOAK=1 to measure app memory and GUI resources.";
        }
    }

    private sealed record Measurement(string Stage, long PrivateBytes, long ManagedHeapBytes, uint GdiObjects, uint UserObjects);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetGuiResources(IntPtr process, uint flags);

    [SoakFact]
    public void Documents_scrolling_and_tabs_release_memory_and_gui_resources()
    {
        var measuredAt = DateTimeOffset.UtcNow;
        var results = new List<Measurement>();
        try
        {
            Sta.Run(() =>
            {
                using var app = new WpfTestApp("en");
                var harness = new AppTestHarness();
                var previousBookmarks = ReaderBookmarks.FilePath;
                var previousRecovery = RecoveryStore.Folder;
                ReaderBookmarks.FilePath = harness.PathFor("reader-bookmarks.json");
                RecoveryStore.Folder = harness.PathFor("recovery");
                MainWindow? window = null;
                try
                {
                    var signatures = DispatchProxy.Create<ISignatureStore, SignatureSecurityTests.TestProxy>();
                    ((SignatureSecurityTests.TestProxy)(object)signatures).Handle = (method, _) => method.Name == "LoadAll"
                        ? Array.Empty<SavedSignature>() : throw new InvalidOperationException(method.Name);
                    window = new MainWindow(harness.Model,
                        () => new MainViewModel(harness.Engine, harness.Dialogs.Service, signatures, harness.TrustedCertificates))
                    {
                        Width = 1000, Height = 800, Left = -32000, Top = -32000,
                        WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
                    };
                    window.Show();
                    WpfTestApp.Layout(window);
                    var source = harness.CreatePdf();
                    // Initialize WPF/PDFium caches once before comparing repeated document lifetimes.
                    OpenAndRender(window, source);
                    CloseTab(window, harness.Model);
                    results.Add(Measure("baseline"));

                    for (var round = 1; round <= 50; round++)
                    {
                        OpenAndRender(window, source);
                        CloseTab(window, harness.Model);
                        if (round % 10 == 0) results.Add(Measure($"open-close-{round}"));
                    }

                    var largeTask = CorpusPdfFactory.CreateAsync("large-500", harness.Folder, harness.Engine);
                    WpfTestApp.Await(largeTask);
                    for (var repeat = 1; repeat <= 3; repeat++) {
                    OpenAndRender(window, largeTask.Result.Path);
                    Assert.Equal(500, harness.Model.Pages.Count);
                    var scroller = (ScrollViewer)window.FindName("PageScroller");
                    for (var page = 0; page < 500; page++)
                    {
                        // GoToPage requests the real ScrollViewer offset and runs the app's viewport/render pipeline.
                        harness.Model.GoToPage(page);
                        WpfTestApp.Layout(window);
                        WaitUntil(() => harness.Model.Pages[page].Image is not null);
                        Assert.Equal(page, harness.Model.CurrentPageIndex);
                        if (page % 100 == 99) output.WriteLine($"Scrolled and rendered {page + 1}/500 pages.");
                    }
                    Assert.True(scroller.VerticalOffset > 0);
                    CloseTab(window, harness.Model);
                    results.Add(Measure($"scroll-500-closed-{repeat}"));
                    }

                    for (var tab = 0; tab < 8; tab++)
                    {
                        var path = harness.PathFor($"tab-{tab}.pdf");
                        File.Copy(source, path);
                        OpenAndRender(window, path);
                    }
                    Assert.Equal(8, window.Tabs.Count);
                    while (window.Tabs.Count > 1) CloseTab(window, window.Tabs[^1]);
                    CloseTab(window, window.Tabs[0]);
                    Assert.False(window.Tabs[0].HasDocument);
                    results.Add(Measure("eight-tabs-closed"));
                    Assert.Empty(harness.Dialogs.Named("ShowError"));
                }
                finally
                {
                    if (window is not null)
                    {
                        foreach (var model in window.Tabs.ToArray())
                        {
                            WaitForSignatures(model);
                            WpfTestApp.Await(model.CloseTabAsync());
                        }
                        window.Close();
                    }
                    WpfTestApp.Await(harness.DisposeAsync().AsTask());
                    ReaderBookmarks.FilePath = previousBookmarks;
                    RecoveryStore.Folder = previousRecovery;
                }
                return true;
            });
        }
        finally
        {
            var directory = Path.Combine(FindRepository(), "tests", "Soak", "results");
            Directory.CreateDirectory(directory);
            var name = "soak-" + measuredAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
            File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(new
            {
                MeasuredAtUtc = measuredAt, Machine = "anonymous-local",
                DotNetVersion = RuntimeInformation.FrameworkDescription,
                Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                Configuration = "Real MainWindow/MainViewModel; one warm-up; idle dispatcher and full GC at each measurement",
                OpenCloseRounds = 50, ScrollPages = 500, Tabs = 8,
                GuiGrowthAllowance = 50, PrivateBytesGrowthAllowance = 300L * 1024 * 1024,
                Results = results,
            }, ReportJsonOptions));
            output.WriteLine("Saved tests/Soak/results/" + name);
        }

        var baseline = results[0];
        foreach (var after in results.Skip(1))
        {
            Assert.True(after.GdiObjects <= baseline.GdiObjects + 50, $"{after.Stage}: GDI growth exceeds 50.");
            Assert.True(after.UserObjects <= baseline.UserObjects + 50, $"{after.Stage}: USER growth exceeds 50.");
        }
        // Private bytes: the 500-page document legitimately peaks near 1 GiB (every page visual is built, no
        // virtualization) and the allocator keeps it after close, so leaks are judged by repetition instead:
        // opening/closing must plateau, and repeated 500-page rounds and tab churn must not keep growing.
        const long Mib = 1024 * 1024;
        Measurement Stage(string name) => results.Single(r => r.Stage == name);
        Assert.True(Stage("open-close-50").PrivateBytes <= baseline.PrivateBytes + 300 * Mib, "open/close grew more than 300 MiB.");
        Assert.True(Stage("open-close-50").PrivateBytes - Stage("open-close-40").PrivateBytes <= 50 * Mib, "open/close has not plateaued.");
        Assert.True(Stage("scroll-500-closed-3").PrivateBytes <= Stage("scroll-500-closed-1").PrivateBytes + 100 * Mib, "Repeated 500-page rounds keep growing.");
        Assert.True(Stage("eight-tabs-closed").PrivateBytes <= Stage("scroll-500-closed-3").PrivateBytes + 100 * Mib, "Tab churn grew private bytes.");
        // After closing the 500-page document (9b-2: images and thumbnails cleared, LOH compacted) private bytes
        // were measured at up to 860 MiB (was ~1083 MiB); the page visuals are still not virtualized. Limit = measured + 100 MiB.
        foreach (var stage in new[] { "scroll-500-closed-1", "scroll-500-closed-2", "scroll-500-closed-3", "eight-tabs-closed" })
            Assert.True(Stage(stage).PrivateBytes <= 960 * Mib, $"{stage}: private bytes after closing 500 pages exceed 960 MiB.");
    }

    private Measurement Measure(string stage)
    {
        WpfTestApp.Pump();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        WpfTestApp.Pump();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var result = new Measurement(stage, process.PrivateMemorySize64, GC.GetTotalMemory(false),
            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
        Assert.True(result.GdiObjects > 0 && result.UserObjects > 0, "GUI resource query must observe the shown WPF window.");
        output.WriteLine($"{stage}: private bytes={result.PrivateBytes}; managed heap bytes={result.ManagedHeapBytes}; GDI={result.GdiObjects}; USER={result.UserObjects}");
        return result;
    }

    private static void OpenAndRender(MainWindow window, string path)
    {
        WpfTestApp.Await(window.OpenInTabAsync(path));
        var model = Assert.IsType<MainViewModel>(window.DataContext);
        Assert.True(model.HasDocument);
        WpfTestApp.Layout(window);
        WaitUntil(() => model.Pages[model.CurrentPageIndex].Image is not null);
        WaitForSignatures(model);
    }

    private static void WaitForSignatures(MainViewModel model) => WpfTestApp.Await(
        (Task)typeof(MainViewModel).GetField("_signatureLoadTask", PrivateInstance)!.GetValue(model)!);

    private static void CloseTab(MainWindow window, MainViewModel model)
    {
        WaitForSignatures(model);
        WpfTestApp.Await((Task)typeof(MainWindow).GetMethod("CloseTabAsync", PrivateInstance)!.Invoke(window, [model])!);
        WpfTestApp.Layout(window);
        Assert.False(model.HasDocument);
    }

    private static void WaitUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            WpfTestApp.Pump();
            Thread.Sleep(10);
        }
        Assert.True(done(), "The current page did not render within 30 seconds.");
    }

    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "plan.md")) && Directory.Exists(Path.Combine(directory.FullName, "tests", "Yrk.PdfStudio.Core.Tests")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Run soak tests with OutDir inside the repository.");
    }
}
