using System.Security.Cryptography;
using System.Net.Http;
using System.Windows.Threading;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Scanning;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Ocr;
using Yrk.PdfStudio.Core.Pdf.Scan;

namespace Yrk.PdfStudio.Core.Tests;

[Collection("WPF Application")]
public sealed class ScanEpsonRegressionTests
{
    private static readonly HttpClient Client = new();
    private static OcrLanguageData Data(ScanSession session)
    {
        var folder = Directory.CreateDirectory(Path.Combine(session.DirectoryPath, "osd")).FullName;
        byte[] payload = [1, 2, 3];
        File.WriteAllBytes(Path.Combine(folder, "osd.traineddata"), payload);
        return new(folder, Client, new Dictionary<string, (string, long)>
            { ["osd"] = (Convert.ToHexStringLower(SHA256.HashData(payload)), payload.Length) });
    }

    [Theory]
    [InlineData(ScanAdjustmentScope.ThisPage)]
    [InlineData(ScanAdjustmentScope.Selected)]
    [InlineData(ScanAdjustmentScope.AllPages)]
    public void Enabling_rotates_every_page_whatever_the_scope_preserves_crop_and_supports_undo_without_rotating_twice(ScanAdjustmentScope scope) => Run(async () =>
    {
        using var session = new ScanSession();
        var data = Data(session);
        for (var i = 0; i < 3; i++) session.Add(ScanSessionTests.Page(100, 160));
        var detector = new Detector();
        var model = new ScanViewModel(session, new FakeScannerService(), Dispatcher.CurrentDispatcher)
        { Settings = new(AutoCrop: false, AutoStraighten: false), Processor = new(new WpfImageCodec(), detector, data.Folder) };
        await model.LoadPagesAsync();
        model.Select(0);
        if (scope == ScanAdjustmentScope.Selected) model.Select(1, control: true);
        model.SetAdjustmentScope(scope);
        var crop = new NormalizedRect(.1, .2, .3, .4);
        model.Pages[0].Page.Crop = crop;
        await model.SetAutoOrientationAsync(true, data, () => throw new Exception("Must not download"));
        const int count = 3; // every page, even when "Apply to" is this page or the selection
        Assert.Equal(count, detector.Calls);
        Assert.Equal(count, model.Pages.Count(p => p.Page.Rotation == 180));
        Assert.Equal(.6, model.Pages[0].Page.Crop!.Value.X, 10);
        Assert.Equal(.4, model.Pages[0].Page.Crop!.Value.Y, 10);
        Assert.Equal(.3, model.Pages[0].Page.Crop!.Value.Width, 10);
        Assert.Equal(.4, model.Pages[0].Page.Crop!.Value.Height, 10);
        Assert.Equal("Automatically rotated 3 pages", model.AdjustmentMessage);
        await model.SetAutoOrientationAsync(false, data, () => Task.FromResult(false));
        await model.SetAutoOrientationAsync(true, data, () => Task.FromResult(false));
        Assert.Equal(count, detector.Calls);
        await model.UndoAsync();
        Assert.All(model.Pages, p => Assert.Equal(0, p.Page.Rotation));
        Assert.Equal(crop, model.Pages[0].Page.Crop);
        await model.RedoAsync();
        Assert.Equal(count, model.Pages.Count(p => p.Page.Rotation == 180));
    });

