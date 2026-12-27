using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using CheckBox = System.Windows.Controls.CheckBox;
using StackPanel = System.Windows.Controls.StackPanel;
using System.Windows.Interop;
using Microsoft.Win32;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Ocr;
using Yrk.PdfStudio.Core.Pdf.Scan;

namespace Yrk.PdfStudio.App.Services;

public sealed class DialogService : IDialogService
{
    private readonly Window? _owner;

    public DialogService() { }

    public DialogService(Window owner) => _owner = owner;

    public ScanRequest? AskScan(ScanSession session, IScannerService scanner)
    {
        var dialog = new ScanDialog(session, scanner) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Request : null;
    }

    public const string Caption = "YRK PDF";

    public ReaderBookmarkAnswer? AskReaderBookmark(string name, string color, bool existing, bool focusColour = false)
    {
        var dialog = new ReaderBookmarkDialog(name, color, existing, focusColour) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Answer : null;
    }

    private const string PdfFilter = "PDF documents (*.pdf)|*.pdf|All files (*.*)|*.*";

    private const string OpenFilter = "All supported files (*.pdf;*.ai;*.dwg;*.dxf)|*.pdf;*.ai;*.dwg;*.dxf|PDF documents (*.pdf)|*.pdf|" +
        "AutoCAD drawings (*.dwg;*.dxf)|*.dwg;*.dxf|Illustrator files (*.ai)|*.ai|All files (*.*)|*.*";

    private Window? Owner => _owner ?? Application.Current?.MainWindow;

