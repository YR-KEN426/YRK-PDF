using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

public static class PdfiumSnapshotSecurity
{
    // Check the backing stream of the open document. The path on disk can now name a different file.
    public static Task<bool> CheckSnapshotOwnerAsync(this IPdfDocument document, string password) =>
        document is PdfiumDocument pdfium ? pdfium.CheckSnapshotOwnerAsync(password) : Task.FromResult(false);
}

internal sealed partial class PdfiumDocument
{
    internal Task<bool> CheckSnapshotOwnerAsync(string password) =>
        _engine.InvokeAsync(() =>
        {
            ThrowIfClosed();
            var check = PdfiumNative.FPDF_LoadCustomDocument(_fileAccess, password);
            if (check == IntPtr.Zero) return false;
            try
            {
                return PdfiumNative.FPDF_GetSecurityHandlerRevision(check) >= 0
                    && (PdfiumNative.FPDF_GetDocPermissions(check) & (uint)PdfPermissions.All) == (uint)PdfPermissions.All;
            }
            finally
            {
                PdfiumNative.FPDF_CloseDocument(check);
            }
        }, PdfWorkPriority.Interactive, CancellationToken.None);
}
