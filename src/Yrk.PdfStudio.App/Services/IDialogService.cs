using System.Security.Cryptography.X509Certificates;
using System.Windows.Media.Imaging;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Ocr;
using Yrk.PdfStudio.Core.Pdf.Scan;

namespace Yrk.PdfStudio.App.Services;

public enum SaveChangesChoice
{
    Save,
    Discard,
    Cancel,
}

public enum ExternalFileSaveChoice
{
    Cancel,
    SaveAs,
    Overwrite,
}

/// <param name="LockWithDigitalId">After placing it, also sign the document with a digital ID.</param>
public sealed record SignatureDialogResult(SignatureArt Art, bool Remember, bool LockWithDigitalId);

/// <summary>Where to save the parts and which pages (0-based) go into each file.</summary>
/// <param name="Titles">The bookmark title of each part when split at bookmarks (empty: the pages before the first one).</param>
public sealed record ScanCleanupChoice(bool Straighten, bool TrimEdges, bool DeleteBlank);

public sealed record ReaderBookmarkAnswer(string Name, string Color, bool Remove = false);

public sealed record SplitPlan(string Folder, IReadOnlyList<IReadOnlyList<int>> Parts, IReadOnlyList<string>? Titles = null);

public sealed record ImagesToPdfRequest(IReadOnlyList<string> Files, ImagesToPdfOptions Options);

/// <param name="OutputFolder">Null or empty means each source file's own folder.</param>
public sealed record ConvertScanRequest(IReadOnlyList<string> Files, IReadOnlyList<string> Languages,
    OcrPageSelection Pages = OcrPageSelection.PagesWithoutText, bool SearchablePdf = true,
    bool Word = false, bool Text = false, bool ReviewUncertainWords = true, string? OutputFolder = null);

public sealed record ConvertScanResult(string Summary, IReadOnlyList<string> OutputFiles, string AllText);

/// <summary>What the user chose in the digital signature dialog. The caller owns (and disposes) the certificate.</summary>
public sealed record DigitalSignOptions(
    X509Certificate2 Certificate,
    string? Reason,
    string? Location,
    bool Visible,
    BitmapSource? Handwritten,
    Uri? TimestampUrl,
    Core.Pdf.Signatures.PdfCertification Certification = Core.Pdf.Signatures.PdfCertification.None,
    bool LongTermValidation = false);

/// <summary>The caller owns the session, including after the dialog closes.</summary>
public sealed record ScanRequest(ScanSession Session, ScanSettings Settings, bool Ocr, IReadOnlyList<string> OcrLanguages,
    ScanOutputFormat Format = ScanOutputFormat.Pdf);

/// <summary>Keeps view models free of window and dialog code.</summary>
public interface IDialogService
{
    ReaderBookmarkAnswer? AskReaderBookmark(string name, string color, bool existing, bool focusColour = false);

    string? PickPdfFile(string title = "Open");

    /// <returns>Chosen paths in order, or an empty list when cancelled.</returns>
    IReadOnlyList<string> PickPdfFiles(string title = "Open");

    /// <returns>A picture file (PNG, JPEG, BMP, GIF, TIFF), or null if the user cancelled.</returns>
    string? PickImageFile(string title);

    /// <returns>The chosen path, or null if the user cancelled.</returns>
    string? PickSavePdfFile(string currentPath);

    /// <returns>The password, or null if the user cancelled.</returns>
    string? PromptPassword(string fileName, bool previousAttemptFailed);

    /// <summary>Asks for the owner password to lift a document's restrictions; null when cancelled.</summary>
    string? AskOwnerPassword(string fileName, string reason, bool previousAttemptFailed);

    /// <summary>Asks for the password of a protected file again before a change is written; null when cancelled.</summary>
    string? ConfirmPassword(string fileName, string message, bool previousAttemptFailed);

    /// <summary>The Protect with password dialog; null when cancelled.</summary>
    Yrk.PdfStudio.Core.Pdf.Security.PdfProtection? AskProtection();

    /// <summary>The watermark, header and footer dialog; null when cancelled.</summary>
    Imaging.PageMarkSettings? AskPageMarks(ViewModels.PageMarksViewModel model);

    SaveChangesChoice AskSaveChanges(string fileName);

    ExternalFileSaveChoice AskIllustratorOverwrite(string fileName);

    ExternalFileSaveChoice AskExternalFileSave(string fileName);

    /// <summary>Lets the user draw, type or import a signature.</summary>
    /// <param name="preparePdf">Renders and crops a PDF chosen as signature (null when it has no page).</param>
    SignatureDialogResult? CreateSignature(Func<byte[], Task<SignatureArt?>> preparePdf);

    CertifiedCopyOptions? AskCertifiedCopy(IReadOnlyList<SavedSignature> signatures);

