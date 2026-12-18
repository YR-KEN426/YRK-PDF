using Yrk.PdfStudio.App.Scanning;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf.Scan;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class ScanCapabilityLoadingTests
{
    [Fact]
    public async Task Slow_device_is_cancelled_and_replacement_can_load_before_it_returns()
    {
        var scanner = new SlowScanner();
        using var cancel = new CancellationTokenSource();
        var old = ScanDialog.LoadCapabilitiesAsync(scanner, SlowScanner.Slow, TimeSpan.FromSeconds(5), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
        Assert.True(scanner.Token.IsCancellationRequested);
        var caps = await ScanDialog.LoadCapabilitiesAsync(scanner, FakeScannerService.Device, TimeSpan.FromSeconds(1), default);
        Assert.Contains(300, caps.Dpi);
        Assert.False(scanner.Pending.Task.IsCompleted);
        scanner.Pending.SetResult(caps);
    }

    [Fact]
    public async Task Unresponsive_device_times_out_even_when_it_ignores_cancellation()
    {
        var scanner = new SlowScanner();
        var error = await Assert.ThrowsAsync<ScannerException>(() =>
            ScanDialog.LoadCapabilitiesAsync(scanner, SlowScanner.Slow, TimeSpan.FromMilliseconds(25), default));
        Assert.Equal(unchecked((int)0x800705B4), error.HResult);
        Assert.True(scanner.Token.IsCancellationRequested);
        scanner.Pending.SetException(new InvalidOperationException("Late driver failure"));
    }

    private sealed class SlowScanner : IScannerService
    {
        internal static readonly ScanDevice Slow = new("slow", "Slow scanner");
        internal TaskCompletionSource<ScanCapabilities> Pending { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken Token { get; private set; }
        private readonly FakeScannerService _fake = new();

        public Task<IReadOnlyList<ScanDevice>> ListDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScanDevice>>([Slow, FakeScannerService.Device]);

        public Task<ScanCapabilities> GetCapabilitiesAsync(ScanDevice device, CancellationToken cancellationToken = default)
        {
            if (device != Slow) return _fake.GetCapabilitiesAsync(device, cancellationToken);
            Token = cancellationToken;
            return Pending.Task;
        }

        public Task ScanAsync(ScanDevice device, ScanSettings settings, IProgress<ScannedPage> progress, CancellationToken cancellationToken = default) =>
            _fake.ScanAsync(device, settings, progress, cancellationToken);
    }
}
