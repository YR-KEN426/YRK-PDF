using Yrk.PdfStudio.App.Services;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Archive;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>Save a copy as PDF/A-2b, the ISO standard for keeping documents for the long term.</summary>
public sealed partial class MainViewModel
{
    private IAsyncRelayCommand? _saveAsPdfACommand;

    public IAsyncRelayCommand SaveAsPdfACommand => _saveAsPdfACommand ??= new AsyncRelayCommand(SaveAsPdfAAsync);

    /// <summary>The translated list of what a conversion changed or what stops it.</summary>
    internal static string Describe(IEnumerable<PdfANote> notes) =>
        string.Join("\n", notes.Select(n => "• " + (n.Argument is null ? Loc.T(n.Format) : Loc.F(n.Format, n.Argument))));

    private async Task SaveAsPdfAAsync()
    {
        if (_document is null || IsBusy || !await EnsureAllowedAsync(PdfPermissions.All, "save it as PDF/A"))
        {
            return;
        }

        CommitEditsRequested?.Invoke(this, EventArgs.Empty);
        // Saving first forgets what was removed, but a signed file still has the old content after that save.
        var contentRemoved = _contentRemoved || StripIllustrator;
        var removed = CaptureRemovedContent();
        var consent = new PageRemovalConsent();
        // Check the source before a save-first operation adds a new signed-file revision.
        await _signatureFirstPassTask;
        if (_document is not { } original) return;
        var uncertainHistory = !removed.Strip && HasSignatures && await HasUncertainSignedEditsAsync(original);
        if (HasUnsavedOverlays
            && _dialogs.AskYesNo("Signatures, added text, form entries and text edits go into the PDF/A copy once they are saved.\n\nSave the document first?"))
        {
            contentRemoved = ContentRemovalPending;
            // Keep the map that saving updates with renamed fields before ClearEdits replaces it.
            removed = (_pagesRemoved || _recoveredRemoval, _replacedFormValues, StripIllustrator);
            if (!await SaveCurrentWithConsentAsync(consent, checkSignatureRemovingCopy: contentRemoved)) return;
        }

        if (_document is not { } document || !ConfirmUnappliedRedactions())
        {
            return;
        }

        var source = GetSaveSourcePath(document);
        var name = Path.GetFileNameWithoutExtension(source) + " (PDF-A).pdf";
        if (_dialogs.PickSavePdfFile(name, Path.GetDirectoryName(source), "Save as PDF/A") is not { } path)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Converting to PDF/A…";
        try
        {
            byte[] bytes;
            var signed = false;
            if (uncertainHistory)
            {
                contentRemoved = true;
                removed = removed with { Strip = true };
            }
            if (contentRemoved)
            {
                await using var copy = await _engine.OpenBytesAsync(await document.SaveToBytesAsync(),
                    document.FilePath, document.OpenPassword);
                await copy.PurgeDeletedAnnotationsAsync();
                bytes = await copy.SaveDecryptedAsync();
                signed = await Task.Run(() => PdfPageRemoval.HasSignatures(bytes));
                bytes = await FinishPageRemovalAsync(bytes, document.FilePath, null, document.PageCount,
                    removeSignatures: true, removed, consent);
            }
            else bytes = await document.SaveDecryptedAsync();
            var title = Path.GetFileNameWithoutExtension(source);
            var result = await Task.Run(() => PdfA.Convert(bytes, new WpfPdfAFontSource(), title));
            if (signed) // Already taken out above, so the conversion did not see them.
                result = result with { Changes = [.. result.Changes, new("Removed digital signatures, which a converted copy can no longer keep valid")] };
            if (ConfirmDocumentWrite(new(path)) is not { } destination)
            {
                StatusMessage = string.Empty;
                return;
            }
            // Write beside the target first: a full disk must not leave a cut-off copy of the file being replaced.
            var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination.Path))!, "." + Guid.NewGuid().ToString("N") + ".yrk-pdfa.tmp");
            string target;
            try
            {
                await Core.Pdf.Pdfium.PdfTemporaryFiles.WriteDurableAsync(temp, result.Pdf);
                StatusMessage = string.Empty;
                if (await ConfirmStagedDocumentWriteAsync(destination, temp) is not { } staged) return;
                temp = staged.TempPath;
                target = staged.Target.Path;
                // The open tab keeps its own version on record, so its next save asks before replacing the PDF/A.
                File.Move(temp, target, overwrite: true);
            }
            finally { TryDelete(temp); }
            StatusMessage = Loc.F("Saved as PDF/A: {0}", Path.GetFileName(target));
            _dialogs.ShowInfo(Loc.F("Saved as PDF/A-2b: {0}", Path.GetFileName(target))
                + (result.Changes.Count > 0 ? "\n\n" + Loc.T("Adjusted for the standard:") + "\n" + Describe(result.Changes) : string.Empty));
        }
        catch (OperationCanceledException)
        {
            StatusMessage = string.Empty;
        }
        catch (PdfAException ex)
        {
            StatusMessage = string.Empty;
            _dialogs.ShowError(ErrorCatalog.ExportPdfAUnsupported, ex);
        }
        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = string.Empty;
            _dialogs.ShowError(ErrorCatalog.ExportPdfA, ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
