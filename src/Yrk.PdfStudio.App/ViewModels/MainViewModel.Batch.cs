using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Archive;
using Yrk.PdfStudio.Core.Pdf.Compression;
using Yrk.PdfStudio.Core.Pdf.Security;
using Yrk.PdfStudio.Core.Pdf.Text;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>
/// Tools ▸ Process many files: one job (PDF/A, compress, marks, password, export) for a list of files or a
/// folder. Each result is a new file in the chosen folder; the originals are never changed. A file that
/// fails is skipped with its reason, and the rest carry on.
/// </summary>
public sealed partial class MainViewModel
{
    private IAsyncRelayCommand? _batchCommand;

    public IAsyncRelayCommand BatchCommand => _batchCommand ??= new AsyncRelayCommand(() => BatchAsync());

    /// <param name="action">The job to start with selected (stamping many files from the stamp dialog).</param>
    private async Task BatchAsync(BatchAction? action = null)
    {
        if (IsBusy)
        {
            return;
        }

        var initial = _document is { } open ? [_convertedFrom is null ? open.FilePath : string.Empty] : Array.Empty<string>();
        if (_dialogs.AskBatch(initial.Where(p => p.Length > 0), action) is not { } request)
        {
            return;
        }

        // The job's own settings, asked once with the usual dialogs.
        PdfCompressionOptions? compression = null;
        var signedFiles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Imaging.PageMarkSettings? marks = null;
        PdfProtection? protection = null;
        ExportSettings? export = null;
        StampRequest? stamp = null;
        switch (request.Action)
        {
            case BatchAction.Compress:
                compression = _dialogs.AskCompression();
                if (compression is null)
                {
                    return;
                }

                if (!await RunBusyAsync("Checking signatures…", async () =>
                {
                    foreach (var file in request.Files)
                    {
                        try
                        {
                            var count = await PdfCompressor.CountSignatureValuesAsync(file, null);
                            if (count > 0) signedFiles[file] = count;
                        }
                        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException
                            or InvalidOperationException or NotSupportedException)
                        {
                            // Let the per-file batch handling report unreadable or protected files.
                        }
                    }
                }))
                {
                    return;
                }

                if (signedFiles.Count > 0 && !_dialogs.ConfirmCompressionWithSignatures(Loc.F("{0} of the selected files have digital signatures. Copies that get smaller lose their digital signatures. If a file does not get smaller, it is copied unchanged and keeps its digital signatures. The original files are not changed. If you need to send a signed document, send the original.", signedFiles.Count)))
                {
                    return;
                }

                break;
            case BatchAction.PageMarks:
                marks = await AskBatchMarksAsync(request.Files);
                if (marks is null)
                {
                    return;
                }

                break;
            case BatchAction.Protect:
                protection = _dialogs.AskProtection();
                if (protection is null)
                {
                    return;
                }

                break;
            case BatchAction.Stamp:
                stamp = _dialogs.AskStamp(StampSettings.Load(), manyFiles: true);
                if (stamp is null)
                {
                    return;
                }

                break;
            case BatchAction.Export:
                export = _dialogs.AskExport(pageCount: 1, currentPage: 0, batch: true);
                if (export is null)
                {
                    return;
                }

                break;
        }

