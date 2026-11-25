using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit.Abstractions;
using Yrk.PdfStudio.App;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Testing;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>Temporary, opt-in measurements. No production instrumentation or memory-growth assertions.</summary>
[Collection("WPF Application")]
public sealed class SoakDiagnosisTests(ITestOutputHelper output)
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly List<WeakReference<BitmapSource>> _images = [];
    private readonly List<WeakReference<PageViewModel>> _pages = [];
    private readonly List<WeakReference<object>> _documents = [];

    private sealed class SoakDiagnosisFactAttribute : FactAttribute
    {
        public SoakDiagnosisFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("YRK_SOAK_DIAG") != "1")
                Skip = "Set YRK_SOAK_DIAG=1 to run temporary memory diagnosis.";
        }
    }

    private void Log(string message)
    {
        output.WriteLine(message);
        // Persist incrementally so a native crash/timeout still leaves the last completed stage.
        if (_reportPath is not null) File.AppendAllText(_reportPath, message + Environment.NewLine);
    }

    private string? _reportPath;

    [SoakDiagnosisFact]
    public void Diagnose_500_page_native_and_Wpf_memory()
    {
        var directory = Path.Combine(FindRepository(), "tests", "Soak", "results");
        Directory.CreateDirectory(directory);
        _reportPath = Path.Combine(directory, "diag-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".txt");
        Log($"UTC={DateTime.UtcNow:O}; runtime={RuntimeInformation.FrameworkDescription}; arch={RuntimeInformation.ProcessArchitecture}; PID={Environment.ProcessId}");
        Log("All stage bytes are raw bytes; MiB=1048576. Stages pump idle, full blocking GC, finalizers, second GC, idle.");
        Log("HeapSummary is a process-heap snapshot, not allocator attribution. VirtualQuery heap-base split is a LOWER BOUND, not all heap segments. OtherPrivate includes GC/JIT/stacks, graphics and non-Win32 allocators.");
        Log("Working-set trimming affects residency, not proof of native liveness. HeapCompact/_heapmin cannot purge every allocator. Bounded reflection paths are not a complete GC-root analysis.");
        try
        {
            Sta.Run(() =>
            {
                using var app = new WpfTestApp("en");
                var harness = new AppTestHarness();
                var oldBookmarks = ReaderBookmarks.FilePath;
                var oldRecovery = RecoveryStore.Folder;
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
                    var corpus = CorpusPdfFactory.CreateAsync("large-500", harness.Folder, harness.Engine);
                    WpfTestApp.Await(corpus);
                    Measure("before-open", harness.Model, harness.Engine, window);

                    // Cold control first: same document/DPI and initial window viewport, no bound visuals.
                    // The UI later reserves sidebar width; log actual pixel widths rather than assume equality.
                    // A separate harness has a nested temporary RecentFiles store and is disposed before UI rounds.
                    using (var controlLifetime = new AsyncHarnessLifetime(new AppTestHarness()))
                    {
                        var control = controlLifetime.Harness;
                        var controlScroller = (ScrollViewer)window.FindName("PageScroller");
                        var controlWidth = Math.Max(1, controlScroller.ViewportWidth);
                        var controlHeight = Math.Max(1, controlScroller.ViewportHeight);
                        control.Model.DpiScale = harness.Model.DpiScale;
                        control.Model.UpdateViewport(0, controlWidth, controlHeight);
                        WpfTestApp.Await(control.OpenAsync(corpus.Result.Path));
                        control.Model.UpdateViewport(0, controlWidth, controlHeight);
                        WaitForSignatures(control.Model);
                        TrackDocument(control.Model);
                        WaitUntil(() => control.Model.Pages[0].Image is not null);
                        Measure("render-only-after-open", control.Model, control.Engine, null);
                        Scroll(control.Model, control.Engine, null, "render-only");
                        WpfTestApp.Await(control.Model.CloseTabAsync());
                        Measure("render-only-after-close", control.Model, control.Engine, null);
                        PumpFor(TimeSpan.FromSeconds(2));
                        Measure("render-only-after-close+2s", control.Model, control.Engine, null);
                        InspectRetention(control.Model, null);
                    }

                    for (var round = 1; round <= 2; round++)
                    {
                        _images.Clear(); _pages.Clear(); _documents.Clear();
                        Measure($"ui{round}-before-open", harness.Model, harness.Engine, window);
                        OpenAndRender(window, corpus.Result.Path);
                        var model = Assert.IsType<MainViewModel>(window.DataContext);
                        TrackDocument(model);
                        Assert.Equal(500, model.Pages.Count);
                        Measure($"ui{round}-after-open", model, harness.Engine, window);
                        Scroll(model, harness.Engine, window, $"ui{round}");
                        CloseTab(window, model);
                        Measure($"ui{round}-after-close", model, harness.Engine, window);
                        PumpFor(TimeSpan.FromSeconds(2));
                        Measure($"ui{round}-after-close+2s", model, harness.Engine, window);
                        InspectRetention(model, window);
                        // Separate measured experiments, after the unmodified post-close readings.
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                        PumpFor(TimeSpan.FromSeconds(2));
                        Measure($"ui{round}-render-thread-pump", model, harness.Engine, window);
                        using (var process = Process.GetCurrentProcess())
                        {
                            var set = SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1));
                            var setError = set ? 0 : Marshal.GetLastWin32Error();
                            var empty = EmptyWorkingSet(process.Handle);
                            Log($"TRIM round={round}; SetProcessWorkingSetSize={set}, error={setError}; EmptyWorkingSet={empty}, error={(empty ? 0 : Marshal.GetLastWin32Error())}");
                        }
                        Measure($"ui{round}-working-set-trim", model, harness.Engine, window);
                        CompactHeaps();
                        Measure($"ui{round}-heap-compact", model, harness.Engine, window);
                    }

                    _images.Clear(); _pages.Clear(); _documents.Clear();
                    Measure("bitmap-create-before", harness.Model, harness.Engine, window);
                    var bitmapPages = CreateBitmapPages();
                    Measure("bitmap-create-live-108MiB", harness.Model, harness.Engine, window);
                    ReleaseBitmapPages(bitmapPages);
                    Measure("bitmap-image-null", harness.Model, harness.Engine, window);
                    Log($"BITMAP image-null weak alive={Alive(_images)}/{_images.Count}; live page objects={bitmapPages.Count}; Image nonnull={bitmapPages.Count(p => p.Image is not null)}");
                    PumpFor(TimeSpan.FromSeconds(2));
                    Measure("bitmap-image-null+2s", harness.Model, harness.Engine, window);
                    GC.KeepAlive(bitmapPages);
                    // Distinguish GC-retained commitment from non-GC virtual allocations, then remove
                    // the HWND/render target itself. These interventions follow all requested rounds.
                    var oldLohMode = System.Runtime.GCSettings.LargeObjectHeapCompactionMode;
                    try
                    {
                        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                        GC.WaitForPendingFinalizers();
                        Measure("aggressive-GC-and-LOH", harness.Model, harness.Engine, window);
                    }
                    finally { System.Runtime.GCSettings.LargeObjectHeapCompactionMode = oldLohMode; }
                    window.Close();
                    window = null;
                    PumpFor(TimeSpan.FromSeconds(2));
                    Measure("window-closed+2s", harness.Model, harness.Engine, null);
                    for (var idle = 12; idle <= 32; idle += 10)
                    {
                        PumpFor(TimeSpan.FromSeconds(10));
                        Measure($"window-closed+{idle}s", harness.Model, harness.Engine, null);
                    }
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
                    ReaderBookmarks.FilePath = oldBookmarks;
                    RecoveryStore.Folder = oldRecovery;
                }
                return true;
            });
        }
        catch (Exception ex) { Log("FAILURE " + ex); throw; }
        finally { output.WriteLine("Saved " + _reportPath); }
    }

    private sealed class AsyncHarnessLifetime(AppTestHarness harness) : IDisposable
    {
        public AppTestHarness Harness { get; } = harness;
        public void Dispose() => WpfTestApp.Await(Harness.DisposeAsync().AsTask());
    }

    private void Scroll(MainViewModel model, PdfiumEngine engine, MainWindow? window, string prefix)
    {
        for (var page = 0; page < 500; page++)
        {
            model.GoToPage(page);
            if (window is not null) WpfTestApp.Layout(window);
            else
            {
                var tops = (double[])Field(model, "_pageTops")!;
                model.UpdateViewport(Math.Max(0, tops[page] - MainViewModel.PageGap),
                    (double)Field(model, "_viewportWidth")!, (double)Field(model, "_viewportHeight")!);
            }
            WaitUntil(() => model.Pages[page].Image is not null);
            if (page % 25 == 0) TrackImageAndPage(model.Pages[page]);
            if (page % 100 == 99) Measure($"{prefix}-page-{page + 1}", model, engine, window);
        }
        if (window is not null) Assert.True(((ScrollViewer)window.FindName("PageScroller")).VerticalOffset > 0);
        TrackImageAndPage(model.Pages[^1]); // Include one image that is still live immediately before close.
        Measure(prefix + "-end-of-scroll", model, engine, window);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TrackImageAndPage(PageViewModel page)
    {
        if (page.Image is BitmapSource bitmap) _images.Add(new(bitmap));
        _pages.Add(new(page));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TrackDocument(MainViewModel model)
    {
        if (Field(model, "_document") is { } document) _documents.Add(new(document));
    }

    private static object? Field(object instance, string name) => instance.GetType().GetField(name, InstanceFields)?.GetValue(instance);
    private static int Count(object? value) => value is null ? 0 : value is ICollection collection ? collection.Count
        : (int?)value.GetType().GetProperty("Count")?.GetValue(value) ?? -1;
    private static int Alive<T>(IEnumerable<WeakReference<T>> references) where T : class => references.Count(reference => reference.TryGetTarget(out _));

    private void Measure(string stage, MainViewModel model, PdfiumEngine engine, MainWindow? window)
    {
        Drain(engine, model);
        FullGc();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var gc = GC.GetGCMemoryInfo();
        var managed = GC.GetTotalMemory(false);
        var heaps = ReadHeaps();
        var address = ScanAddressSpace(heaps.Handles);
        Log($"STAGE {stage} | Private={process.PrivateMemorySize64} WS={process.WorkingSet64} VQPrivate={address.Private} VQMapped={address.Mapped} VQImage={address.Image} VQHeapBase={address.HeapBase} VQOtherPrivate={address.Private - address.HeapBase} VQExecutablePrivate={address.Executable} VQRegions={address.Regions} | HeapBusy={heaps.Busy} HeapCommitted={heaps.Committed} HeapReserved={heaps.Reserved} Heaps={heaps.Handles.Length} HeapSummaryFailures={heaps.Failures} | GCTotal={managed} GCHeap={gc.HeapSizeBytes} GCCommitted={gc.TotalCommittedBytes} GCFragmented={gc.FragmentedBytes} GCPromoted={gc.PromotedBytes}");
        Log("HEAPS " + stage + " " + string.Join("; ", heaps.Rows));
        Log("VQ largest private allocation groups " + string.Join("; ", address.Largest));
        DescribePages(stage, model);
        DescribePdfium(engine);
        Log($"WEAK {stage} BitmapSource={Alive(_images)}/{_images.Count}; PageViewModel={Alive(_pages)}/{_pages.Count}; PdfiumDocument={Alive(_documents)}/{_documents.Count}");
        if (window is not null)
        {
            DescribeVisuals(stage + "/PageScroller", (DependencyObject)window.FindName("PageScroller"), (ItemsControl)window.FindName("PageItems"));
            DescribeVisuals(stage + "/ThumbnailList", (DependencyObject)window.FindName("ThumbnailList"), (ItemsControl)window.FindName("ThumbnailList"));
        }
    }

    private void DescribePages(string stage, MainViewModel model)
    {
        long Bytes(ImageSource? image) => image is BitmapSource bitmap ? (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 : 0;
        var pages = model.Pages;
        var tops = (double[])Field(model, "_pageTops")!;
        var offset = (double)Field(model, "_scrollOffset")!;
        var height = (double)Field(model, "_viewportHeight")!;
        var pageAt = typeof(MainViewModel).GetMethod("PageIndexAt", InstanceFields)!;
        var first = tops.Length == 0 ? -1 : (int)pageAt.Invoke(model, [offset])!;
        var last = tops.Length == 0 ? -1 : (int)pageAt.Invoke(model, [offset + height])!;
        var outside = pages.Count(p => p.Image is not null && (p.Index < first - 3 || p.Index > last + 3));
        Log($"PAGES {stage} Count={pages.Count} Image={pages.Count(p => p.Image is not null)} ImageBytes={pages.Sum(p => Bytes(p.Image))} Thumbnail={pages.Count(p => p.Thumbnail is not null)} ThumbnailBytes={pages.Sum(p => Bytes(p.Thumbnail))} Detail={pages.Count(p => p.DetailImage is not null)} DetailBytes={pages.Sum(p => Bytes(p.DetailImage))} first={first} last={last} outsideKeep3={outside} dpi={model.DpiScale} viewport={Field(model, "_viewportWidth")}x{height}; widths=" +
            string.Join(",", pages.Where(p => p.Image is not null || p.RenderedPixelWidth != 0).Select(p => $"{p.Index}:{p.RenderedPixelWidth}/{(p.Image as BitmapSource)?.PixelWidth}")));
        Log("MODEL pending/retention fields " + string.Join("; ", typeof(MainViewModel).GetFields(InstanceFields)
            .Where(f => new[] { "undo", "version", "clipboard", "pending", "render", "document", "pages" }.Any(s => f.Name.Contains(s, StringComparison.OrdinalIgnoreCase)))
            .Select(f => DescribeField(model, f))));
        // Weak refs never keep predecessor pages or their images alive merely to inspect close behavior.
        Log($"OLD-PAGES alive={Alive(_pages)} image={_pages.Count(r => r.TryGetTarget(out var p) && p.Image is not null)} thumbnail={_pages.Count(r => r.TryGetTarget(out var p) && p.Thumbnail is not null)} detail={_pages.Count(r => r.TryGetTarget(out var p) && p.DetailImage is not null)}");
    }

    private void DescribePdfium(PdfiumEngine engine)
    {
        Log(OnWorker(engine, () =>
        {
            var documents = ((IEnumerable)Field(engine, "_openDocuments")!).Cast<object>().ToArray();
            return $"PDFIUM engine registry={documents.Length}; " + string.Join("; ", documents.Select(document =>
                $"handle={Field(document, "_handle")}, closed={Field(document, "_closed")}, pages={Count(Field(document, "_pageCache"))}, form={Field(document, "_formHandle")}, textCache={Field(document, "_textPageCache") is not null}")) +
                "; weak previous: " + string.Join("; ", _documents.Select(reference => reference.TryGetTarget(out var document)
                    ? $"handle={Field(document, "_handle")}, closed={Field(document, "_closed")}, pages={Count(Field(document, "_pageCache"))}" : "collected"));
        }));
    }

    private static T OnWorker<T>(PdfiumEngine engine, Func<T> action)
    {
        var method = typeof(PdfiumEngine).GetMethod("InvokeAsync", InstanceFields)!.MakeGenericMethod(typeof(T));
        var task = (Task<T>)method.Invoke(engine, [action, PdfWorkPriority.Background, CancellationToken.None])!;
        WpfTestApp.Await(task);
        return task.Result;
    }

    private static void Drain(PdfiumEngine engine, MainViewModel model)
    {
        // Background sentinel runs after previously queued PDFium jobs; pump their UI continuations too.
        for (var i = 0; i < 2; i++) { WpfTestApp.Pump(); OnWorker(engine, () => true); WpfTestApp.Pump(); }
        WaitUntil(() => model.Pages.All(p => p.PendingPixelWidth == 0 && p.PendingThumbnail is null));
    }

    private void DescribeVisuals(string label, DependencyObject root, ItemsControl items)
    {
        var descendants = WpfTestApp.Descendants(root).ToArray();
        var containers = Enumerable.Range(0, items.Items.Count).Select(items.ItemContainerGenerator.ContainerFromIndex).Where(c => c is not null).ToArray();
        var sizes = containers.Select(c => WpfTestApp.Descendants(c!).Count()).ToArray();
        var panels = WpfTestApp.Descendants(items).OfType<Panel>().Where(p => p.IsItemsHost && ItemsControl.GetItemsOwner(p) == items).ToArray();
        Log($"VISUAL {label} descendants={descendants.Length - 1} ImageElements={descendants.OfType<Image>().Count()} ImageSources={descendants.OfType<Image>().Count(i => i.Source is not null)} Items={items.Items.Count} Generator.Items={items.ItemContainerGenerator.Items.Count} Realized={containers.Length} perContainer(min/mean/max)={(sizes.Length == 0 ? "0/0/0" : $"{sizes.Min()}/{sizes.Average():F1}/{sizes.Max()}")} panels={string.Join(",", panels.Select(p => p.GetType().Name))} IsVirtualizing={VirtualizingPanel.GetIsVirtualizing(items)} mode={VirtualizingPanel.GetVirtualizationMode(items)} CanContentScroll={ScrollViewer.GetCanContentScroll(items)}");
    }

    private void InspectRetention(MainViewModel model, MainWindow? window)
    {
        Log($"RETENTION images alive={Alive(_images)}/{_images.Count}");
        Log("RETENTION services: RecentFiles stores paths/metadata; inspected MainViewModel undo/version/clipboard/pending fields above. No global BitmapSource counter exists.");
        if (Alive(_images) == 0)
        {
            Log("No sampled BitmapSource survived; no holder search needed. PDFium has an instance document registry and page cache, but no global document/page/bitmap counters. Native render bitmap handles are local variables destroyed in finally.");
            return;
        }
        // Read fields only: no property evaluation (except explicit safe diagnostics above), no mutation.
        var roots = new List<(string Path, object Value)> { ("MainViewModel", model) };
        if (window is not null) roots.Add(("MainWindow", window));
        foreach (var assembly in new[] { typeof(MainViewModel).Assembly, typeof(PdfiumEngine).Assembly, typeof(BitmapSource).Assembly, typeof(Image).Assembly, typeof(Freezable).Assembly }.Distinct())
        {
            // Restrict static reads to initialized app services / imaging types; probing every app type
            // could run unrelated static constructors and touch real settings or contaminate measurements.
            foreach (var type in assembly.GetTypes().Where(t => t == typeof(MainViewModel) || t == typeof(RecentFiles) ||
                t == typeof(BitmapSource) || t == typeof(Image) || t == typeof(Freezable) ||
                t.FullName is "System.Windows.Media.Imaging.ImagingCache" or "System.Windows.Media.MediaContext"))
            {
                foreach (var field in type.GetFields(StaticFields).Where(f => !f.IsLiteral && !f.FieldType.IsValueType && f.FieldType != typeof(string)))
                {
                    try { if (field.GetValue(null) is { } value) roots.Add(($"{type.FullName}.{field.Name}", value)); }
                    catch (Exception ex) when (ex is MemberAccessException or TypeInitializationException or NotSupportedException) { }
                }
            }
        }
        Log($"RETENTION inspected roots={roots.Count}; search depth<=6, nodes<=30000; WeakReference targets excluded; no result is not proof of no roots.");
        foreach (var reference in _images)
        {
            if (!reference.TryGetTarget(out var bitmap)) continue;
            Log($"ALIVE bitmap {bitmap.PixelWidth}x{bitmap.PixelHeight} frozen={bitmap.IsFrozen}; paths={FindPaths(roots, bitmap)}");
            Log("BITMAP fields/events/Freezable handlers " + string.Join("; ", Fields(bitmap.GetType()).Where(f =>
                f.Name.Contains("handler", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("event", StringComparison.OrdinalIgnoreCase) ||
                f.Name.Contains("context", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("wic", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("channel", StringComparison.OrdinalIgnoreCase))
                .Select(f => DescribeField(bitmap, f))));
        }
        Log("PDFIUM counters: engine _openDocuments is instance-owned; _pageCache/_handle/_closed readable. No global live document/page/bitmap counter; native bitmap handles are local variables destroyed in finally. Registry=0 cannot rule out internal PDFium allocator caches.");
    }

    private static IEnumerable<FieldInfo> Fields(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
            foreach (var field in current.GetFields(InstanceFields | BindingFlags.DeclaredOnly)) yield return field;
    }

    private static string DescribeField(object owner, FieldInfo field)
    {
        var value = field.GetValue(owner);
        return $"{field.Name}={(value is null ? "null" : value is Task task ? $"Task:{task.Status}" : value.GetType().IsPrimitive || value is IntPtr ? value.ToString() : value.GetType().Name + (Count(value) >= 0 ? $"[{Count(value)}]" : ""))}";
    }

    private static string FindPaths(List<(string Path, object Value)> roots, object target)
    {
        var queue = new Queue<(string Path, object Value, int Depth)>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var root in roots) queue.Enqueue((root.Path, root.Value, 0));
        var found = new List<string>();
        while (queue.Count > 0 && seen.Count < 30000)
        {
            var (path, value, depth) = queue.Dequeue();
            if (ReferenceEquals(value, target)) { found.Add(path); if (found.Count == 5) break; }
            if (!seen.Add(value) || depth >= 6 || value is string or Type or WeakReference ||
                value.GetType().IsGenericType && value.GetType().GetGenericTypeDefinition() == typeof(WeakReference<>)) continue;
            if (value is Array array)
            {
                if (array.GetType().GetElementType()!.IsPrimitive) continue;
                for (var i = 0; i < Math.Min(array.Length, 1024); i++)
                    if (array.GetValue(i) is { } child) queue.Enqueue(($"{path}[{i}]", child, depth + 1));
            }
            else
            {
                foreach (var field in Fields(value.GetType()).Where(f => !f.FieldType.IsPointer && !f.FieldType.IsPrimitive && f.FieldType != typeof(string)))
                {
                    try { if (field.GetValue(value) is { } child) queue.Enqueue(($"{path}.{field.Name}", child, depth + 1)); }
                    catch (Exception ex) when (ex is MemberAccessException or NotSupportedException) { }
                }
            }
        }
        return found.Count == 0 ? $"none in bounded graph ({seen.Count} nodes)" : string.Join(" | ", found);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private List<PageViewModel> CreateBitmapPages()
    {
        var pages = new List<PageViewModel>();
        var pixels = new byte[1536 * 1536 * 4];
        Array.Fill(pixels, (byte)220);
        for (var i = 0; i < 12; i++)
        {
            var page = new PageViewModel(i, new PdfPageSize(612, 792));
            page.SetImage(BitmapFactory.Create(new PdfBitmap(1536, 1536, 1536 * 4, pixels)), 1536);
            TrackImageAndPage(page);
            pages.Add(page);
        }
        return pages;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReleaseBitmapPages(List<PageViewModel> pages)
    {
        foreach (var page in pages) page.ReleaseImage();
    }

    private static void FullGc()
    {
        WpfTestApp.Pump();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        WpfTestApp.Pump();
    }

    private static void PumpFor(TimeSpan duration)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < duration)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            WpfTestApp.Pump();
            Thread.Sleep(10);
        }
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

    private static void WaitForSignatures(MainViewModel model) => WpfTestApp.Await((Task)Field(model, "_signatureLoadTask")!);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CloseTab(MainWindow window, MainViewModel model)
    {
        var detachedLastPage = model.Pages.LastOrDefault();
        WaitForSignatures(model);
        WpfTestApp.Await((Task)typeof(MainWindow).GetMethod("CloseTabAsync", InstanceFields)!.Invoke(window, [model])!);
        WpfTestApp.Layout(window);
        Assert.False(model.HasDocument);
        Log($"CLOSE immediate Pages={model.Pages.Count}; detached last page Image={detachedLastPage?.Image is not null}, Thumbnail={detachedLastPage?.Thumbnail is not null}, Detail={detachedLastPage?.DetailImage is not null}, RenderedPixelWidth={detachedLastPage?.RenderedPixelWidth}; temporary strong inspection reference ends on return, before measured GC.");
    }

    private static void WaitUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(30)) { WpfTestApp.Pump(); Thread.Sleep(10); }
        Assert.True(done(), "Render/queue did not settle within 30 seconds.");
    }

    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "plan.md")) && Directory.Exists(Path.Combine(directory.FullName, "tests", "Yrk.PdfStudio.Core.Tests"))) return directory.FullName;
        throw new DirectoryNotFoundException("Run diagnosis with OutDir inside the repository.");
    }

    // Native diagnostics: all byte totals below use pointer-sized Win32 fields (x64 and x86).
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public nuint RegionSize;
        public uint State, Protect, Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HeapInformation
    {
        public uint Size;
        public nuint Allocated, Committed, Reserved, MaximumReserve;
    }

    private sealed record HeapReading(IntPtr[] Handles, ulong Busy, ulong Committed, ulong Reserved, int Failures, string[] Rows);
    private sealed record AddressReading(ulong Private, ulong Mapped, ulong Image, ulong HeapBase, ulong Executable, int Regions, string[] Largest);

    private static IntPtr[] HeapHandles()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var count = GetProcessHeaps(0, null);
            if (count == 0) throw new InvalidOperationException($"GetProcessHeaps failed: {Marshal.GetLastWin32Error()}");
            var handles = new IntPtr[count + 16];
            var actual = GetProcessHeaps((uint)handles.Length, handles);
            if (actual > 0 && actual <= handles.Length) return handles.Take((int)actual).ToArray();
        }
        throw new InvalidOperationException("Process heap list kept changing.");
    }

    private static HeapReading ReadHeaps()
    {
        var handles = HeapHandles();
        ulong busy = 0, committed = 0, reserved = 0;
        var failures = 0;
        var rows = new List<string>();
        foreach (var heap in handles)
        {
            var info = new HeapInformation { Size = (uint)Marshal.SizeOf<HeapInformation>() };
            if (HeapSummary(heap, 0, ref info))
            {
                busy += info.Allocated; committed += info.Committed; reserved += info.Reserved;
                rows.Add($"0x{heap.ToInt64():X}:busy={info.Allocated},commit={info.Committed},reserve={info.Reserved}");
            }
            else { failures++; rows.Add($"0x{heap.ToInt64():X}:error={Marshal.GetLastWin32Error()}"); }
        }
        return new(handles, busy, committed, reserved, failures, rows.ToArray());
    }

    private static AddressReading ScanAddressSpace(IntPtr[] heaps)
    {
        var heapBases = new HashSet<IntPtr>();
        foreach (var heap in heaps)
            if (VirtualQuery(heap, out var region, (nuint)Marshal.SizeOf<MemoryBasicInformation>()) != 0) heapBases.Add(region.AllocationBase);
        ulong privateBytes = 0, mapped = 0, image = 0, heapBytes = 0, executable = 0;
        var groups = new Dictionary<IntPtr, ulong>();
        var count = 0;
        ulong address = 0;
        while (address < (Environment.Is64BitProcess ? 0x00007FFFFFFF0000UL : 0x7FFF0000UL))
        {
            if (VirtualQuery(new IntPtr(unchecked((long)address)), out var region, (nuint)Marshal.SizeOf<MemoryBasicInformation>()) == 0) break;
            var size = (ulong)region.RegionSize;
            if (region.State == 0x1000) // MEM_COMMIT
            {
                count++;
                if (region.Type == 0x20000) // MEM_PRIVATE
                {
                    privateBytes += size;
                    if (heapBases.Contains(region.AllocationBase)) heapBytes += size;
                    if ((region.Protect & 0xF0) != 0) executable += size;
                    groups[region.AllocationBase] = groups.GetValueOrDefault(region.AllocationBase) + size;
                }
                else if (region.Type == 0x40000) mapped += size;
                else if (region.Type == 0x1000000) image += size;
            }
            var next = unchecked((ulong)region.BaseAddress.ToInt64()) + size;
            if (size == 0 || next <= address) break;
            address = next;
        }
        return new(privateBytes, mapped, image, heapBytes, executable, count,
            groups.OrderByDescending(p => p.Value).Take(8).Select(p => $"0x{p.Key.ToInt64():X}={p.Value}").ToArray());
    }

    private void CompactHeaps()
    {
        var results = new List<string>();
        foreach (var heap in HeapHandles())
        {
            Marshal.SetLastPInvokeError(0);
            var largest = HeapCompact(heap, 0);
            results.Add($"0x{heap.ToInt64():X}:largestFree={largest},error={Marshal.GetLastWin32Error()}");
        }
        Log("HEAPCOMPACT " + string.Join("; ", results));
        try { Log("UCRT _heapmin=" + HeapMin()); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Log("UCRT _heapmin unavailable: " + ex.GetType().Name); }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nuint VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, nuint length);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetProcessHeaps(uint count, [Out] IntPtr[]? heaps);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HeapSummary(IntPtr heap, uint flags, ref HeapInformation summary);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nuint HeapCompact(IntPtr heap, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

    [DllImport("psapi.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("ucrtbase.dll", EntryPoint = "_heapmin", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int HeapMin();
}
