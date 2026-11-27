using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Media.Imaging;
using Windows.Devices.Scanners;
using Windows.Foundation;
using Windows.Graphics.Printing;
using Windows.Storage;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Scan;
using ErrorCatalog = Yrk.PdfStudio.App.Services.ErrorCatalog;

namespace Yrk.PdfStudio.App.Scanning;

/// <summary>Feeder-only WinRT acquisition. WIA still owns discovery, capabilities and glass scans.</summary>
internal static class WinRtFeederScanner
{
    internal const string FallbackNotice = "Windows feeder scanning is unavailable for this scanner; using WIA.";
    internal const string LongEdgeUnsupportedNotice = "This scanner cannot take this paper long edge first; insert it short edge first.";
    internal const string LargerPortraitNotice = "The scanner is using a larger portrait scan area to capture the paper long edge first.";
    private static readonly StringComparer PageNameComparer = StringComparer.Create(
        CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    internal static bool MatchesDevice(string? pnpId, string? winRtId) =>
        !string.IsNullOrWhiteSpace(pnpId) && !string.IsNullOrWhiteSpace(winRtId)
        && string.Equals(pnpId, winRtId, StringComparison.OrdinalIgnoreCase);

    internal static ImageScannerColorMode SelectColor(ScanColorMode requested,
        Func<ImageScannerColorMode, bool> supported, List<string> notices)
    {
        var selected = Enum.GetValues<ScanColorMode>().OrderBy(m => Math.Abs((int)m - (int)requested))
            .First(m => supported(ToWinRtColor(m)));
        if (selected != requested) notices.Add($"Color mode adjusted from {requested} to {selected}.");
        return ToWinRtColor(selected);
    }

    private static ImageScannerColorMode ToWinRtColor(ScanColorMode mode) => mode switch
    {
        ScanColorMode.Color => ImageScannerColorMode.Color,
        ScanColorMode.Grayscale => ImageScannerColorMode.Grayscale,
        _ => ImageScannerColorMode.Monochrome
    };

    /// <summary>
    /// Compressed first: an uncompressed 300-dpi colour page is about 25 MB, which a Wi-Fi (WSD/eSCL) scanner may not send
    /// before Windows times out (0x800705B4). Black-and-white stays lossless.
    /// </summary>
    internal static ImageScannerFormat? PickFormat(ImageScannerColorMode mode, Func<ImageScannerFormat, bool> supported)
    {
        ImageScannerFormat[] order = mode == ImageScannerColorMode.Monochrome
            ? [ImageScannerFormat.Png, ImageScannerFormat.DeviceIndependentBitmap]
            : [ImageScannerFormat.Jpeg, ImageScannerFormat.Png, ImageScannerFormat.DeviceIndependentBitmap];
        foreach (var format in order)
            if (supported(format)) return format;
        return null;
    }

    internal static PrintMediaSize? ToMediaSize(string paperSizeId) => paperSizeId switch
    {
        "A3" => PrintMediaSize.IsoA3,
        "A4" => PrintMediaSize.IsoA4,
        "A5" => PrintMediaSize.IsoA5,
        "JisB4" => PrintMediaSize.JisB4,
        "JisB5" => PrintMediaSize.JisB5,
        "Letter" => PrintMediaSize.NorthAmericaLetter,
        "Legal" => PrintMediaSize.NorthAmericaLegal,
        _ => null
    };

    internal static (PrintMediaSize Size, PrintOrientation Orientation)? PickPageSize(ScanSettings settings, bool metric,
        Func<PrintMediaSize, PrintOrientation, bool> supported, List<string> notices)
    {
        var id = settings.PaperSizeId == "Original" ? (metric ? "A4" : "Letter") : settings.PaperSizeId;
        if (ToMediaSize(id) is not { } size) return null;
        var longEdge = settings.PaperFeed == ScanPaperFeed.LongEdgeFirst;
        var orientation = longEdge ? PrintOrientation.Landscape : PrintOrientation.Portrait;
        if (supported(size, orientation)) return (size, orientation);
        if (!longEdge) return null;

        // For long-edge feed the paper's height is the width across the feeder.
        var requiredWidth = ScanPaperSizes.Standard.First(p => p.Id == id).HeightMm;
        foreach (var paper in ScanPaperSizes.Standard.Where(p => p.WidthMm >= requiredWidth).OrderBy(p => p.WidthMm))
        {
            if (ToMediaSize(paper.Id) is not { } larger || !supported(larger, PrintOrientation.Portrait)) continue;
            notices.Add(LargerPortraitNotice);
            return (larger, PrintOrientation.Portrait);
        }
        notices.Add(LongEdgeUnsupportedNotice);
        return null;
    }

    private static readonly HashSet<string> ImageExtensions = new([".bmp", ".dib", ".png", ".jpg", ".jpeg"],
        StringComparer.OrdinalIgnoreCase);

    internal static bool SelectDuplex(ScanSource source, bool canScanDuplex, List<string> notices)
    {
        if (source != ScanSource.Duplex) return false;
        if (canScanDuplex) return true;
        notices.Add("Paper source adjusted from Duplex to Feeder.");
        return false;
    }

    internal static ImageScannerResolution DesiredDpi(int requested, ImageScannerResolution minimum,
        ImageScannerResolution maximum) => new()
    {
        DpiX = Math.Clamp(requested, minimum.DpiX, maximum.DpiX),
        DpiY = Math.Clamp(requested, minimum.DpiY, maximum.DpiY)
    };

    internal static void AddDpiNotices(int requested, ImageScannerResolution actual, List<string> notices)
    {
        if (!float.IsFinite(actual.DpiX) || !float.IsFinite(actual.DpiY) || actual.DpiX <= 0 || actual.DpiY <= 0)
            throw new ScannerException(ScannerErrorKind.Other, "The scanner returned an invalid DPI.");
        if (actual.DpiX != requested) notices.Add(FormattableString.Invariant($"Actual horizontal DPI: {actual.DpiX} (requested {requested})."));
        if (actual.DpiY != requested) notices.Add(FormattableString.Invariant($"Actual vertical DPI: {actual.DpiY} (requested {requested})."));
    }

    // Completed files arrive chronologically. Numeric name order resolves equal timestamp precision,
    // e.g. Image (2) precedes Image (10). The result's ScannedFiles order is used when available.
    internal static string[] OrderFiles(IEnumerable<(string Path, DateTime CreatedUtc)> files) =>
        files.OrderBy(f => f.CreatedUtc).ThenBy(f => Path.GetFileName(f.Path), PageNameComparer)
            .Select(f => f.Path).ToArray();

    internal static async Task WithTemporaryFolderAsync(Func<string, Task> action)
    {
        // Reuse the existing random folder, lock and stale-scan sweep; never create another temp root.
        var session = new ScanSession();
        try { await action(session.DirectoryPath).ConfigureAwait(false); }
        finally { session.Dispose(); }
    }

    internal static void RequestCancellation(Action cancel)
    {
        try { cancel(); }
        catch (Exception) { /* A driver's Cancel failure must not escape on the UI's cancelling thread. */ }
    }

    /// <summary>
    /// How long a cancelled job may take to stop. A driver that never reports back (seen with a paper jam on a Wi-Fi Epson)
    /// must not freeze the dialog; after this the job is abandoned and its leftovers are swept at the next start.
    /// </summary>
    internal static readonly TimeSpan CancelWaitLimit = TimeSpan.FromSeconds(30);

    internal static async Task FinishOperationAsync(Task? completion, Func<bool> running, Action cancel, Action close,
        TimeSpan? limit = null, bool cancellationRequested = false)
    {
        var wait = limit ?? CancelWaitLimit;
        if (!cancellationRequested && (completion is null || !completion.IsCompleted)) RequestCancellation(cancel);
        if (completion is not null)
        {
            try { await completion.WaitAsync(wait).ConfigureAwait(false); }
            catch (Exception) { /* The acquisition path preserves the original scan/report error. */ }
        }
        else
        {
            // Even if creating the task bridge failed, do not delete a folder still being written (within the limit).
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            while (running() && System.Diagnostics.Stopwatch.GetElapsedTime(started) < wait)
                await Task.Delay(50).ConfigureAwait(false);
        }
        try { close(); }
        catch (Exception) { /* The job is terminal; a Close failure must not hide its original HRESULT. */ }
    }

    internal static async Task<T> WaitForCancelledOperationAsync<T>(Task<T> completion, TimeSpan? limit = null)
    {
        try { return await completion.WaitAsync(limit ?? CancelWaitLimit).ConfigureAwait(false); }
        catch (TimeoutException ex)
        {
            throw WiaScannerService.MapError(ErrorCatalog.ScannerTimeoutHResult, ex);
        }
    }

    internal static async Task<bool> TryScanAsync(string? pnpId, ScanSettings settings,
        IProgress<ScannedPage> progress, CancellationToken ct)
    {
        var transferStarted = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(pnpId)) return false;
            ImageScanner? scanner;
            try { scanner = await ImageScanner.FromIdAsync(pnpId).AsTask(ct).ConfigureAwait(false); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OperationCanceledException
                && ex.HResult != ErrorCatalog.ScannerTimeoutHResult)
            {
                // Activation failed before acquisition. Never retry a started job through WIA.
                return false;
            }
            if (scanner is null || !MatchesDevice(pnpId, scanner.DeviceId)
                || !scanner.IsScanSourceSupported(ImageScannerScanSource.Feeder)) return false;
            var config = scanner.FeederConfiguration;
            var notices = new List<string>();
            config.MaxNumberOfPages = 0;
            config.Duplex = SelectDuplex(settings.Source, config.CanScanDuplex, notices);
            config.ColorMode = SelectColor(settings.ColorMode, config.IsColorModeSupported, notices);
            config.DesiredResolution = DesiredDpi(settings.Dpi, config.MinResolution, config.MaxResolution);
            if (PickFormat(config.ColorMode, config.IsFormatSupported) is not { } format)
                return false; // Nothing scanned yet: WIA can still try.
            config.Format = format;
            if (PickPageSize(settings, RegionInfo.CurrentRegion.IsMetric, config.IsPageSizeSupported, notices) is { } page)
            {
                if (config.CanAutoDetectPageSize) config.AutoDetectPageSize = false;
                config.PageSize = page.Size;
                config.PageOrientation = page.Orientation;
            }
            if (settings.Region is not null) notices.Add(ScanRegion.FallbackNotice);
            await WithTemporaryFolderAsync(async directory =>
            {
                var folder = await StorageFolder.GetFolderFromPathAsync(directory).AsTask(ct).ConfigureAwait(false);
                var actual = config.ActualResolution;
                AddDpiNotices(settings.Dpi, actual, notices);
                var delivered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var gate = new object();
                Exception? reportError = null;
                var completedCount = 0;
                var reportingFinished = false;
                ct.ThrowIfCancellationRequested();
                transferStarted = true;
                var operation = scanner.ScanFilesToFolderAsync(ImageScannerScanSource.Feeder, folder);
                Task<ImageScannerScanResult>? completion = null;
                var cancelWaitExpired = false;
                try
                {
                    // Cancel requests cancellation but does not complete our await early: the driver must
                    // finish writing before finally disposes the temp folder.
                    // Cancel off the cancelling (UI) thread: a driver's Cancel may wait for a Progress
                    // callback that is itself waiting on the UI dispatcher.
                    using var registration = ct.Register(() => _ = Task.Run(() => RequestCancellation(operation.Cancel)));
                    void ReportFiles(IEnumerable<string> paths, int maximum, bool deferUnreadable = false, bool skipUnreadable = false)
                    {
                        foreach (var path in paths)
                        {
                            if (delivered.Count >= maximum) break;
                            if (delivered.Contains(path)) continue;
                            PdfBitmap bitmap;
                            try
                            {
                                using var input = File.OpenRead(path);
                                var frame = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                                var pixels = ImageConversion.ToPdfImage(frame);
                                bitmap = new PdfBitmap(pixels.Width, pixels.Height, pixels.Width * 4, pixels.Pixels);
                            }
                            catch (Exception ex) when ((deferUnreadable || skipUnreadable)
                                && ex is IOException or FileFormatException or NotSupportedException)
                            {
                                if (skipUnreadable) continue; // A failed job may leave an incomplete last file.
                                break; // Retry after the writer has closed the file.
                            }
                            if (settings.Region is { } region) bitmap = ScanRegion.Crop(bitmap, region);
                            progress.Report(new(bitmap, actual.DpiX, actual.DpiY, notices.ToArray()));
                            delivered.Add(path);
                        }
                    }
                    string[] CompletedFiles() => OrderFiles(Directory.EnumerateFiles(directory)
                        .Where(p => ImageExtensions.Contains(Path.GetExtension(p)))
                        .Select(p => (p, File.GetCreationTimeUtc(p))));
                    // The page count goes through AsTask's own progress hook. Setting operation.Progress after AsTask
                    // made the Toshiba e-STUDIO job fail with 0x80000019 although the paper was scanned.
                    completion = operation.AsTask(new InlineProgress(count =>
                    {
                        var cancelJob = false;
                        lock (gate)
                        {
                            if (reportError is not null || reportingFinished) return;
                            try
                            {
                                completedCount = Math.Max(completedCount, checked((int)count));
                                ReportFiles(CompletedFiles(), completedCount, deferUnreadable: true);
                            }
                            catch (Exception ex) { reportError = ex; cancelJob = true; }
                        }
                        if (cancelJob) RequestCancellation(operation.Cancel);
                    }));
                    Exception? scanError = null;
                    ImageScannerScanResult? result = null;
                    try { result = await completion.WaitAsync(ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        // Cancel was requested: give the driver a bounded time to stop and finish its last file.
                        try { result = await WaitForCancelledOperationAsync(completion).ConfigureAwait(false); }
                        catch (Exception ex)
                        {
                            scanError = ex;
                            cancelWaitExpired = ex.HResult == ErrorCatalog.ScannerTimeoutHResult;
                        }
                    }
                    catch (Exception ex) { scanError = ex; }
                    lock (gate)
                    {
                        reportingFinished = true;
                        if (reportError is not null) ExceptionDispatchInfo.Capture(reportError).Throw();
                        // Retain completed pages on jam/cancellation too, before propagating the error.
                        ReportFiles(result is null ? CompletedFiles() : result.ScannedFiles.Select(f => f.Path),
                            int.MaxValue, skipUnreadable: scanError is not null);
                    }
                    if (scanError is not null && !(delivered.Count > 0 && unchecked((uint)scanError.HResult) == 0x80210003))
                        ExceptionDispatchInfo.Capture(scanError).Throw();
                    ct.ThrowIfCancellationRequested();
                    // Some drivers finish "successfully" with no files when the tray is empty.
                    if (delivered.Count == 0) throw WiaScannerService.MapError(unchecked((int)0x80210003));
                }
                finally
                {
                    await FinishOperationAsync(completion, () => operation.Status == AsyncStatus.Started,
                        operation.Cancel, () =>
                        {
                            lock (gate) reportingFinished = true;
                            operation.Close();
                        }, limit: cancelWaitExpired ? TimeSpan.Zero : null,
                        cancellationRequested: cancelWaitExpired).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            throw MapFailure(ex, transferStarted, ct.IsCancellationRequested);
        }
    }

    internal static ScannerException MapFailure(Exception error, bool transferStarted, bool cancelled)
    {
        if (error.HResult != ErrorCatalog.ScannerTimeoutHResult && (cancelled || error is OperationCanceledException))
            return new ScannerException(ScannerErrorKind.Cancelled, "Scanning was cancelled.", error);
        if (error is ScannerException scannerError) return scannerError;
        var mapped = WiaScannerService.MapError(error.HResult, error);
        return new(mapped.Kind, mapped.Message, error, mapped.HResult) { TransferStarted = transferStarted };
    }
}


/// <summary>Runs the page-count callback on the thread that reports it (System.Progress would post it elsewhere, out of order).</summary>
internal sealed class InlineProgress(Action<uint> report) : IProgress<uint>
{
    public void Report(uint value) => report(value);
}