        try
        {
            Directory.CreateDirectory(request.OutputFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            _dialogs.ShowError(ErrorCatalog.BatchFolder, ex);
            return;
        }

        IsBusy = true;
        _operation = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsOperationRunning));
        var done = new List<string>();
        var sizes = new List<(long? Before, long? After)>();
        var failed = new List<(string File, string Reason)>();
        var removedSignatures = false;
        var keptOriginals = 0;
        var cancelled = false;
        Exception? lastFailure = null;
        var succeeded = 0;
        try
        {
            for (var i = 0; i < request.Files.Count; i++)
            {
                if (_operation.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                var file = request.Files[i];
                ReportOperation(Loc.F("File {0} of {1}: {2}", i + 1, request.Files.Count, Path.GetFileName(file)));
                try
                {
                    var before = ReadBatchFileSize(file);
                    IReadOnlyList<string> outputs;
                    if (compression is not null)
                    {
                        var (path, removed, keptOriginal) = await CompressBatchFileAsync(file, request.OutputFolder, compression,
                            signedFiles.GetValueOrDefault(file), _operation.Token);
                        outputs = [path];
                        removedSignatures |= removed;
                        if (keptOriginal) keptOriginals++;
                    }
                    else
                    {
                        outputs = await ProcessOneAsync(file, request, marks, protection, export, stamp, _operation.Token);
                    }
                    done.AddRange(outputs);
                    sizes.Add((before, TotalBatchFileSize(outputs.Select(ReadBatchFileSize))));
                    succeeded++;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    break;
                }
                catch (PdfAException ex)
                {
                    App.LogError(ErrorCatalog.ExportPdfAUnsupported, ex);
                    lastFailure = ex;
                    failed.Add((file, Loc.T(ErrorCatalog.ExportPdfAUnsupported.Message) + " " + Loc.T(ErrorCatalog.ExportPdfAUnsupported.NextStep) + " (" + ErrorCatalog.ExportPdfAUnsupported.Code + ")"));
                }
                catch (PdfPasswordRequiredException ex)
                {
                    App.LogError(ErrorCatalog.BatchPassword, ex);
                    lastFailure = ex;
                    failed.Add((file, Loc.T(ErrorCatalog.BatchPassword.Message) + " " + Loc.T(ErrorCatalog.BatchPassword.NextStep) + " (" + ErrorCatalog.BatchPassword.Code + ")"));
                }
                catch (BatchSkipException ex)
                {
                    App.LogError(ErrorCatalog.BatchProtected, ex);
                    lastFailure = ex;
                    failed.Add((file, Loc.T(ErrorCatalog.BatchProtected.Message) + " " + Loc.T(ErrorCatalog.BatchProtected.NextStep) + " (" + ErrorCatalog.BatchProtected.Code + ")"));
                }
                catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
                {
                    App.LogError(ErrorCatalog.BatchFailed, ex);
                    lastFailure = ex;
                    failed.Add((file, Loc.T(ErrorCatalog.BatchFailed.Message) + " " + Loc.T(ErrorCatalog.BatchFailed.NextStep) + " (" + ErrorCatalog.BatchFailed.Code + ")"));
                }
            }
        }
        finally
        {
            _operation.Dispose();
            _operation = null;
            OnPropertyChanged(nameof(IsOperationRunning));
            OperationText = string.Empty;
            IsBusy = false;
        }

        StatusMessage = Loc.F("Processed {0} of {1} files", succeeded, request.Files.Count);
        var summary = Loc.F("Done: {0} of {1} file(s). The results are in \"{2}\".", succeeded, request.Files.Count, request.OutputFolder);
        if (BatchSizeSummary(sizes) is { } sizeSummary)
        {
            summary += "\n" + sizeSummary;
        }
        if (keptOriginals > 0)
        {
            summary += "\n" + Loc.F("{0} file(s) did not get smaller, so the copy is the original file unchanged.", keptOriginals);
        }
        if (removedSignatures)
        {
            summary += "\n" + Loc.T("Removed the digital signatures from the copy");
        }
        if (cancelled)
        {
            summary += "\n" + Loc.T("Stopped before the end, as you asked.");
        }

        if (failed.Count > 0)
        {
            summary += "\n\n" + Loc.F("Not done ({0}):", failed.Count) + "\n" + string.Join("\n", failed.Take(15).Select(f => $"• {Path.GetFileName(f.File)}: {f.Reason}"));
            if (failed.Count > 15)
            {
                summary += "\n" + Loc.F("…and {0} more", failed.Count - 15);
            }
        }

        if (done.Count > 0 && _dialogs.AskYesNo(summary + "\n\n" + Loc.T("Open the folder with the results?")))
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{request.OutputFolder}\"") { UseShellExecute = false });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                _dialogs.ShowError(ErrorCatalog.FileOpenExternal, ex);
            }
        }
        else if (done.Count == 0)
        {
            if (failed.Count > 0) _dialogs.ShowError(ErrorCatalog.BatchFailed, lastFailure);
            else _dialogs.ShowInfo(summary);
        }
    }

    private static long? ReadBatchFileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException) { return null; }
    }

    private static long? TotalBatchFileSize(IEnumerable<long?> sizes)
    {
        long total = 0;
        foreach (var size in sizes)
        {
            if (size is not { } bytes || bytes > long.MaxValue - total) return null;
            total += bytes;
        }
        return total;
    }

    internal static string? BatchSizeSummary(IReadOnlyList<(long? Before, long? After)> sizes)
    {
        if (sizes.Count == 0 || TotalBatchFileSize(sizes.Select(s => s.Before)) is not { } before
            || TotalBatchFileSize(sizes.Select(s => s.After)) is not { } after) return null;

        var from = FormatSize(before);
        var to = FormatSize(after);
        if (before == 0) return Loc.F("Total size {0} → {1}", from, to);

        var change = Math.Abs((double)(after - before) / before);
        return after < before ? Loc.F("Total size {0} → {1} ({2:P0} smaller)", from, to, change)
            : after > before ? Loc.F("Total size {0} → {1} ({2:P0} larger)", from, to, change)
            : Loc.F("Total size {0} → {1} ({2:P0} change)", from, to, change);
    }

    /// <summary>The marks dialog needs a document for its preview: the first file that opens.</summary>
    private async Task<Imaging.PageMarkSettings?> AskBatchMarksAsync(IReadOnlyList<string> files)
    {
        foreach (var file in files.Take(10))
        {
            try
            {
                await using var preview = await _engine.OpenAsync(file);
                return _dialogs.AskPageMarks(new PageMarksViewModel(preview, Path.GetFileName(file), 0));
            }
            catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException)
            {
                // Try the next file for the preview.
            }
        }

        _dialogs.ShowError(ErrorCatalog.BatchPreview);
        return null;
    }

    /// <summary>
    /// Compresses one batch file. When the result is not smaller, the copy becomes the original bytes (N-006),
    /// which also keeps any digital signatures intact.
    /// </summary>
    internal static async Task<(string Path, bool RemovedSignatures, bool KeptOriginal)> CompressBatchFileAsync(
        string file, string outputFolder, PdfCompressionOptions options, int approvedSignatureCount, CancellationToken cancellationToken)
    {
        var snapshot = await File.ReadAllBytesAsync(file, cancellationToken);
        var target = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(file) + " (compressed).pdf");
        var tempName = Path.Combine(outputFolder, $"~{Guid.NewGuid():N}");
        var temp = tempName + ".yrk-batch";
        var snapshotPath = tempName + ".source.yrk-batch";
        var ownsTemp = false;
        try
        {
            using (File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
            }

            PdfCompressionResult result;
            var ownsSnapshot = false;
            try
            {
                // The compressor accepts a path, so give it a private copy of the same bytes used for fallback.
                await using (var input = new FileStream(snapshotPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    ownsSnapshot = true;
                    await input.WriteAsync(snapshot, cancellationToken);
                }

                result = await PdfCompressor.CompressAsync(snapshotPath, null, temp, options, new WpfImageCodec(),
                    approvedSignatureCount, cancellationToken);
            }
            finally
            {
                if (ownsSnapshot) File.Delete(snapshotPath);
            }

            var keptOriginal = result.CompressedSize >= snapshot.LongLength;
            if (keptOriginal)
            {
                await File.WriteAllBytesAsync(temp, snapshot, cancellationToken);
            }

            const int maxPublishAttempts = 20;
            for (var attempt = 1; ; attempt++)
            {
                var output = UniquePath(target, file);
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    File.Move(temp, output, overwrite: false);
                    ownsTemp = false;
                    return (output, !keptOriginal && result.SignatureValuesRemoved > 0, keptOriginal);
                }
                catch (IOException ex) when (attempt < maxPublishAttempts
                    && (ex.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7))) // File already exists.
                {
                    // Another writer claimed this name after UniquePath checked it.
                }
            }
        }
        catch (PdfRestrictedException ex)
        {
            throw new BatchSkipException(ex);
        }
        finally
        {
            if (ownsTemp) File.Delete(temp);
        }
    }

    private async Task<IReadOnlyList<string>> ProcessOneAsync(
        string file,
        BatchRequest request,
        Imaging.PageMarkSettings? marks,
        PdfProtection? protection,
        ExportSettings? export,
        StampRequest? stamp,
        CancellationToken cancellationToken)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        string Target(string suffix, string extension) => UniquePath(Path.Combine(request.OutputFolder, name + suffix + extension), file);

        await using var document = await _engine.OpenAsync(file, cancellationToken: cancellationToken);
        var needed = request.Action == BatchAction.Export
            ? export!.IsPicture ? PdfPermissions.Print : PdfPermissions.Copy
            : PdfPermissions.All;
        if ((document.Permissions & needed) != needed)
        {
            throw new BatchSkipException();
        }

        switch (request.Action)
        {
            case BatchAction.PdfA:
            {
                var bytes = await document.SaveDecryptedAsync(cancellationToken);
                var result = await Task.Run(() => PdfA.Convert(bytes, new WpfPdfAFontSource(), name), cancellationToken);
                var output = Target(" (PDF-A)", ".pdf");
                await File.WriteAllBytesAsync(output, result.Pdf, cancellationToken);
                return [output];
            }

            case BatchAction.PageMarks:
            {
                var bytes = await document.SaveDecryptedAsync(cancellationToken);
                var pages = Enumerable.Range(0, document.PageCount).ToList();
                var blocks = Imaging.PageMarks.ToBlocks(marks!, document.PageSizes, pages, Path.GetFileName(file), DateTime.Today); // WPF shaping: this thread.
                var marked = await Task.Run(() => PdfFiles.Compact(PdfTextWriter.AddText(bytes, blocks)), cancellationToken);
                var output = Target(" (marked)", ".pdf");
                await File.WriteAllBytesAsync(output, marked, cancellationToken);
                return [output];
            }

            case BatchAction.Stamp:
            {
                // The frame goes into each page as a picture; the words over it as real text, as when placed by hand.
                var rendered = RubberStamp.Render(stamp!.Design, stamp.Date);
                var frame = ImageConversion.ToPdfImage(rendered.Frame!);
                var lines = new List<(int PageIndex, NormalizedPoint TopLeft, PdfColor Color, TextShaper.ShapedLine Line)>();
                foreach (var page in stamp.FirstPageOnly ? [0] : Enumerable.Range(0, document.PageCount))
                {
                    var size = document.PageSizes[page];
                    var bounds = RubberStamp.PlaceOnPage(rendered.Size, size.Width, size.Height, stamp.Position);
                    await document.AddImageAsync(page, frame, bounds, cancellationToken);
                    AddStampWords(lines, rendered, page, bounds, size.Width, size.Height); // WPF shaping: this thread.
                }

                var bytes = await document.SaveDecryptedAsync(cancellationToken);
                var blocks = TextShaper.ToBlocks(lines);
                var stamped = await Task.Run(() => PdfFiles.Compact(PdfTextWriter.AddText(bytes, blocks)), cancellationToken);
                var output = Target(" (stamped)", ".pdf");
                await File.WriteAllBytesAsync(output, stamped, cancellationToken);
                return [output];
            }

            case BatchAction.Protect:
            {
                var bytes = await document.SaveDecryptedAsync(cancellationToken);
                var locked = await Task.Run(() => PdfSecurity.Protect(bytes, protection!), cancellationToken);
                var output = Target(" (protected)", ".pdf");
                await File.WriteAllBytesAsync(output, locked, cancellationToken);
                return [output];
            }

            default:
            {
                var settings = export! with { Pages = Enumerable.Range(0, document.PageCount).ToList() };
                var output = Target(string.Empty, settings.Extension);
                var result = await PdfExporter.ExportAsync(document, settings, output, new Progress<int>(), cancellationToken);
                return result.Files;
            }
        }
    }

    /// <summary>A new file name in the output folder: never the source, never an existing file.</summary>
    internal static string UniquePath(string path, string source)
    {
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        var candidate = path;
        for (var n = 2; File.Exists(candidate) || string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase); n++)
        {
            candidate = Path.Combine(folder, $"{name} ({n}){extension}");
        }

        return candidate;
    }

    /// <summary>A file the job cannot do; the message is shown in the summary.</summary>
    private sealed class BatchSkipException(Exception? innerException = null)
        : Exception("Protected against this change (needs the owner password)", innerException);
}
