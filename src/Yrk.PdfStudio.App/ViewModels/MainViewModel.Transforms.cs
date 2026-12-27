using Yrk.PdfStudio.App.Services;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>
/// Whole-file operations (digital signing, OCR, redaction): pending edits are saved first, the bytes
/// are processed, and the result is written to the chosen file and opened. Nothing on disk changes
/// unless the operation succeeds.
/// </summary>
public sealed partial class MainViewModel
{
    private CancellationTokenSource? _operation;
    private string _operationText = string.Empty;
    private IRelayCommand? _cancelOperationCommand;

    public bool IsOperationRunning => _operation is not null;

    public string OperationText
    {
        get => _operationText;
        private set => SetProperty(ref _operationText, Loc.T(value));
    }

    public IRelayCommand CancelOperationCommand => _cancelOperationCommand ??= new RelayCommand(() => _operation?.Cancel());

    /// <summary>
    /// Runs <paramref name="transform"/> on the current document's bytes (with pending edits) and opens the
    /// result from <paramref name="targetPath"/>. The transform returns null when there is nothing to write.
    /// </summary>
    /// <returns>The path written, or null when nothing was written.</returns>
    private Task<string?> TransformToFileAsync(
        string targetPath,
        string busyText,
        Func<IPdfDocument, byte[], CancellationToken, Task<byte[]?>> transform,
        bool appliesRedactions = false) =>
        TransformWithWarningsAsync(targetPath, busyText, transform, appliesRedactions, removesSignatures: appliesRedactions);

