using System.IO;
using Yrk.PdfStudio.App.Services;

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

    private DiskFingerprint? ChangedDiskFingerprint(string path, DiskFingerprint? approved = null) =>
        IsDocumentPath(path) && _diskFingerprint is { } opened
        && DiskFingerprint.Read(path) is { } current && current != opened && current != approved
            ? current : null;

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

    private readonly record struct DocumentWriteTarget(string Path, DiskFingerprint? Approved = null);

    /// <summary>Checks a proposed overwrite and returns the selected destination, or null when cancelled.</summary>
    private DocumentWriteTarget? ConfirmDocumentWrite(DocumentWriteTarget target)
    {
        var path = target.Path;
        if (ChangedDiskFingerprint(path, target.Approved) is not { } current) return target;

        switch (_dialogs.AskExternalFileSave(Path.GetFileName(path)))
        {
            case ExternalFileSaveChoice.Overwrite:
                return new(path, current);
            case ExternalFileSaveChoice.SaveAs:
                while (_dialogs.PickSavePdfFile(path) is { } copy)
                {
                    if (!IsDocumentPath(copy)) return new(copy);
                    _dialogs.ShowError(ErrorCatalog.PageOutputName);
                }
                break;
        }
        return null;
    }

    // Recheck after writing the temp file. The same approved version needs no second prompt.
    private async Task<(string TargetPath, string TempPath)?> ConfirmStagedDocumentWriteAsync(
        DocumentWriteTarget target, string tempPath)
    {
        if (ConfirmDocumentWrite(target) is not { } confirmed)
        {
            TryDelete(tempPath);
            return null;
        }
        if (confirmed.Path == target.Path) return (target.Path, tempPath);

        var folder = Path.GetDirectoryName(Path.GetFullPath(confirmed.Path))!;
        if (RecentFiles.SameFile(folder, Path.GetDirectoryName(tempPath)!)) return (confirmed.Path, tempPath);

        // A different volume still needs a complete temporary file beside the new destination.
        var relocated = Path.Combine(folder, $"~{Guid.NewGuid():N}{Path.GetExtension(tempPath)}");
        var ownsRelocated = false;
        try
        {
            await using var source = File.OpenRead(tempPath);
            await using var output = new FileStream(relocated, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
            ownsRelocated = true;
            await source.CopyToAsync(output);
            output.Flush(flushToDisk: true);
        }
        catch
        {
            if (ownsRelocated) TryDelete(relocated);
            throw;
        }
        TryDelete(tempPath);
        return (confirmed.Path, relocated);
    }

    // Save and transforms reopen their output. Writers that leave the document open refresh it here.
    private void RecordDocumentWrite(string path)
    {
        if (IsDocumentPath(path)) _diskFingerprint = DiskFingerprint.Read(path);
    }
}
