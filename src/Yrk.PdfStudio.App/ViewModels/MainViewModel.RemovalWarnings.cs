using System.IO;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.App.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>
    /// The bytes to look for signatures and form features in: the open document's own, as saving reads them. The file
    /// on disk may be another version, so it is only used for a document that cannot be written to memory.
    /// </summary>
    private async Task<byte[]> ReadForWarningsAsync(IPdfDocument document)
    {
        try
        {
            return await document.SaveToBytesAsync();
        }
        catch (NotSupportedException)
        {
            return await ReadOriginalDiskBytesAsync(document.FilePath)
                ?? throw new IOException("The file changed on disk, so it could not be checked before the change.");
        }
    }

    private async Task<bool> ConfirmPageDeletionAsync(IPdfDocument document, string? ordinaryQuestion)
    {
        try
        {
            var bytes = await ReadForWarningsAsync(document);
            if (!await Task.Run(() => PdfPageRemoval.HasSignatures(bytes, document.OpenPassword)))
                return ordinaryQuestion is null || _dialogs.Confirm(ordinaryQuestion);

            if (!_dialogs.Confirm(Loc.T("This document has digital signatures. To keep them, the deleted pages stay inside the file and can be recovered. YRK PDF will show that the document was changed after signing, and other programs such as Adobe Acrobat may show the signatures as invalid.\n\nIf you will send the file to someone else, use Extract pages to make a new file with only the pages you want.\n\nDelete the pages?")))
                return false;

            _signedPageDeletionConfirmed = true;
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false; // The document was closed while it was being checked.
        }
        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError(ErrorCatalog.FileSave, ex);
            return false;
        }
    }

    private async Task<bool> ConfirmRemovedContentSaveAsync(IPdfDocument document, bool removesSignatures = false)
    {
        var contentRemovalPending = ContentRemovalPending;
        if (!contentRemovalPending && !removesSignatures) return true;

        try
        {
            var bytes = await ReadForWarningsAsync(document);
            var signed = await Task.Run(() => PdfPageRemoval.HasSignatures(bytes, document.OpenPassword));
            var features = await Task.Run(() => PdfPageRemoval.GetFormFeatures(bytes, document.OpenPassword));
            var warnings = new List<string>();
            if (signed && !removesSignatures
                && (!_signedPageDeletionConfirmed || _nonPageContentRemoved || HasTextEdits || _fieldChanges.Count > 0))
            {
                warnings.Add(Loc.T("This document has digital signatures. To keep them, the old content you changed or deleted stays inside the file and can be recovered."));
            }

            if (contentRemovalPending && features.HasXfa && (_formChanged || _fieldEdits.Count > 0 || _fieldLooks.Count > 0 || _fieldChanges.Count > 0))
                warnings.Add(Loc.T("This form also keeps its values in a second format (XFA) that YRK PDF does not change. The old values may still be in the file."));

            if ((!signed || removesSignatures) && features.HasUsageRights)
                warnings.Add(Loc.T("This form has special rights for Adobe Reader. Saving removes them, so it may no longer be possible to fill in or save the form in Adobe Reader."));

            if (warnings.Count == 0) return true;
            warnings.Add(Loc.T("Save anyway?"));
            return _dialogs.Confirm(string.Join("\n\n", warnings));
        }
        catch (ObjectDisposedException)
        {
            return false; // The document was closed while it was being checked.
        }
        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError(ErrorCatalog.FileSave, ex);
            return false;
        }
    }
}