    /// <summary>The rubber stamp dialog; null when cancelled.</summary>
    StampRequest? AskStamp(StampSettings settings, bool manyFiles = false);

    /// <summary>Name, dropdown choices and "required" for a new form field; null when cancelled.</summary>
    FormFieldAnswer? AskFormField(Yrk.PdfStudio.Core.Pdf.Forms.PdfNewFieldKind kind, string suggestedName, FormFieldAnswer? existing = null);

    /// <summary>Save dialog for a new PDF; asks before overwriting.</summary>
    string? PickSavePdfFile(string suggestedFileName, string? initialFolder, string title);

    /// <summary>The ordered list of PDFs to combine, or null if cancelled.</summary>
    IReadOnlyList<string>? AskCombine(IReadOnlyList<string> initialFiles);

    ImagesToPdfRequest? AskImagesToPdf();
    ScanRequest? AskScan(ScanSession session, IScannerService scanner);

    /// <summary>The e-Tax Invoice form; null when cancelled.</summary>
    Yrk.PdfStudio.Core.Pdf.ETax.TaxInvoice? AskETaxInvoice(ETaxSettings settings);

    /// <summary>The amount in words window; returns the words to put on the page, or null.</summary>
    string? AskAmountWords(bool canPlace);

    /// <summary>What to fix of what the scan check found; null when cancelled.</summary>
    ScanCleanupChoice? AskScanCleanup(IReadOnlyList<int> tilted, IReadOnlyList<int> edged, IReadOnlyList<int> blank);

    SplitPlan? AskSplit(int pageCount, string defaultFolder, IReadOnlyList<Yrk.PdfStudio.Core.Pdf.PdfBookmark> bookmarks);

    PdfCompressionOptions? AskCompression();

    /// <param name="lockOnly">A handwritten signature was just placed: offer an invisible signature first.</param>
    DigitalSignOptions? AskDigitalSign(IReadOnlyList<SavedSignature> signatures, bool lockOnly = false, bool alreadySigned = false);

    /// <summary>Warns before adding another signature; false when cancelled.</summary>
    bool ConfirmSignAgain(int signatureCount, bool hasUnsavedEdits);

    OcrOptions? AskOcr();

    ConvertScanRequest? AskConvertScan(IEnumerable<string> initialFiles);

    ViewModels.OcrReviewChoice AskOcrReview(ViewModels.OcrReviewViewModel model);

    void ShowConvertScanResult(ConvertScanResult result);

    /// <summary>A real-world length for calibrating a scale, or null if cancelled.</summary>
    (double Value, string Unit)? AskLength(string defaultUnit);

    void ShowAbout(ViewModels.MainViewModel.AboutModel model);

    void ShowPrivacy(ViewModels.MainViewModel.AboutModel model);

    /// <summary>Ways to send suggestions and problem reports (the app sends nothing itself).</summary>
    void ShowFeedback(string version);

    /// <summary>Shows the comparison in its own window (not modal); the window disposes the model when closed.</summary>
    void ShowCompare(ViewModels.CompareViewModel model);

    /// <summary>The print dialog; null when cancelled.</summary>
    PrintSettings? AskPrint(ViewModels.PrintViewModel model);

    void ShowInfo(string message);

    /// <summary>Shows the Windows certificate details window.</summary>
    void ShowCertificate(X509Certificate2 certificate);

    bool ConfirmTrustCertificate(X509Certificate2 certificate);

    void ShowTrustedCertificates(TrustedCertificateStore store);

    /// <summary>OK / Cancel question; true for OK.</summary>
    bool Confirm(string message);

    /// <summary>The Export dialog, with <paramref name="format"/> chosen when given; null when cancelled.</summary>
    ExportSettings? AskExport(int pageCount, int currentPage, bool batch = false, ExportFormat? format = null);

    /// <summary>Tools ▸ Process many files: the files, the job and the output folder; null when cancelled.</summary>
    BatchRequest? AskBatch(IEnumerable<string> initialFiles, BatchAction? action = null);

    /// <summary>Save dialog for any file type; asks before overwriting.</summary>
    string? PickSaveFile(string suggestedFileName, string? initialFolder, string title, string filter, string extension);

    /// <summary>Choose which reading data to clear with recent files; null when cancelled.</summary>
    ClearRecentChoice? ConfirmClearRecent();

    /// <summary>Yes / No question; true for Yes.</summary>
    bool AskYesNo(string message);

    bool AskYesNoDefaultNo(string message);

    bool ConfirmCompressionWithSignatures(string message);

    void ShowError(ErrorInfo errorInfo, Exception? ex = null, params object[] args);
}

public sealed record ClearRecentChoice(bool Positions, bool Bookmarks);