    [Theory]
    [InlineData(ScanSource.Flatbed, 1)]
    [InlineData(ScanSource.Flatbed, 3)]
    [InlineData(ScanSource.Feeder, 3)]
    [InlineData(ScanSource.Duplex, 4)]
    public void Every_received_scan_page_rotates_and_batch_is_undoable(ScanSource source, int count) => Run(async () =>
    {
        using var session = new ScanSession();
        var data = Data(session);
        var detector = new Detector();
        var scanner = new FakeScannerService { PageCount = count };
        var model = new ScanViewModel(session, scanner, Dispatcher.CurrentDispatcher)
        { Settings = new(Dpi: 75, Source: source, AutoCrop: false, AutoStraighten: false),
            Processor = new(new WpfImageCodec(), detector, data.Folder) };
        await model.SetAutoOrientationAsync(true, data, () => Task.FromResult(false));
        await model.ScanAsync(FakeScannerService.Device, () => { });
        Assert.Equal(count, detector.Calls);
        Assert.Equal(count, model.Pages.Count);
        Assert.All(model.Pages, p => { Assert.Equal(180, p.Page.Rotation); Assert.NotNull(p.Thumbnail); });
        await model.AutoCropAsync();
        Assert.Equal(count, detector.Calls);
        await model.UndoAsync(); // auto adjust
        await model.UndoAsync(); // scan batch
        Assert.Empty(model.Pages);
        await model.RedoAsync();
        Assert.All(model.Pages, p => Assert.Equal(180, p.Page.Rotation));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blank_pages_are_listed_after_scanning_or_enabling_auto_rotation(bool enableBeforeScan) => Run(async () =>
    {
        using var session = new ScanSession();
        var data = Data(session);
        var detector = new Detector(bitmap => bitmap.Pixels[0] switch { 0 => 180, 128 => 0, _ => null });
        var model = new ScanViewModel(session, new MixedPagesScanner(), Dispatcher.CurrentDispatcher)
        {
            Settings = new(Dpi: 150, AutoCrop: false, AutoStraighten: false),
            Processor = new(new WpfImageCodec(), detector, data.Folder),
        };
        Task EnableAsync() => model.SetAutoOrientationAsync(true, data, () => throw new InvalidOperationException("Installed"));
        if (enableBeforeScan) await EnableAsync();
        await model.ScanAsync(FakeScannerService.Device, () => { });
        if (!enableBeforeScan) await EnableAsync();

        const string message = "Couldn't read text direction on page {0} - rotate by hand";
        Assert.Equal(Loc.F(message, "2, 4"), model.OrientationNotice);
        Assert.Equal("อ่านทิศทางตัวหนังสือไม่ชัด หน้า {0} — หมุนเองได้", Loc.InThai(message));
        Assert.Equal(new[] { 180, 0, 0, 0 }, model.Pages.Select(p => p.Page.Rotation));

        model.Select(1);
        await model.RotateSelectedAsync(90);
        Assert.Equal(Loc.F(message, "4"), model.OrientationNotice);
        await model.UndoAsync();
        Assert.Equal(Loc.F(message, "2, 4"), model.OrientationNotice);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Missing_or_oversized_card_crop_keeps_session_and_can_be_fixed(bool back, bool oversized) => Run(async () =>
    {
        using var session = new ScanSession();
        var original = session.Add(ScanSessionTests.Page(20, 30));
        var scanner = new FakeScannerService { PageCount = 1 }; // Document, not a detectable card.
        var model = new ScanViewModel(session, scanner, Dispatcher.CurrentDispatcher) { Settings = new(Dpi: 75) };
        await model.ScanCardAsync(FakeScannerService.Device);
        await model.ScanCardAsync(FakeScannerService.Device);
        var front = model.CardFront!;
        var rear = model.CardBack!;
        var valid = new NormalizedRect(.2, .2, .4, .15);
        front.Page.Crop = rear.Page.Crop = valid;
        var invalid = back ? rear : front;
        invalid.Page.Crop = oversized ? new(0, 0, 1, 1) : null;
        await model.ScanCardAsync(FakeScannerService.Device);
        Assert.Same(front, model.CardFront); Assert.Same(rear, model.CardBack);
        Assert.Same(invalid, model.TemporaryPreview);
        Assert.Equal(original, Assert.Single(session.Pages));
        Assert.Empty(model.Pages);
        Assert.Contains(back ? "Back" : "Front", model.AdjustmentMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(front.Page.FilePath)); Assert.True(File.Exists(rear.Page.FilePath));
        invalid.Page.Crop = valid;
        await model.ScanCardAsync(FakeScannerService.Device);
        Assert.Single(model.Pages); Assert.Equal(2, session.Pages.Count);
        Assert.Null(model.CardFront); Assert.Null(model.CardBack);
    });

    [Theory]
    [InlineData(2480, 3508)]
    [InlineData(120, 4200)]
    public void Osd_at_300_dpi_uses_the_original_bitmap_without_resampling(int width, int height)
    {
        using var session = new ScanSession();
        var data = Data(session);
        var detector = new Detector();
        var page = ScanSessionTests.Page(width, height);
        page.Bitmap.Pixels[0] = 211;
        new ScanPageProcessor(new WpfImageCodec(), detector, data.Folder).DetectOrientation(page);
        Assert.Same(page.Bitmap, detector.Bitmap);
    }

    [Theory]
    [InlineData(150, 4, 8)]
    [InlineData(1, 16, 3508)]
    public void Osd_upscaling_is_capped_and_leaves_the_source_untouched(int dpi, int width, int expectedSide)
    {
        using var session = new ScanSession();
        var data = Data(session);
        var detector = new Detector();
        var page = ScanSessionTests.Page(width, 2) with { DpiX = dpi, DpiY = dpi };
        page.Bitmap.Pixels[0] = 0;
        var original = page.Bitmap.Pixels.ToArray();
        new ScanPageProcessor(new WpfImageCodec(), detector, data.Folder).DetectOrientation(page);

        Assert.Equal(expectedSide, detector.Bitmap!.Width);
        Assert.Equal((int)Math.Round(2.0 * expectedSide / width), detector.Bitmap.Height);
        Assert.InRange(detector.Bitmap.Pixels[4 * (expectedSide / width)], 1, 254);
        Assert.Equal(original, page.Bitmap.Pixels);
    }

    private sealed class Detector(Func<PdfBitmap, int?>? detect = null) : IScanOrientationDetector
    {
        public int Calls { get; private set; }
        public PdfBitmap? Bitmap { get; private set; }
        public int? Detect(PdfBitmap bitmap, string tessdataFolder, CancellationToken cancellationToken)
        { Calls++; Bitmap = bitmap; return detect is null ? 180 : detect(bitmap); }
    }

    private sealed class MixedPagesScanner : IScannerService
    {
        public Task<IReadOnlyList<ScanDevice>> ListDevicesAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<ScanCapabilities> GetCapabilitiesAsync(ScanDevice device, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task ScanAsync(ScanDevice device, ScanSettings settings, IProgress<ScannedPage> progress, CancellationToken cancellationToken = default)
        {
            for (var i = 0; i < 4; i++)
            {
                var page = ScanSessionTests.Page(40, 60) with { DpiX = settings.Dpi, DpiY = settings.Dpi };
                if (i % 2 == 0) page.Bitmap.Pixels[0] = (byte)(i * 64);
                progress.Report(page);
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void Missing_or_invalid_osd_is_logged_without_throwing()
    {
        using var session = new ScanSession();
        var messages = new List<string>();
        var page = ScanSessionTests.Page(100, 160);
        var processor = new ScanPageProcessor(new WpfImageCodec(), tessdataFolder: session.DirectoryPath, log: messages.Add);
        Assert.Equal(0, processor.DetectOrientation(page));
        Assert.Contains(messages, m => m.Contains("missing", StringComparison.OrdinalIgnoreCase));
        messages.Clear();
        File.WriteAllBytes(Path.Combine(session.DirectoryPath, "osd.traineddata"), [1, 2, 3]);
        Assert.Equal(0, processor.DetectOrientation(page));
        Assert.Contains(messages, m => m.Contains("Exception", StringComparison.Ordinal));
    }

    private static void Run(Func<Task> action) => Sta.Run(() =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var task = action();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (task.IsCompleted) { timer.Stop(); frame.Continue = false; } };
        timer.Start(); Dispatcher.PushFrame(frame); task.GetAwaiter().GetResult();
        return true;
    });
}
