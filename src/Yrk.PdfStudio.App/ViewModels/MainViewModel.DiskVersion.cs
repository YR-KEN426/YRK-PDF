using System.IO;
using System.Windows;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.App.ViewModels;

public sealed partial class MainViewModel
{
    private const string DiskChangedWithEdits =
        "The file on disk has changed. You will be asked before saving over it.";

    internal bool HasDiskChangeWarning => StatusMessage == Loc.T(DiskChangedWithEdits);

    private readonly record struct DiskFingerprint(long Length, DateTime LastWriteTimeUtc)
    {
        public static DiskFingerprint? Read(string path)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                or NotSupportedException or System.Security.SecurityException)
            {
                return null;
            }
        }
    }

    private DiskFingerprint? _diskFingerprint;

    private bool IsDocumentPath(string path) => _convertedFrom is null
        && _document is { } document && RecentFiles.SameFile(document.FilePath, path);

    private DiskFingerprint? ChangedDiskFingerprint(string path) =>
        IsDocumentPath(path) && _diskFingerprint is { } opened
        && DiskFingerprint.Read(path) is { } current && current != opened
            ? current : null;

    private async Task<byte[]?> ReadOriginalDiskBytesAsync(string path, CancellationToken cancellationToken = default)
    {
        if (_diskFingerprint is not { } opened)
        {
            // No disk version was recorded when it was opened: read the file as it is, as before B-040.
            try
            {
                return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        if (DiskFingerprint.Read(path) != opened) return null;

        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return DiskFingerprint.Read(path) == opened ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool AnyOpenTabHasOlderVersion(string path, DiskFingerprint current)
    {
        bool HasOlderVersion(MainViewModel tab) =>
            tab.IsDocumentPath(path) && tab._diskFingerprint is { } opened && current != opened;

        return HasOlderVersion(this)
            || (Application.Current is { } app && app.Dispatcher.CheckAccess()
                && app.Windows.OfType<MainWindow>().Any(window => window.Tabs.Any(HasOlderVersion)));
    }

    internal async Task RefreshOpenFileAsync(string path, bool fromRecent, bool reportError)
    {
        if (IsBusy || ChangedDiskFingerprint(path) is null) return;
        CommitEditsRequested?.Invoke(this, EventArgs.Empty);
        if (IsDirty)
        {
            StatusMessage = DiskChangedWithEdits;
            return;
        }

        if (_dialogs.AskYesNo(Loc.F("\"{0}\" has changed outside YRK PDF since it was opened. Reload the latest version from disk?",
            Path.GetFileName(path))))
        {
            await OpenFileInCurrentTabAsync(path, fromRecent, reportError);
        }
    }

    private readonly record struct DocumentWriteTarget(string Path, DiskFingerprint? Version = null, bool IllustratorConfirmed = false);

    /// <summary>Checks a proposed overwrite and returns the selected destination, or null when cancelled.</summary>
    private DocumentWriteTarget? ConfirmDocumentWrite(DocumentWriteTarget target, bool recheck = false,
        string? releasedSourcePath = null)
    {
        while (true)
        {
            var path = target.Path;
            if (DiskFingerprint.Read(path) is not { } current) return new(path);
            var diskChanged = recheck ? current != target.Version : AnyOpenTabHasOlderVersion(path, current);
            var warnIllustrator = !target.IllustratorConfirmed && StripIllustrator
                && Path.GetExtension(path).Equals(".ai", StringComparison.OrdinalIgnoreCase);
            if (!diskChanged && !warnIllustrator) return target with { Version = current };

            var choice = diskChanged ? _dialogs.AskExternalFileSave(Path.GetFileName(path))
                : _dialogs.AskIllustratorOverwrite(Path.GetFileName(path));
            if (choice == ExternalFileSaveChoice.Overwrite)
            {
                target = new(path, current, !diskChanged);
                recheck = true;
                continue;
            }
            if (choice != ExternalFileSaveChoice.SaveAs) return null;

            string? copy;
            while ((copy = _dialogs.PickSavePdfFile(path)) is not null)
            {
                if (!RecentFiles.SameFile(path, copy) && !IsDocumentPath(copy)
                    && (releasedSourcePath is null || !RecentFiles.SameFile(releasedSourcePath, copy))
                    && !(File.Exists(copy) && (
                        (_document is { } document && FileIdentity.AreSameFile(document.FilePath, copy))
                        || (releasedSourcePath is not null && FileIdentity.AreSameFile(releasedSourcePath, copy)))))
                    break;

                _dialogs.ShowError(ErrorCatalog.PageOutputName);
            }
            if (copy is null) return null;
            target = new(copy);
            recheck = false;
        }
    }

    // Recheck after staging and again after releasing the source, carrying the last observed version.
    private async Task<(DocumentWriteTarget Target, string TempPath)?> ConfirmStagedDocumentWriteAsync(
        DocumentWriteTarget target, string tempPath, string? releasedSourcePath = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested
                && ConfirmDocumentWrite(target, recheck: true, releasedSourcePath) is { } confirmed
                && !cancellationToken.IsCancellationRequested)
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(confirmed.Path))!;
                if (RecentFiles.SameFile(folder, Path.GetDirectoryName(tempPath)!)) return (confirmed, tempPath);

                tempPath = await RelocateStagedDocumentAsync(tempPath, folder);
                target = confirmed;
            }
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
        if (cancellationToken.IsCancellationRequested) StatusMessage = "Cancelled";
        DeleteCancelledDocumentWrite(tempPath);
        return null;
    }

    private static async Task<string> RelocateStagedDocumentAsync(string tempPath, string folder)
    {
        // A different volume still needs a complete temporary file beside the new destination.
        var relocated = Path.Combine(folder, $"~{Guid.NewGuid():N}{Path.GetExtension(tempPath)}");
        var ownsRelocated = false;
        try
        {
            await using (var source = File.OpenRead(tempPath))
            await using (var output = new FileStream(relocated, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                ownsRelocated = true;
                await source.CopyToAsync(output);
                output.Flush(flushToDisk: true);
            }
            File.Delete(tempPath);
        }
        catch
        {
            if (ownsRelocated) TryDelete(relocated);
            throw;
        }
        return relocated;
    }

    private async Task<(DocumentWriteTarget Target, string TempPath)?> ReleaseAndConfirmDocumentWriteAsync(
        DocumentWriteTarget target, string tempPath, string sourcePath, byte[] openedRevision,
        ViewState restore, string? originalPassword, CancellationToken cancellationToken = default)
    {
        var fingerprint = _diskFingerprint;
        var convertedFrom = _convertedFrom;
        var keepVersions = _keepVersions;
        (DocumentWriteTarget Target, string TempPath)? confirmed = null;
        try
        {
            _keepVersions = true;
            await ReleaseDocumentAsync();
            confirmed = await ConfirmStagedDocumentWriteAsync(target, tempPath,
                convertedFrom is null ? sourcePath : null, cancellationToken);
            return confirmed;
        }
        finally
        {
            _keepVersions = keepVersions;
            if (confirmed is null && _document is null)
            {
                // A late cancellation must keep the open revision and its unsaved edits in the tab.
                _password = originalPassword;
                var reopened = await _engine.OpenBytesAsync(openedRevision, sourcePath, originalPassword, CancellationToken.None); // Restoring the work must finish.
                _diskFingerprint = fingerprint;
                _convertedFrom = convertedFrom;
                // The native revision still matches these pages. Pending edits and undo steps refer to them.
                LoadDocument(reopened, restore, keepPages: true);
            }
        }
    }

    private void DeleteCancelledDocumentWrite(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            StatusMessage = Loc.F("Could not delete the temporary file: {0}", path);
        }
    }
}
