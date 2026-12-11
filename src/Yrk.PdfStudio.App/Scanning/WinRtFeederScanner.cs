using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Media.Imaging;
using Windows.Devices.Scanners;
using Windows.Foundation;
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

    private static readonly HashSet<string> ImageExtensions = new([".bmp", ".dib", ".png", ".jpg", ".jpeg"],
        StringComparer.OrdinalIgnoreCase);

    internal static bool SelectDuplex(ScanSource source, bool canScanDuplex, List<string> notices)
    {
        if (source != ScanSource.Duplex) return false;
        if (canScanDuplex) return true;
        notices.Add(Loc.F("Paper source adjusted from {0} to {1}.", Loc.T("Duplex"), Loc.T("Feeder")));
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

    private static void RequestCancellation(Action cancel)
    {
        try { cancel(); }
        catch (Exception) { /* A driver's Cancel failure must not escape on the UI's cancelling thread. */ }
    }

    /// <summary>
    /// How long a cancelled job may take to stop. A driver that never reports back (seen with a paper jam on a Wi-Fi Epson)
    /// must not freeze the dialog; after this the temp folder stays locked until the driver stops.
    /// </summary>
    internal static readonly TimeSpan CancelWaitLimit = TimeSpan.FromSeconds(30);

    internal static async Task RunScanOperationAsync<T>(
        Func<string, Task<(Func<Task<T>> GetCompletion, Func<bool> Running, Action Cancel, Action Close)>> start,
        Action<string, T?, Exception?> reportFiles, CancellationToken ct, TimeSpan? limit = null) where T : class
    {
        var wait = limit ?? CancelWaitLimit;
        var session = new ScanSession();
        (Func<Task<T>> GetCompletion, Func<bool> Running, Action Cancel, Action Close) operation;
        try { operation = await start(session.DirectoryPath).ConfigureAwait(false); }
        catch
        {
            session.Dispose();
            throw;
        }

        Task<T>? completion = null;
        var cancelWaitExpired = false;
        try
        {
            // Keep Cancel off the cancelling UI thread. The completion task has no cancellation token
            // so it still tells us when the driver has finished writing.
            using var registration = ct.Register(() => _ = Task.Run(() => RequestCancellation(operation.Cancel)));
            completion = operation.GetCompletion();
            T? result = null;
            Exception? scanError = null;
            try
            {
                try { result = await completion.WaitAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    try { await WaitForCancelledOperationAsync(completion, wait).ConfigureAwait(false); }
                    catch (ScannerException)
                    {
                        cancelWaitExpired = true;
                        throw;
                    }
                    try { result = await completion.ConfigureAwait(false); }
                    catch (TimeoutException ex) { throw WiaScannerService.MapError(ErrorCatalog.ScannerTimeoutHResult, ex); }
                }
            }
            catch (Exception ex) when (!cancelWaitExpired) { scanError = ex; }
            reportFiles(session.DirectoryPath, result, scanError);
        }
        finally
        {
            if (cancelWaitExpired)
                _ = Task.Run(() => FinishOperationAsync(completion, operation.Running, operation.Close, session), CancellationToken.None);
            else if (completion is null)
            {
                // If the task bridge failed, wait for terminal WinRT status before releasing the folder.
                if (!ct.IsCancellationRequested) _ = Task.Run(() => RequestCancellation(operation.Cancel), CancellationToken.None);
                var finish = Task.Run(() => FinishOperationAsync(null, operation.Running, operation.Close, session), CancellationToken.None);
                try { await finish.WaitAsync(wait, CancellationToken.None).ConfigureAwait(false); }
                catch (TimeoutException) { /* The background cleanup still owns the folder. */ }
            }
            else await FinishOperationAsync(completion, operation.Running, operation.Close, session).ConfigureAwait(false);
        }
    }

    private static async Task FinishOperationAsync(Task? completion, Func<bool> running, Action close, ScanSession session)
    {
        if (completion is not null) await ObserveCompletionAsync(completion).ConfigureAwait(false);
        else
        {
            while (true)
            {
                try { if (!running()) break; }
                catch (Exception) { /* A failed status read does not establish that the writer has stopped. */ }
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
        try { close(); }
        catch (Exception) { /* The job is terminal; a Close failure must not hide its original HRESULT. */ }
        try { session.Dispose(); }
        catch (Exception) { /* Leave leftovers for the stale-folder sweep. */ }
    }

    private static async Task ObserveCompletionAsync(Task completion) =>
        await completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    internal static async Task WaitForCancelledOperationAsync(Task completion, TimeSpan limit)
    {
        try { await ObserveCompletionAsync(completion).WaitAsync(limit).ConfigureAwait(false); }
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
            if (settings.Region is not null) notices.Add(ScanRegion.FallbackNotice);
            var actual = default(ImageScannerResolution);
            await RunScanOperationAsync<ImageScannerScanResult>(async directory =>
            {
                var folder = await StorageFolder.GetFolderFromPathAsync(directory).AsTask(ct).ConfigureAwait(false);
                actual = config.ActualResolution;
                AddDpiNotices(settings.Dpi, actual, notices);
                ct.ThrowIfCancellationRequested();
                transferStarted = true;
                // The Toshiba e-STUDIO (WSD) sometimes failed with 0x80000019 (paper scanned, no files)
                // when the app listened to progress or opened pages mid-scan. Plain ScanFilesToFolderAsync
                // + AsTask passed 8 of 8 real scans, duplex included (2026-11-27).
                var operation = scanner.ScanFilesToFolderAsync(ImageScannerScanSource.Feeder, folder);
                return (() => operation.AsTask(), () => operation.Status == AsyncStatus.Started, operation.Cancel, operation.Close);
            }, (directory, result, scanError) =>
            {
                // The writer has stopped. Retain completed pages on jam or cancellation, too.
                var delivered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var paths = result is null
                    ? OrderFiles(Directory.EnumerateFiles(directory)
                        .Where(p => ImageExtensions.Contains(Path.GetExtension(p)))
                        .Select(p => (p, File.GetCreationTimeUtc(p))))
                    : result.ScannedFiles.Select(f => f.Path);
                foreach (var path in paths)
                {
                    if (delivered.Contains(path)) continue;
                    PdfBitmap bitmap;
                    try
                    {
                        using var input = File.OpenRead(path);
                        var frame = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                        var pixels = ImageConversion.ToPdfImage(frame);
                        bitmap = new PdfBitmap(pixels.Width, pixels.Height, pixels.Width * 4, pixels.Pixels);
                    }
                    catch (Exception ex) when (scanError is not null && ex is IOException or FileFormatException or NotSupportedException)
                    {
                        continue; // A failed job may leave an incomplete last file.
                    }
                    if (settings.Region is { } region) bitmap = ScanRegion.Crop(bitmap, region);
                    progress.Report(new(bitmap, actual.DpiX, actual.DpiY, notices.ToArray()));
                    delivered.Add(path);
                }
                // The Toshiba e-STUDIO (WSD) answers an empty tray after ~30 s with HTTP 503 (0x801901F7) instead of
                // "feeder empty"; with no page delivered, say what the user can fix (2026-12-11).
                if (delivered.Count == 0 && scanError is not null && unchecked((uint)scanError.HResult) == 0x801901F7)
                    throw WiaScannerService.MapError(unchecked((int)0x80210003));
                if (scanError is not null && !(delivered.Count > 0 && unchecked((uint)scanError.HResult) == 0x80210003))
                    ExceptionDispatchInfo.Capture(scanError).Throw();
                ct.ThrowIfCancellationRequested();
                // Some drivers finish "successfully" with no files when the tray is empty.
                if (delivered.Count == 0) throw WiaScannerService.MapError(unchecked((int)0x80210003));
            }, ct).ConfigureAwait(false);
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

