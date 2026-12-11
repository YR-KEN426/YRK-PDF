using System.Runtime.InteropServices;
using Windows.Devices.Scanners;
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
        var writer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closedBeforeDeletion = false;
        var failure = new IOException("Original scan failure");
        using var cancellation = new CancellationTokenSource();
        var scan = WinRtFeederScanner.RunScanOperationAsync<string>(directory =>
        {
            folder = directory;
            var path = Path.Combine(directory, "Image.bmp");
            File.WriteAllBytes(path, [1, 2, 3]);
            return Task.FromResult<(Func<Task<string>>, Func<bool>, Action, Action)>((() => writer.Task,
                () => throw new InvalidOperationException(),
                () => { cancelCalled.SetResult(); throw new COMException("Cancel failed"); },
                () => closedBeforeDeletion = File.Exists(path)));
        }, (_, _, error) => Assert.Same(failure, error), cancellation.Token);
        cancellation.Cancel();
        try
        {
            await cancelCalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(scan.IsCompleted);
            Assert.True(Directory.Exists(folder));
        }
        finally { writer.SetException(failure); }
        await scan.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(closedBeforeDeletion);
        Assert.False(Directory.Exists(folder));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancel")]
    public async Task Cancel_timeout_skips_reading_and_keeps_temp_files_until_driver_completion(string outcome)
    {
        string? path = null;
        var writer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closeCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        using var cancellation = new CancellationTokenSource();
        var scan = WinRtFeederScanner.RunScanOperationAsync<string>(directory =>
        {
            path = Path.Combine(directory, "Image.bmp");
            File.WriteAllBytes(path, [1, 2, 3]);
            return Task.FromResult<(Func<Task<string>>, Func<bool>, Action, Action)>((() => writer.Task,
                () => !writer.Task.IsCompleted, () => { },
                () => { closeCalled.SetResult(); throw new COMException("Close failed"); }));
        }, (_, _, _) => reads++, cancellation.Token, TimeSpan.Zero);
        cancellation.Cancel();
        try
        {
            var error = await Assert.ThrowsAsync<ScannerException>(() => scan.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(ErrorCatalog.ScannerTimeoutHResult, error.HResult);
            Assert.False(closeCalled.Task.IsCompleted);
            Assert.Equal(0, reads);
            Assert.NotNull(path);
            Assert.True(File.Exists(path));
            File.AppendAllText(path, "Still writing");
        }
        finally
        {
            if (outcome == "failure") writer.SetException(new IOException("Late failure"));
            else if (outcome == "cancel") writer.SetCanceled();
            else writer.SetResult("Done");
        }
        await closeCalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForFolderDeletionAsync(Path.GetDirectoryName(path)!);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task Failed_task_bridge_keeps_temp_files_until_terminal_status_even_after_the_limit()
    {
        string? folder = null;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closeCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new COMException("Failed to set up the task bridge");
        var scan = WinRtFeederScanner.RunScanOperationAsync<string>(directory =>
        {
            folder = directory;
            return Task.FromResult<(Func<Task<string>>, Func<bool>, Action, Action)>((() => throw failure,
                () => !stopped.Task.IsCompleted, cancelCalled.SetResult, closeCalled.SetResult));
        }, (_, _, _) => Assert.Fail("Files must not be read"), CancellationToken.None, TimeSpan.Zero);
        try
        {
            Assert.Same(failure, await Assert.ThrowsAsync<COMException>(() => scan.WaitAsync(TimeSpan.FromSeconds(5))));
            await cancelCalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(closeCalled.Task.IsCompleted);
            Assert.True(Directory.Exists(folder));
        }
        finally { stopped.SetResult(); }
        await closeCalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForFolderDeletionAsync(folder!);
    }

    private static async Task WaitForFolderDeletionAsync(string directory)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Directory.Exists(directory)) await Task.Delay(10, deadline.Token);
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

    [Fact]
    public async Task Already_terminal_job_is_closed_without_cancelling_or_replacing_its_failure()
    {
        var closed = false;
        var cancelled = false;
        var failure = new IOException("Original failure");
        await WinRtFeederScanner.RunScanOperationAsync<string>(_ =>
            Task.FromResult<(Func<Task<string>>, Func<bool>, Action, Action)>((() => Task.FromException<string>(failure),
                () => throw new InvalidOperationException(), () => cancelled = true,
                () => { closed = true; throw new InvalidOperationException("Close failed"); })),
            (_, _, error) => Assert.Same(failure, error), CancellationToken.None);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Blocked_feeder_preflight_allows_timeout_or_cancellation_before_com_returns(bool cancel)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var device = new InventoryEntry("wia-scanner", "pnp-scanner", feeder: true)
        {
            BeforeConnect = () =>
            {
                entered.SetResult();
                try { release.Wait(TimeSpan.FromSeconds(10)); }
                finally { leaving.SetResult(); }
            }
        };
        device.Driver.Properties = new(new WiaErrorMappingTests.TestProperty(3087, 0));
        var calls = 0;
        var scanner = new WiaScannerService(() => new Inventory(device), (pnpId, _, _, _) =>
        {
            Assert.Equal(device.PnpId, pnpId);
            calls++;
            return Task.FromResult(true);
        }, feederStatusWaitLimit: cancel ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(100));

        var scan = scanner.ScanAsync(new("wia-scanner", "Scanner"), new(Source: ScanSource.Feeder),
            new ScanSessionTests.Sink<ScannedPage>(_ => Assert.Fail("No page expected")), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (cancel)
            {
                cancellation.Cancel();
                var error = await Assert.ThrowsAsync<ScannerException>(() => scan.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(ScannerErrorKind.Cancelled, error.Kind);
                Assert.Equal(0, calls);
            }
            else
            {
                await scan.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(1, calls);
            }
            Assert.False(leaving.Task.IsCompleted);
        }
        finally { release.Set(); }
        await leaving.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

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

    [Fact]
    public void Cancel_message_says_pages_were_kept_only_when_there_are_pages()
    {
        var none = ErrorCatalog.ForScanner(ScannerErrorKind.Cancelled, hasPages: false);
        Assert.Equal("Scanning cancelled.", none.Message);
        Assert.Equal("Press Scan to try again.", none.NextStep);
        Assert.Equal("YRK-SCN-006", none.Code);
        Assert.NotEqual(none.Message, Loc.InThai(none.Message));
        Assert.NotEqual(none.NextStep, Loc.InThai(none.NextStep));
        Assert.Equal("Scanning cancelled. Scanned pages have been kept.",
            ErrorCatalog.ForScanner(ScannerErrorKind.Cancelled, hasPages: true).Message);
    }

    [Fact]
    public async Task WinRT_unavailable_uses_original_WIA_feeder_and_adds_a_notice()
    {
        var device = new InventoryEntry("wia-epson", "pnp-epson", feeder: true);
        var scanner = new WiaScannerService(() => new Inventory(device), (pnp, _, _, _) =>
        {
            Assert.Equal(device.PnpId, pnp);
            return Task.FromResult(false);
        });
        var pages = new List<ScannedPage>();
        await scanner.ScanAsync(new("wia-epson", "Epson"), new(Source: ScanSource.Feeder),
            new ScanSessionTests.Sink<ScannedPage>(pages.Add));
        Assert.Contains(WinRtFeederScanner.FallbackNotice, Assert.Single(pages).Notices!);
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
        if (hasNotice)
            Assert.Equal(Loc.F("Paper source adjusted from {0} to {1}.", Loc.T("Duplex"), Loc.T("Feeder")), Assert.Single(notices));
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
        var operation = WinRtFeederScanner.RunScanOperationAsync<string>(directory =>
        {
            folder = directory;
            Assert.Equal(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "YRK PDF", "scan")),
                Path.GetDirectoryName(directory));
            Assert.True(Guid.TryParseExact(Path.GetFileName(directory), "N", out _));
            File.WriteAllBytes(Path.Combine(directory, "Image (1).bmp"), [1, 2, 3]);
            return Task.FromResult<(Func<Task<string>>, Func<bool>, Action, Action)>((() => Task.FromResult("Done"),
                () => false, () => { }, () => { }));
        }, (_, _, _) =>
        {
            if (outcome == "failure") throw new IOException("Simulated driver failure");
            if (outcome == "cancel") throw new OperationCanceledException();
        }, CancellationToken.None);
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
        public Action? BeforeConnect { get; init; }
        public WiaErrorMappingTests.TestDevice Driver { get; } = new(feeder, 1);
        public WiaErrorMappingTests.AutomationItems<WiaErrorMappingTests.TestProperty> Properties { get; }
            = new(new WiaErrorMappingTests.TestProperty(7, "A name that does not match WinRT"), new(16, pnpId));
        public WiaErrorMappingTests.TestDevice Connect()
        {
            Connections++;
            BeforeConnect?.Invoke();
            return Driver;
        }
    }
}
