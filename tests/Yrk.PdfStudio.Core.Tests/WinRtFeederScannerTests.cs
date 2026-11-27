using System.Runtime.InteropServices;
using Windows.Devices.Scanners;
using Windows.Graphics.Printing;
using Yrk.PdfStudio.App.Localization;
using Yrk.PdfStudio.App.Scanning;
using Yrk.PdfStudio.Core.Pdf.Scan;
using ErrorCatalog = Yrk.PdfStudio.App.Services.ErrorCatalog;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class WinRtFeederScannerTests
{
    [Fact]
    public async Task Throwing_Cancel_still_waits_for_the_writer_before_temp_cleanup()
    {
        string? folder = null;
        var writer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelCalls = 0;
        var closed = false;
        await WinRtFeederScanner.WithTemporaryFolderAsync(async directory =>
        {
            folder = directory;
            var path = Path.Combine(directory, "Image.bmp");
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            var finish = WinRtFeederScanner.FinishOperationAsync(writer.Task, () => throw new InvalidOperationException(),
                () => { cancelCalls++; throw new System.Runtime.InteropServices.COMException("Cancel failed"); },
                () => { Assert.True(File.Exists(path)); closed = true; });
            Assert.Equal(1, cancelCalls);
            Assert.False(finish.IsCompleted);
            Assert.True(Directory.Exists(directory));
            writer.SetException(new IOException("Original scan failure"));
            await finish.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(closed);
        });
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Failed_task_bridge_waits_for_terminal_status_before_close()
    {
        var polls = 0;
        var cancelled = false;
        var closed = false;
        await WinRtFeederScanner.FinishOperationAsync(null, () => ++polls < 3,
            () => cancelled = true, () => { Assert.Equal(3, polls); closed = true; });
        Assert.True(cancelled);
        Assert.True(closed);
    }

    [Fact]
    public async Task Driver_that_never_stops_is_abandoned_after_the_limit()
    {
        var never = new TaskCompletionSource();
        var closed = false;
        await WinRtFeederScanner.FinishOperationAsync(never.Task, () => true, () => { }, () => closed = true,
            TimeSpan.FromMilliseconds(100)).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(closed);
        Assert.False(never.Task.IsCompleted);
    }

    [Fact]
    public async Task Hung_job_without_a_task_bridge_is_abandoned_after_the_limit()
    {
        var closed = false;
        await WinRtFeederScanner.FinishOperationAsync(null, () => true, () => { }, () => closed = true,
            TimeSpan.FromMilliseconds(100)).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(closed);
    }

    [Theory]
    [InlineData(ImageScannerColorMode.Color, "Jpeg,Png,DeviceIndependentBitmap", ImageScannerFormat.Jpeg)]
    [InlineData(ImageScannerColorMode.Grayscale, "Png,DeviceIndependentBitmap", ImageScannerFormat.Png)]
    [InlineData(ImageScannerColorMode.Monochrome, "Jpeg,Png,DeviceIndependentBitmap", ImageScannerFormat.Png)]
    [InlineData(ImageScannerColorMode.Monochrome, "Jpeg,DeviceIndependentBitmap", ImageScannerFormat.DeviceIndependentBitmap)]
    [InlineData(ImageScannerColorMode.Color, "DeviceIndependentBitmap", ImageScannerFormat.DeviceIndependentBitmap)]
    public void Compressed_formats_come_first_and_black_and_white_stays_lossless(ImageScannerColorMode mode, string supported,
        ImageScannerFormat expected)
    {
        var set = supported.Split(',').Select(Enum.Parse<ImageScannerFormat>).ToHashSet();
        Assert.Equal(expected, WinRtFeederScanner.PickFormat(mode, set.Contains));
    }

    [Fact]
    public void No_usable_format_falls_back_before_scanning()
        => Assert.Null(WinRtFeederScanner.PickFormat(ImageScannerColorMode.Monochrome, f => f == ImageScannerFormat.Jpeg));

    [Theory]
    [InlineData("Original", true, PrintMediaSize.IsoA4)]
    [InlineData("Original", false, PrintMediaSize.NorthAmericaLetter)]
    [InlineData("A3", true, PrintMediaSize.IsoA3)]
    [InlineData("A4", false, PrintMediaSize.IsoA4)]
    [InlineData("A5", true, PrintMediaSize.IsoA5)]
    [InlineData("JisB4", true, PrintMediaSize.JisB4)]
    [InlineData("JisB5", true, PrintMediaSize.JisB5)]
    [InlineData("Letter", true, PrintMediaSize.NorthAmericaLetter)]
    [InlineData("Legal", true, PrintMediaSize.NorthAmericaLegal)]
    public void Paper_size_and_feed_orientation_are_sent_as_a_supported_pair(string id, bool metric, PrintMediaSize size)
    {
        var notices = new List<string>();
        var settings = new ScanSettings(Source: ScanSource.Feeder, PaperSizeId: id);
        Assert.Equal((size, PrintOrientation.Portrait), WinRtFeederScanner.PickPageSize(settings, metric,
            (candidate, orientation) => candidate == size && orientation == PrintOrientation.Portrait, notices));
        Assert.Equal((size, PrintOrientation.Landscape), WinRtFeederScanner.PickPageSize(settings with
            { PaperFeed = ScanPaperFeed.LongEdgeFirst }, metric,
            (candidate, orientation) => candidate == size && orientation == PrintOrientation.Landscape, notices));
        Assert.Empty(notices);
    }

    [Theory]
    [InlineData("Custom")]
    [InlineData("A6")]
    [InlineData("Unknown")]
    public void Unmapped_sizes_keep_the_driver_defaults(string id)
    {
        var notices = new List<string>();
        Assert.Null(WinRtFeederScanner.PickPageSize(new(PaperFeed: ScanPaperFeed.LongEdgeFirst, PaperSizeId: id), true,
            (_, _) => throw new InvalidOperationException("The driver should not be queried."), notices));
        Assert.Empty(notices);
    }

    [Theory]
    [InlineData("A4", PrintMediaSize.IsoA3)]
    [InlineData("A5", PrintMediaSize.JisB4)]
    public void Unsupported_landscape_uses_the_narrowest_supported_portrait_that_fits(string id, PrintMediaSize expected)
    {
        var notices = new List<string>();
        var settings = new ScanSettings(PaperFeed: ScanPaperFeed.LongEdgeFirst, PaperSizeId: id);
        Assert.Equal((expected, PrintOrientation.Portrait), WinRtFeederScanner.PickPageSize(settings, true,
            (size, orientation) => orientation == PrintOrientation.Portrait && size is PrintMediaSize.IsoA3 or PrintMediaSize.JisB4, notices));
        Assert.Equal(WinRtFeederScanner.LargerPortraitNotice, Assert.Single(notices));
        Assert.NotEqual(WinRtFeederScanner.LargerPortraitNotice, Loc.InThai(WinRtFeederScanner.LargerPortraitNotice));
    }

    [Theory]
    [InlineData(ScanPaperFeed.LongEdgeFirst)]
    [InlineData(ScanPaperFeed.ShortEdgeFirst)]
    public void Unsupported_orientation_keeps_driver_defaults_when_portrait_is_too_narrow(ScanPaperFeed feed)
    {
        var notices = new List<string>();
        Assert.Null(WinRtFeederScanner.PickPageSize(new(PaperFeed: feed, PaperSizeId: "A4"), true,
            (size, orientation) => size == PrintMediaSize.NorthAmericaLegal && orientation == PrintOrientation.Portrait, notices));
        if (feed == ScanPaperFeed.LongEdgeFirst)
            Assert.Equal(WinRtFeederScanner.LongEdgeUnsupportedNotice, Assert.Single(notices));
        else
            Assert.Empty(notices);
        Assert.NotEqual(WinRtFeederScanner.LongEdgeUnsupportedNotice, Loc.InThai(WinRtFeederScanner.LongEdgeUnsupportedNotice));
    }

    [Fact]
    public async Task Already_terminal_job_is_closed_without_cancelling_or_replacing_its_failure()
    {
        var closed = false;
        var cancelled = false;
        await WinRtFeederScanner.FinishOperationAsync(Task.FromException(new IOException("Original failure")),
            () => throw new InvalidOperationException(), () => cancelled = true,
            () => { closed = true; throw new InvalidOperationException("Close failed"); });
        Assert.True(closed);
        Assert.False(cancelled);
    }

    [Theory]
    [InlineData(ScanSource.Feeder)]
    [InlineData(ScanSource.Duplex)]
    public async Task Feeder_route_passes_only_the_selected_WIA_PnP_id_on_an_MTA(ScanSource source)
    {
        var epson = new InventoryEntry("wia-epson", @"\\?\swd#dafwsdprovider#epson");
        var toshiba = new InventoryEntry("wia-toshiba", @"\\?\swd#escl#toshiba");
        var calls = 0;
        var settings = new ScanSettings(Source: source);
        var scanner = new WiaScannerService(() =>
        {
            Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
            return new Inventory(epson, toshiba);
        }, (pnp, actual, sink, _) =>
        {
            calls++;
            Assert.Equal(ApartmentState.MTA, Thread.CurrentThread.GetApartmentState());
            Assert.Equal(toshiba.PnpId, pnp);
            Assert.Same(settings, actual);
            sink.Report(new(new(1, 1, 4, [0, 0, 0, 255]), 300, 300));
            return Task.FromResult(true);
        });
        var pages = new List<ScannedPage>();
        await scanner.ScanAsync(new("wia-toshiba", "A different display name"), settings,
            new ScanSessionTests.Sink<ScannedPage>(pages.Add));
        Assert.Equal(1, calls);
        Assert.Single(pages);
        Assert.Equal(0, epson.Connections);
        Assert.Equal(1, toshiba.Connections);
    }

    [Theory]
    [InlineData(ScanSource.Feeder, 0)]
    [InlineData(ScanSource.Duplex, 2)]
    [InlineData(ScanSource.Feeder, 3)]
    [InlineData(ScanSource.Duplex, null)]
    public async Task Feeder_preflight_uses_status_before_dispatching_a_scan(ScanSource source, int? status)
    {
        var device = new InventoryEntry("wia-scanner", "pnp-scanner", feeder: true);
        if (status is int flags) device.Driver.Properties = new(new WiaErrorMappingTests.TestProperty(3087, flags));
        var calls = 0;
        var scanner = new WiaScannerService(() => new Inventory(device), (_, _, _, _) =>
        {
            calls++;
            return Task.FromResult(true);
        });

        var scan = scanner.ScanAsync(new("wia-scanner", "Scanner"), new(Source: source),
            new ScanSessionTests.Sink<ScannedPage>(_ => Assert.Fail("No page expected")));
        if (status is 0 or 2)
        {
            var error = await Assert.ThrowsAsync<ScannerException>(() => scan);
            Assert.Equal("YRK-SCN-004", ErrorCatalog.ForScanner(error).Code);
            Assert.Equal(unchecked((int)0x80210003), error.HResult);
            Assert.Equal(0, calls);
        }
        else
        {
            await scan;
            Assert.Equal(1, calls);
        }
        Assert.Equal(0, device.Driver.Acquisition.Transfers);
    }

    [Fact]
    public void Unreadable_feeder_status_allows_scanning()
        => WiaScannerService.EnsureFeederHasPaper(() => throw new COMException("Optional property is unavailable"));

    [Fact]
    public async Task Scanner_timeouts_keep_the_slow_response_guidance_even_after_cancellation()
    {
        var hresult = unchecked((int)0x800705B4);
        var pending = new TaskCompletionSource<int>();
        var cancelTimeout = await Assert.ThrowsAsync<ScannerException>(() =>
            WinRtFeederScanner.WaitForCancelledOperationAsync(pending.Task, TimeSpan.Zero));
        ScannerException[] errors = [WiaScannerService.MapError(hresult),
            WinRtFeederScanner.MapFailure(new COMException("Driver timeout", hresult), true, false),
            WinRtFeederScanner.MapFailure(cancelTimeout, true, true)];
        foreach (var error in errors)
        {
            Assert.Equal(hresult, error.HResult);
            var info = ErrorCatalog.ForScanner(error);
            Assert.Equal("YRK-SCN-009", info.Code);
            Assert.Equal("The scanner is responding slowly.", info.Message);
            Assert.Equal("Try 150 dpi, or use the scanner maker's driver or a USB cable.", info.NextStep);
            Assert.NotEqual(info.Message, Loc.InThai(info.Message));
            Assert.NotEqual(info.NextStep, Loc.InThai(info.NextStep));
        }
    }

    [Theory]
    [InlineData(ScanPaperFeed.ShortEdgeFirst)]
    [InlineData(ScanPaperFeed.LongEdgeFirst)]
    public async Task WinRT_unavailable_uses_original_WIA_feeder_and_adds_a_notice(ScanPaperFeed feed)
    {
        var device = new InventoryEntry("wia-epson", "pnp-epson", feeder: true);
        var scanner = new WiaScannerService(() => new Inventory(device), (pnp, _, _, _) =>
        {
            Assert.Equal(device.PnpId, pnp);
            return Task.FromResult(false);
        });
        var pages = new List<ScannedPage>();
        await scanner.ScanAsync(new("wia-epson", "Epson"), new(Source: ScanSource.Feeder, PaperFeed: feed),
            new ScanSessionTests.Sink<ScannedPage>(pages.Add));
        var notices = Assert.Single(pages).Notices!;
        Assert.Contains(WinRtFeederScanner.FallbackNotice, notices);
        Assert.Equal(feed == ScanPaperFeed.LongEdgeFirst, notices.Contains(WinRtFeederScanner.LongEdgeUnsupportedNotice));
        Assert.Equal(2, device.Connections);
        Assert.Equal(2, device.Driver.Acquisition.Transfers);
    }

    [Fact]
    public async Task Flatbed_never_reads_PnP_or_calls_WinRT()
    {
        var driver = new WiaErrorMappingTests.TestDevice(false, 1);
        var scanner = new WiaScannerService(() => new WiaErrorMappingTests.TestManager(driver),
            (_, _, _, _) => throw new InvalidOperationException("Flatbed must stay on WIA"));
        var pages = new List<ScannedPage>();
        await scanner.ScanAsync(new("test-device", "Glass"), new(),
            new ScanSessionTests.Sink<ScannedPage>(pages.Add));
        Assert.Single(pages);
        Assert.Equal(1, driver.Acquisition.Transfers);
    }

    [Theory]
    [InlineData(0x80210003u)]
    [InlineData(0x80210002u)]
    [InlineData(0x80210006u)]
    [InlineData(0x80210001u)]
    [InlineData(0x80004004u)]
    public void WinRT_failures_reuse_existing_hresult_kind_and_message(uint hresult)
    {
        var original = new System.Runtime.InteropServices.COMException("Simulated", unchecked((int)hresult));
        var expected = WiaScannerService.MapError(original.HResult);
        var actual = WinRtFeederScanner.MapFailure(original, true, false);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(expected.HResult, actual.HResult);
        Assert.Same(original, actual.InnerException);
        Assert.True(actual.TransferStarted);
    }

    [Theory]
    [InlineData(@"\\?\swd#dafwsdprovider#urn:uuid:epson#{scanner}", @"\\?\SWD#DAFWSDPROVIDER#URN:UUID:EPSON#{SCANNER}", true)]
    [InlineData(@"\\?\swd#escl#toshiba#{scanner}", @"\\?\swd#escl#toshiba#{scanner}", true)]
    [InlineData(@"\\?\swd#dafwsdprovider#epson", @"\\?\swd#escl#toshiba", false)]
    [InlineData("Epson การตลาด", "EPSONA6260B (L6270 Series)", false)]
    [InlineData(null, "only-one-scanner", false)]
    [InlineData("", "", false)]
    [InlineData(" ", " ", false)]
    [InlineData("id", null, false)]
    [InlineData("id", "id-other", false)]
    public void Device_match_requires_the_entire_PnP_id_ignoring_case(string? pnp, string? winRt, bool expected)
        => Assert.Equal(expected, WinRtFeederScanner.MatchesDevice(pnp, winRt));

    [Theory]
    [InlineData(ScanColorMode.Color, ImageScannerColorMode.Color)]
    [InlineData(ScanColorMode.Grayscale, ImageScannerColorMode.Grayscale)]
    [InlineData(ScanColorMode.BlackAndWhite, ImageScannerColorMode.Monochrome)]
    public void Supported_color_maps_without_a_notice(ScanColorMode requested, ImageScannerColorMode expected)
    {
        var notices = new List<string>();
        Assert.Equal(expected, WinRtFeederScanner.SelectColor(requested, _ => true, notices));
        Assert.Empty(notices);
    }

    [Theory]
    [InlineData(ScanColorMode.BlackAndWhite, ImageScannerColorMode.Grayscale, "Color mode adjusted from BlackAndWhite to Grayscale.")]
    [InlineData(ScanColorMode.Grayscale, ImageScannerColorMode.Color, "Color mode adjusted from Grayscale to Color.")]
    [InlineData(ScanColorMode.Color, ImageScannerColorMode.Monochrome, "Color mode adjusted from Color to BlackAndWhite.")]
    public void Unsupported_color_uses_nearest_supported_mode_and_existing_notice(ScanColorMode requested,
        ImageScannerColorMode available, string expectedNotice)
    {
        var notices = new List<string>();
        Assert.Equal(available, WinRtFeederScanner.SelectColor(requested, mode => mode == available, notices));
        Assert.Equal(expectedNotice, Assert.Single(notices));
    }

    [Theory]
    [InlineData(ScanSource.Feeder, true, false, false)]
    [InlineData(ScanSource.Feeder, false, false, false)]
    [InlineData(ScanSource.Duplex, true, true, false)]
    [InlineData(ScanSource.Duplex, false, false, true)]
    public void Duplex_falls_back_to_single_sided_only_when_unsupported(ScanSource source, bool supported,
        bool expected, bool hasNotice)
    {
        var notices = new List<string>();
        Assert.Equal(expected, WinRtFeederScanner.SelectDuplex(source, supported, notices));
        Assert.Equal(hasNotice, notices.Count > 0);
        if (hasNotice) Assert.Equal("Paper source adjusted from Duplex to Feeder.", Assert.Single(notices));
    }

    [Theory]
    [InlineData(300, 300, 300)]
    [InlineData(50, 75, 100)]
    [InlineData(1200, 600, 900)]
    public void Desired_dpi_clamps_each_axis_independently(int requested, float x, float y)
    {
        var desired = WinRtFeederScanner.DesiredDpi(requested,
            new() { DpiX = 75, DpiY = 100 }, new() { DpiX = 600, DpiY = 900 });
        Assert.Equal(x, desired.DpiX);
        Assert.Equal(y, desired.DpiY);
    }

    [Fact]
    public void Dpi_notices_use_actual_axes_and_invariant_decimal_format()
    {
        var notices = new List<string>();
        WinRtFeederScanner.AddDpiNotices(300, new() { DpiX = 299.5f, DpiY = 600 }, notices);
        Assert.Equal(new[] { "Actual horizontal DPI: 299.5 (requested 300).", "Actual vertical DPI: 600 (requested 300)." }, notices);
        notices.Clear();
        WinRtFeederScanner.AddDpiNotices(300, new() { DpiX = 300, DpiY = 300 }, notices);
        Assert.Empty(notices);
    }

    [Theory]
    [InlineData(0, 300)]
    [InlineData(300, -1)]
    [InlineData(float.NaN, 300)]
    [InlineData(300, float.PositiveInfinity)]
    public void Invalid_actual_dpi_keeps_the_existing_error(float x, float y)
    {
        var error = Assert.Throws<ScannerException>(() =>
            WinRtFeederScanner.AddDpiNotices(300, new() { DpiX = x, DpiY = y }, []));
        Assert.Equal(ScannerErrorKind.Other, error.Kind);
        Assert.Equal("The scanner returned an invalid DPI.", error.Message);
    }

    [Fact]
    public void Files_follow_creation_order_with_numeric_page_names_for_timestamp_ties()
    {
        var now = DateTime.UtcNow;
        var paths = WinRtFeederScanner.OrderFiles(new[]
        {
            ("Image (10).png", now), ("Image (2).png", now),
            ("z.bmp", now.AddSeconds(-1)), ("Image (1).png", now), ("a.bmp", now.AddSeconds(1))
        });
        Assert.Equal(new[] { "z.bmp", "Image (1).png", "Image (2).png", "Image (10).png", "a.bmp" }, paths);
        Assert.Empty(WinRtFeederScanner.OrderFiles([]));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancel")]
    public async Task Temporary_scan_files_are_removed_on_every_exit(string outcome)
    {
        string? folder = null;
        var operation = WinRtFeederScanner.WithTemporaryFolderAsync(async directory =>
        {
            folder = directory;
            Assert.Equal(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "YRK PDF", "scan")),
                Path.GetDirectoryName(directory));
            Assert.True(Guid.TryParseExact(Path.GetFileName(directory), "N", out _));
            await File.WriteAllBytesAsync(Path.Combine(directory, "Image (1).bmp"), [1, 2, 3]);
            if (outcome == "failure") throw new IOException("Simulated driver failure");
            if (outcome == "cancel") throw new OperationCanceledException();
        });
        if (outcome == "failure") await Assert.ThrowsAsync<IOException>(() => operation);
        else if (outcome == "cancel") await Assert.ThrowsAsync<OperationCanceledException>(() => operation);
        else await operation;
        Assert.NotNull(folder);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Missing_id_falls_back_without_activating_or_guessing_a_scanner()
        => Assert.False(await WinRtFeederScanner.TryScanAsync(null, new(Source: ScanSource.Feeder),
            new ScanSessionTests.Sink<ScannedPage>(_ => Assert.Fail("No page expected")), CancellationToken.None));

    [Fact]
    public async Task Pre_cancelled_job_keeps_existing_cancellation_error()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = await Assert.ThrowsAsync<ScannerException>(() => WinRtFeederScanner.TryScanAsync("unused",
            new(Source: ScanSource.Feeder), new ScanSessionTests.Sink<ScannedPage>(_ => Assert.Fail("No page expected")), cancellation.Token));
        Assert.Equal(ScannerErrorKind.Cancelled, error.Kind);
        Assert.Equal("Scanning was cancelled.", error.Message);
    }

    public sealed class Inventory(params InventoryEntry[] entries)
    {
        public WiaErrorMappingTests.AutomationItems<InventoryEntry> DeviceInfos { get; } = new(entries);
    }

    public sealed class InventoryEntry(string id, string pnpId, bool feeder = false)
    {
        public int Type { get; } = 1;
        public string DeviceID => id;
        public string PnpId => pnpId;
        public int Connections { get; private set; }
        public WiaErrorMappingTests.TestDevice Driver { get; } = new(feeder, 1);
        public WiaErrorMappingTests.AutomationItems<WiaErrorMappingTests.TestProperty> Properties { get; }
            = new(new WiaErrorMappingTests.TestProperty(7, "A name that does not match WinRT"), new(16, pnpId));
        public WiaErrorMappingTests.TestDevice Connect()
        {
            Connections++;
            return Driver;
        }
    }
}