    public string? PickPdfFile(string title = "Open")
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T(title),
            Filter = Loc.T(OpenFilter),
            CheckFileExists = true,
        };
        return ShowDialog(dialog) ? dialog.FileName : null;
    }

    public IReadOnlyList<string> PickPdfFiles(string title = "Open")
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T(title),
            Filter = Loc.T(OpenFilter),
            CheckFileExists = true,
            Multiselect = true,
        };
        return ShowDialog(dialog) ? dialog.FileNames : [];
    }

    public string? PickImageFile(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T(title),
            Filter = Loc.T("Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"),
            CheckFileExists = true,
        };
        return ShowDialog(dialog) ? dialog.FileName : null;
    }

    public string? PickSavePdfFile(string currentPath)
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Save a copy"),
            Filter = Loc.T(PdfFilter),
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Path.GetDirectoryName(currentPath),
            FileName = Path.GetFileName(currentPath),
        };
        return ShowDialog(dialog) ? dialog.FileName : null;
    }

    public string? PromptPassword(string fileName, bool previousAttemptFailed)
    {
        var dialog = new PasswordDialog(fileName, previousAttemptFailed) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Password : null;
    }

    public string? AskOwnerPassword(string fileName, string reason, bool previousAttemptFailed)
    {
        var dialog = new PasswordDialog(fileName, previousAttemptFailed, reason, Loc.T("Unlock")) { Owner = Owner, Title = Loc.T("Owner password") };
        return dialog.ShowDialog() == true ? dialog.Password : null;
    }

    public string? ConfirmPassword(string fileName, string message, bool previousAttemptFailed)
    {
        var dialog = new PasswordDialog(fileName, previousAttemptFailed, message, Loc.T("Continue")) { Owner = Owner, Title = Loc.T("Confirm the password") };
        return dialog.ShowDialog() == true ? dialog.Password : null;
    }

    public Imaging.PageMarkSettings? AskPageMarks(ViewModels.PageMarksViewModel model)
    {
        var dialog = new PageMarksDialog(model) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Settings : null;
    }

    public Yrk.PdfStudio.Core.Pdf.Security.PdfProtection? AskProtection()
    {
        var dialog = new ProtectDialog { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Protection : null;
    }

    public SaveChangesChoice AskSaveChanges(string fileName)
    {
        var result = new MessageDialog(Loc.F("Save changes to \"{0}\"?", fileName), Caption,
            [new("Save", MessageBoxResult.Yes, 'S', true), new("Don't save", MessageBoxResult.No, 'D'),
             new("Cancel", MessageBoxResult.Cancel, 'C')],
            MessageBoxResult.Yes, MessageBoxResult.Cancel, MessageBoxImage.Question, Owner).ShowResult();
        return result switch
        {
            MessageBoxResult.Yes => SaveChangesChoice.Save,
            MessageBoxResult.No => SaveChangesChoice.Discard,
            _ => SaveChangesChoice.Cancel,
        };
    }

    public ExternalFileSaveChoice AskExternalFileSave(string fileName) =>
        AskOverwrite(Loc.F("\"{0}\" has changed outside YRK PDF since it was opened. Overwriting it will lose those changes.", fileName));

    public ExternalFileSaveChoice AskIllustratorOverwrite(string fileName) =>
        AskOverwrite(Loc.F("Overwriting \"{0}\" will remove Illustrator data. Some layers or effects will no longer be editable in Illustrator.", fileName));

    private ExternalFileSaveChoice AskOverwrite(string message)
    {
        var result = new MessageDialog(message, Caption,
            [new("Save as a new file…", MessageBoxResult.Yes, 'S', true), new("Overwrite", MessageBoxResult.No, 'O'),
             new("Cancel", MessageBoxResult.Cancel, 'C')],
            MessageBoxResult.Yes, MessageBoxResult.Cancel, MessageBoxImage.Warning, Owner).ShowResult();
        return result switch
        {
            MessageBoxResult.Yes => ExternalFileSaveChoice.SaveAs,
            MessageBoxResult.No => ExternalFileSaveChoice.Overwrite,
            _ => ExternalFileSaveChoice.Cancel,
        };
    }

    public SignatureDialogResult? CreateSignature(Func<byte[], Task<SignatureArt?>> preparePdf)
    {
        var dialog = new SignatureDialog(preparePdf) { Owner = Owner };
        return dialog.ShowDialog() == true && dialog.Signature is { } art
            ? new SignatureDialogResult(art, dialog.Remember, dialog.LockWithDigitalId)
            : null;
    }

    public CertifiedCopyOptions? AskCertifiedCopy(IReadOnlyList<SavedSignature> signatures)
    {
        var dialog = new CertifiedCopyDialog(signatures) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Options : null;
    }

    public StampRequest? AskStamp(StampSettings settings, bool manyFiles = false)
    {
        var dialog = new StampDialog(settings, manyFiles) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public FormFieldAnswer? AskFormField(Yrk.PdfStudio.Core.Pdf.Forms.PdfNewFieldKind kind, string suggestedName, FormFieldAnswer? existing = null)
    {
        var dialog = new FormFieldDialog(kind, suggestedName, existing) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Answer : null;
    }

    public string? PickSavePdfFile(string suggestedFileName, string? initialFolder, string title)
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T(title),
            Filter = Loc.T(PdfFilter),
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = initialFolder,
            FileName = suggestedFileName,
        };
        return ShowDialog(dialog) ? dialog.FileName : null;
    }

    public IReadOnlyList<string>? AskCombine(IReadOnlyList<string> initialFiles)
    {
        var dialog = new FileListDialog(FileListMode.CombinePdfs, initialFiles) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Files : null;
    }

    public ImagesToPdfRequest? AskImagesToPdf()
    {
        var dialog = new FileListDialog(FileListMode.ImagesToPdf, []) { Owner = Owner };
        return dialog.ShowDialog() == true ? new ImagesToPdfRequest(dialog.Files, dialog.ImageOptionsResult) : null;
    }

    public Yrk.PdfStudio.Core.Pdf.ETax.TaxInvoice? AskETaxInvoice(ETaxSettings settings)
    {
        var dialog = new ETaxInvoiceDialog(settings) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Invoice : null;
    }

    public string? AskAmountWords(bool canPlace)
    {
        var dialog = new AmountWordsDialog(canPlace) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.WordsToPlace : null;
    }

    public ScanCleanupChoice? AskScanCleanup(IReadOnlyList<int> tilted, IReadOnlyList<int> edged, IReadOnlyList<int> blank)
    {
        var dialog = new ScanCleanupDialog(tilted, edged, blank) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }

    public SplitPlan? AskSplit(int pageCount, string defaultFolder, IReadOnlyList<PdfBookmark> bookmarks)
    {
        var dialog = new SplitDialog(pageCount, defaultFolder, bookmarks) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Plan : null;
    }

    public PdfCompressionOptions? AskCompression()
    {
        var dialog = new CompressDialog { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Options : null;
    }

    public DigitalSignOptions? AskDigitalSign(IReadOnlyList<SavedSignature> signatures, bool lockOnly = false, bool alreadySigned = false)
    {
        var dialog = new DigitalSignDialog(new DigitalIdStore(), signatures, lockOnly, alreadySigned) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Options : null;
    }

    public bool ConfirmSignAgain(int signatureCount, bool hasUnsavedEdits)
    {
        var dialog = new SignAgainDialog(signatureCount, hasUnsavedEdits) { Owner = Owner };
        return dialog.ShowDialog() == true;
    }

    public OcrOptions? AskOcr()
    {
        var dialog = new OcrDialog { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Options : null;
    }

    public ConvertScanRequest? AskConvertScan(IEnumerable<string> initialFiles)
    {
        var dialog = new ConvertScanDialog(initialFiles) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Request : null;
    }

    public void ShowConvertScanResult(ConvertScanResult result) =>
        new ConvertScanResultDialog(result) { Owner = Owner }.ShowDialog();

    public ViewModels.OcrReviewChoice AskOcrReview(ViewModels.OcrReviewViewModel model)
    {
        var dialog = new OcrReviewDialog(model) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Choice : ViewModels.OcrReviewChoice.CancelFile;
    }

    public void ShowInfo(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Information);

    public (double Value, string Unit)? AskLength(string defaultUnit)
    {
        var dialog = new LengthDialog(defaultUnit) { Owner = Owner };
        return dialog.ShowDialog() == true ? (dialog.Value, dialog.Unit) : null;
    }

    public void ShowAbout(ViewModels.MainViewModel.AboutModel model) => new AboutDialog(model) { Owner = Owner }.ShowDialog();

    public void ShowPrivacy(ViewModels.MainViewModel.AboutModel model) => new PrivacyDialog(model) { Owner = Owner }.ShowDialog();

    public void ShowFeedback(string version) => new FeedbackDialog(version) { Owner = Owner }.ShowDialog();

    public void ShowCompare(ViewModels.CompareViewModel model) => new CompareWindow(model) { Owner = Owner }.Show();

    public PrintSettings? AskPrint(ViewModels.PrintViewModel model)
    {
        var dialog = new PrintDialog(model) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Settings : null;
    }

    public BatchRequest? AskBatch(IEnumerable<string> initialFiles, BatchAction? action = null)
    {
        var dialog = new BatchDialog(initialFiles, action) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Request : null;
    }

    public ExportSettings? AskExport(int pageCount, int currentPage, bool batch = false, ExportFormat? format = null)
    {
        var dialog = new ExportDialog(pageCount, currentPage, batch, format) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Settings : null;
    }

    public string? PickSaveFile(string suggestedFileName, string? initialFolder, string title, string filter, string extension)
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T(title),
            Filter = Loc.T(filter),
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = initialFolder,
            FileName = suggestedFileName,
        };
        return ShowDialog(dialog) ? dialog.FileName : null;
    }

    public void ShowCertificate(X509Certificate2 certificate)
    {
        var owner = Owner is { } window ? new WindowInteropHelper(window).Handle : IntPtr.Zero;
        CryptUIDlgViewContext(CertStoreCertificateContext, certificate.Handle, owner, "Certificate", 0, IntPtr.Zero);
    }

    public bool ConfirmTrustCertificate(X509Certificate2 certificate) =>
        new TrustCertificateDialog(certificate) { Owner = Owner }.ShowDialog() == true;

    public void ShowTrustedCertificates(TrustedCertificateStore store) =>
        new TrustedCertificatesDialog(store) { Owner = Owner }.ShowDialog();

    private const uint CertStoreCertificateContext = 1;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("cryptui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUIDlgViewContext(uint contextType, IntPtr context, IntPtr owner, string title, uint flags, IntPtr reserved);

    public ClearRecentChoice? ConfirmClearRecent()
    {
        var positions = new CheckBox
        {
            Content = Loc.T("Saved reading positions"), IsChecked = true, Margin = new Thickness(0, 12, 0, 0),
        };
        var bookmarks = new CheckBox
        {
            Content = Loc.T("Reading marks"), IsChecked = false, Margin = new Thickness(0, 8, 0, 0),
        };
        var options = new StackPanel();
        options.Children.Add(positions);
        options.Children.Add(bookmarks);
        var dialog = new MessageDialog(Loc.T("The recent files list and opening times will always be cleared. Choose any reading data to clear too."),
            Caption, [new("OK", MessageBoxResult.OK, 'O'), new("Cancel", MessageBoxResult.Cancel, 'C')],
            MessageBoxResult.Cancel, MessageBoxResult.Cancel, MessageBoxImage.Question, Owner, options);
        return dialog.ShowResult() == MessageBoxResult.OK
            ? new ClearRecentChoice(positions.IsChecked == true, bookmarks.IsChecked == true) : null;
    }

    public bool Confirm(string message) =>
        Show(message, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    public bool AskYesNo(string message) =>
        Show(message, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    // Destructive certificate actions keep No selected by default.
    public bool AskYesNoDefaultNo(string message) =>
        Show(message, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public bool ConfirmCompressionWithSignatures(string message) =>
        new MessageDialog(message, Caption,
            [new("Continue compression", MessageBoxResult.Yes, 'P'), new("Cancel", MessageBoxResult.Cancel, 'C')],
            MessageBoxResult.Cancel, MessageBoxResult.Cancel, MessageBoxImage.Warning, Owner).ShowResult() == MessageBoxResult.Yes;

    private MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage icon,
        MessageBoxResult? defaultResult = null)
    {
        MessageDialogButton[] choices = buttons switch
        {
            MessageBoxButton.YesNo => [new("Yes", MessageBoxResult.Yes, 'Y', true), new("No", MessageBoxResult.No, 'N')],
            MessageBoxButton.OKCancel => [new("OK", MessageBoxResult.OK, 'O', true), new("Cancel", MessageBoxResult.Cancel, 'C')],
            _ => [new("OK", MessageBoxResult.OK, 'O', true)],
        };
        var dismiss = buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK,
        };
        return new MessageDialog(Loc.T(message), Caption, choices, defaultResult ?? choices[0].Result,
            dismiss, icon, Owner).ShowResult();
    }

    public void ShowError(ErrorInfo errorInfo, Exception? ex = null, params object[] args)
    {
        App.LogError(errorInfo, ex);
        try
        {
            var dialog = new ErrorDialog(errorInfo, ex, args);
            if (Owner is { } owner) dialog.Owner = owner;
            else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowDialog();
        }
        catch (Exception dialogError)
        {
            App.LogMessage("Error dialog failed: " + dialogError);
            var message = args.Length == 0 ? Loc.T(errorInfo.Message) : Loc.F(errorInfo.Message, args);
            MessageBox.Show($"{message}\n\n{Loc.T("What you can do:")} {Loc.T(errorInfo.NextStep)}\n\n{errorInfo.Code}",
                Caption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool ShowDialog(CommonDialog dialog) =>
        (Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;
}