    private async Task<string?> TransformWithWarningsAsync(
        string targetPath,
        string busyText,
        Func<IPdfDocument, byte[], CancellationToken, Task<byte[]?>> transform,
        bool appliesRedactions = false,
        bool removesSignatures = false)
    {
        if (_document is not { } document || IsBusy || (!appliesRedactions && !ConfirmUnappliedRedactions()))
        {
            return null;
        }

        busyText = Loc.T(busyText);
        if (ConfirmDocumentWrite(new(targetPath)) is not { } target) return null;
        targetPath = target.Path;
        CommitEditsRequested?.Invoke(this, EventArgs.Empty);
        IsBusy = true; // Nothing else may change the document between the question and the work.
        var saveAllowed = false;
        try
        {
            saveAllowed = await ConfirmRemovedContentSaveAsync(document, removesSignatures) && document == _document;
        }
        finally
        {
            if (!saveAllowed) IsBusy = false;
        }

        if (!saveAllowed) return null;
        EndPlacement();
        _operation = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsOperationRunning));
        OperationText = busyText;
        StatusMessage = busyText;
        var restore = CaptureViewState();
        var originalPassword = _password;
        var readingMarksPath = document.FilePath;
        var folder = Path.GetDirectoryName(Path.GetFullPath(targetPath))!;
        var editsPath = Path.Combine(folder, $"~{Path.GetFileNameWithoutExtension(document.FilePath)}.{Guid.NewGuid():N}.yrk-saving");
        var tempPath = Path.Combine(folder, $"~{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.yrk-writing");
        ErrorInfo? error = null;
        Exception? failure = null;
        string? failurePath = null;
        var reopening = false;
        try
        {
            try
            {
                byte[] input;
                byte[] openedRevision;
                var signed = false;
                var consent = new PageRemovalConsent();
                var (candidate, nativeRevision) = await PrepareRemovalCandidateAsync(document, removesSignatures);
                await using var copy = candidate;
                var working = copy ?? document;
                if (IsDirty)
                {
                    var realText = CanWriteRealText;
                    var fieldLooks = BuildFieldLooks(); // Before the fields are committed and reloaded.
                    await CommitOverlaysAsync(working, keepText: realText);
                    fieldLooks = await PurgeDeletedCommentsAsync(working, fieldLooks);
                    if (working.IsEncrypted) openedRevision = await working.SaveToBytesAsync();
                    else
                    {
                        await working.SaveAsync(editsPath);
                        openedRevision = await File.ReadAllBytesAsync(editsPath);
                        File.Delete(editsPath);
                    }
                    byte[] saved;
                    (saved, signed) = await PrepareNativeSaveAsync(document, openedRevision);
                    saved = ApplyFieldLooks(saved, fieldLooks);
                    input = ApplyNewFields(ApplyLayerDefaults(ApplyTextEdits(realText ? ApplyPlacedText(saved) : saved)));
                }
                else
                {
                    input = openedRevision = await ReadOriginalDiskBytesAsync(document.FilePath, _operation.Token)
                        ?? await document.SaveToBytesAsync(_operation.Token);
                }

                if (!signed) input = await FinishPageRemovalAsync(working, input, consent);
                var output = await transform(working, input, _operation.Token);
                if (output is null)
                {
                    return null;
                }

                // A signed input could not be cleaned above. This copy loses its signatures, so it can be now.
                if (removesSignatures) await _signatureFirstPassTask;
                var stripCopy = removesSignatures && (StripIllustrator || (HasSignatures && await HasUncertainSignedEditsAsync(document)));
                if (removesSignatures && (_contentRemoved || stripCopy))
                    output = await FinishPageRemovalAsync(output, document.FilePath, _password, document.PageCount,
                        removeSignatures: true, removed: CaptureRemovedContent() with { Strip = stripCopy }, consent: consent);

                await PdfTemporaryFiles.WriteDurableAsync(tempPath, output);
                if (await ConfirmStagedDocumentWriteAsync(target, tempPath, cancellationToken: _operation.Token) is not { } staged)
                {
                    _password = originalPassword;
                    return null;
                }
                (target, tempPath) = staged;

                reopening = true;
                BeginDocumentReopen(); // Each overlapping operation releases only its own reopen scope.
                if (await ReleaseAndConfirmDocumentWriteAsync(target, tempPath, readingMarksPath, nativeRevision ?? openedRevision,
                    restore, originalPassword, _operation.Token) is not { } confirmed) return null;
                (target, tempPath) = confirmed;
            }
            catch (OperationCanceledException)
            {
                _password = originalPassword;
                StatusMessage = "Cancelled";
                DeleteCancelledDocumentWrite(tempPath);
                return null;
            }
            catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException or CryptographicException or HttpRequestException)
            {
                TryDelete(tempPath);
                _password = originalPassword;
                App.LogMessage("Document transform failed: " + ex);
                error = TransformError(ex);
                failure = ex;
                StatusMessage = string.Empty;
                return null;
            }
            targetPath = target.Path;
            var savedPath = targetPath;
            try
            {
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                savedPath = UniqueSiblingPath(targetPath, "new");
                try { File.Move(tempPath, savedPath); }
                catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
                {
                    _password = originalPassword; // Nothing was replaced.
                    error = ErrorCatalog.FileSaveIncomplete;
                    failure = moveError;
                    failurePath = tempPath;
                    StatusMessage = string.Empty;
                    return null;
                }
                App.LogMessage("Document replacement failed: " + ex);
                error = ErrorCatalog.FileReplace;
                failure = ex;
            }

            SaveReadingMarks(readingMarksPath, savedPath);
            AcknowledgeSavedCuts();
            ClearEdits();
            if (!await OpenDocumentAsync(savedPath, _password, restore, keepEdits: false))
            {
                error = ErrorCatalog.FileSaveIncomplete;
                failurePath = savedPath;
                StatusMessage = string.Empty;
                return null;
            }
            return savedPath;
        }
        finally
        {
            TryDelete(editsPath);
            if (reopening) EndDocumentReopen();
            _operation.Dispose();
            _operation = null;
            OnPropertyChanged(nameof(IsOperationRunning));
            if (StatusMessage == busyText || StatusMessage == OperationText)
            {
                StatusMessage = string.Empty;
            }

            OperationText = string.Empty;
            IsBusy = false;
            // ShowError is modal: release the progress UI before entering its message loop.
            if (error is not null)
            {
                _dialogs.ShowError(error, failure, failurePath is null ? [] : [failurePath]);
            }
        }
    }

    internal static ErrorInfo TransformError(Exception ex) => ex.Data["RevocationKind"] switch
    {
        "unavailable" => ErrorCatalog.SignatureRevocationUnavailable,
        "invalid" => ErrorCatalog.SignatureRevocationInvalid,
        _ => ErrorCatalog.EditTransform,
    };

    /// <summary>Reports progress of the running operation (shown above the page area with a Cancel button).</summary>
    private void ReportOperation(string text)
    {
        OperationText = text;
        StatusMessage = text;
    }
}
