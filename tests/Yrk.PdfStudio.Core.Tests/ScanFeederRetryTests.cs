using System.Reflection;
using System.Runtime.InteropServices;
using Yrk.PdfStudio.App.Scanning;
using Yrk.PdfStudio.Core.Pdf.Scan;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ScanFeederRetryTests
{
    [Theory]
    [InlineData(ScanSource.Feeder, 0x80210006u)]
    [InlineData(ScanSource.Feeder, 0x80210007u)]
    [InlineData(ScanSource.Duplex, 0x80210006u)]
    [InlineData(ScanSource.Duplex, 0x80210007u)]
    public void Two_transient_failures_then_success_return_the_page(ScanSource source, uint code)
    {
        var calls = 0;
        var waits = new List<int>();
        var page = new object();
        var result = WiaScannerService.TransferWithRetry(source, true, () =>
        {
            if (++calls <= 2) throw new TargetInvocationException(new COMException("Busy", unchecked((int)code)));
            return page;
        }, (milliseconds, _) => waits.Add(milliseconds));
        Assert.Same(page, result);
        Assert.Equal(3, calls);
        Assert.Equal(new[] { 300, 600 }, waits);
    }

    [Theory]
    [InlineData(0x80210006u)]
    [InlineData(0x80210007u)]
    public void Exhausting_fifteen_seconds_rethrows_the_last_original_error(uint code)
    {
        var waits = new List<int>();
        Exception? last = null;
        var calls = 0;
        var error = Assert.Throws<TargetInvocationException>(() => WiaScannerService.TransferWithRetry<int>(ScanSource.Feeder, true, () =>
        {
            calls++;
            last = new TargetInvocationException(new COMException("Still busy", unchecked((int)code)));
            throw last;
        }, (milliseconds, _) => waits.Add(milliseconds)));
        Assert.Same(last, error);
        Assert.Equal(unchecked((int)code), WiaScannerService.Unwrap(error).HResult);
        Assert.Equal(new[] { 300, 600, 1200, 2400, 4800, 5700 }, waits);
        Assert.Equal(15_000, waits.Sum());
        Assert.Equal(7, calls);
    }

    [Theory]
    [InlineData(ScanSource.Flatbed, false, 0x80210006u)]
    [InlineData(ScanSource.Flatbed, true, 0x80210006u)]
    [InlineData(ScanSource.Flatbed, true, 0x80210007u)]
    [InlineData(ScanSource.Feeder, false, 0x80210006u)]
    [InlineData(ScanSource.Feeder, false, 0x80210007u)]
    [InlineData(ScanSource.Duplex, false, 0x80210006u)]
    [InlineData(ScanSource.Duplex, false, 0x80210007u)]
    [InlineData(ScanSource.Feeder, true, 0x80210003u)]
    [InlineData(ScanSource.Feeder, true, 0x80210002u)]
    [InlineData(ScanSource.Feeder, true, 0x80210001u)]
    [InlineData(ScanSource.Feeder, true, 0x8021000Du)]
    [InlineData(ScanSource.Feeder, true, 0x80210013u)]
    public void First_page_flatbed_and_other_errors_are_not_retried(ScanSource source, bool hasPages, uint code)
    {
        var original = new COMException("Original error", unchecked((int)code));
        var calls = 0;
        var error = Assert.Throws<COMException>(() => WiaScannerService.TransferWithRetry<int>(source, hasPages, () =>
        {
            calls++;
            throw original;
        }, (_, _) => Assert.Fail("Must not wait")));
        Assert.Same(original, error);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Cancellation_during_wait_stops_before_another_transfer()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var error = Assert.Throws<OperationCanceledException>(() => WiaScannerService.TransferWithRetry<int>(ScanSource.Feeder, true, () =>
        {
            calls++;
            throw new COMException("Busy", unchecked((int)0x80210006));
        }, (milliseconds, token) =>
        {
            Assert.Equal(300, milliseconds);
            Assert.Equal(cancellation.Token, token);
            cancellation.Cancel();
        }, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(ScanSource.Feeder, 0x80210006u)]
    [InlineData(ScanSource.Duplex, 0x80210007u)]
    public async Task Scan_reports_all_pages_once_after_transient_errors_between_pages(ScanSource source, uint code)
    {
        var driver = new WiaErrorMappingTests.TestDevice(feeder: true, availablePages: 4, duplex: source == ScanSource.Duplex,
            pages: new WiaErrorMappingTests.TestProperty(3096, 0)); // Supports all pages, including both duplex sides.
        var failures = 0;
        driver.Acquisition.OnTransfer = () =>
        {
            if (driver.Acquisition.Transfers == 1 && failures++ < 2)
                throw new COMException("Busy", unchecked((int)code));
        };
        var scanner = new WiaScannerService(() => new WiaErrorMappingTests.TestManager(driver));
        var pages = new List<ScannedPage>();
        await scanner.ScanAsync(new("test-device", "Test"), new(Source: source), new ScanSessionTests.Sink<ScannedPage>(pages.Add));
        Assert.Equal(4, pages.Count);
        Assert.Equal(new byte[] { 0, 1, 2, 3 }, pages.Select(p => p.Bitmap.Pixels[0]).ToArray());
        Assert.Equal(5, driver.Acquisition.Transfers);
        Assert.Equal(3, failures);
    }

    [Fact]
    public async Task Default_wait_is_interrupted_by_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scan = Task.Run(() => WiaScannerService.TransferWithRetry<int>(ScanSource.Feeder, true, () =>
        {
            waiting.TrySetResult();
            throw new COMException("Busy", unchecked((int)0x80210006));
        }, cancellationToken: cancellation.Token));
        try
        {
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => scan.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            cancellation.Cancel();
            try { await scan; }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Exhausted_retry_keeps_existing_scanner_error_mapping()
    {
        var original = new COMException("Busy", unchecked((int)0x80210006));
        var expected = WiaScannerService.MapError(original.HResult, original);
        var error = await Assert.ThrowsAsync<ScannerException>(() => ScannerSta.RunAsync(() =>
            WiaScannerService.TransferWithRetry<int>(ScanSource.Feeder, true, () => throw original, (_, _) => { }), CancellationToken.None));
        Assert.Equal(expected.Kind, error.Kind);
        Assert.Equal(expected.HResult, error.HResult);
        Assert.Equal(expected.Message, error.Message);
        Assert.Same(original, error.InnerException);
    }
}
