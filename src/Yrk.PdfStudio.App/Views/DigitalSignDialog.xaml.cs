using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using Microsoft.Win32;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.App.Views;

public partial class DigitalSignDialog : Window
{
    private readonly InlineProblemReport? _problemReport;
    internal Action<string> CopyReportText { get => _problemReport!.CopyText; set => _problemReport!.CopyText = value; }

    private readonly DigitalIdStore _store;
    private readonly bool _lockOnly;
    private readonly bool _alreadySigned;
    private readonly DigitalSignSettings _settings = DigitalSignSettings.Load();

    /// <param name="lockOnly">The handwritten signature is already on the page: sign invisibly by default.</param>
    public DigitalSignDialog(DigitalIdStore store, IReadOnlyList<SavedSignature> signatures, bool lockOnly = false, bool alreadySigned = false)
    {
        InitializeComponent();
        _problemReport = new InlineProblemReport(ErrorText, CopyButton, CopyFeedback);
        WindowSizing.FitToWorkArea(this);
        _store = store;
        _lockOnly = lockOnly;
        _alreadySigned = alreadySigned;
        if (alreadySigned)
        {
            CertifyChoice.SelectedIndex = 0; // Approval has PdfCertification.None.
            CertifyChoice.IsEnabled = false;
            AlreadySignedNote.Visibility = Visibility.Visible;
        }

        var handwritten = new List<HandwrittenOption> { new(Loc.T("Signer's name (no handwritten signature)"), null) };
        handwritten.AddRange(signatures.Select((signature, index) =>
            new HandwrittenOption(Loc.F("Saved signature {0}", index + 1), signature)));
        HandwrittenChoice.ItemsSource = handwritten;
        HandwrittenChoice.SelectedItem = handwritten.FirstOrDefault(h => h.Signature?.Id == _settings.HandwrittenId) ?? handwritten[0];

        ReasonInput.Text = _settings.Reason ?? string.Empty;
        LocationInput.Text = _settings.Location ?? string.Empty;
        (_settings.Visible && !lockOnly ? VisibleOption : InvisibleOption).IsChecked = true;
        TimestampBox.IsChecked = _settings.Timestamp;
        TimestampUrlInput.Text = _settings.TimestampUrl;
        LongTermBox.IsChecked = _settings.LongTermValidation;
        LoadIds(_settings.LastId);
    }

    public DigitalSignOptions? Options { get; private set; }

    private static string Key(DigitalId id) => id.FilePath ?? id.Thumbprint ?? id.Name;

    private void LoadIds(string? select)
    {
        IReadOnlyList<DigitalId> ids;
        try
        {
            ids = _store.LoadAll();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            ids = [];
            ShowError(ErrorCatalog.SignatureReadIds, ex);
        }

        IdList.ItemsSource = ids;
        IdList.SelectedItem = ids.FirstOrDefault(i => Key(i) == select) ?? ids.FirstOrDefault(i => !i.IsExpired);
        NoIdsText.Visibility = ids.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnIdSelectionChanged(object sender, RoutedEventArgs e)
    {
        PasswordPanel.Visibility = IdList.SelectedItem is DigitalId { IsFile: true } ? Visibility.Visible : Visibility.Collapsed;
        PasswordInput.Clear();
        ErrorText.Visibility = Visibility.Collapsed;
        _problemReport?.Clear();
    }

    private void OnAppearanceChanged(object sender, RoutedEventArgs e)
    {
        if (HandwrittenChoice is not null)
        {
            HandwrittenChoice.IsEnabled = VisibleOption.IsChecked == true;
        }
    }

    private void OnTimestampUrlChanged(object sender, RoutedEventArgs e)
    {
        if (TimestampHttpWarning is null || TimestampBox is null || TimestampUrlInput is null)
        {
            return; // Raised while the window is still being built.
        }

        var text = TimestampUrlInput.Text.Trim();
        var warn = TimestampBox.IsChecked == true
            && Uri.TryCreate(text, UriKind.Absolute, out var url)
            && url.Scheme == Uri.UriSchemeHttp
            && !string.Equals(text, DigitalSignSettings.DefaultTimestampUrl, StringComparison.OrdinalIgnoreCase);
        TimestampHttpWarning.Visibility = warn ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => LoadIds((IdList.SelectedItem as DigitalId) is { } id ? Key(id) : null);

    private void OnTrustedCertificates(object sender, RoutedEventArgs e) =>
        new TrustedCertificatesDialog(TrustedCertificateStore.Default) { Owner = this }.ShowDialog();

    private void OnCertificateDetails(object sender, RoutedEventArgs e)
    {
        if (IdList.SelectedItem is not DigitalId id) return;
        try
        {
            using var certificate = DigitalIdStore.Open(id, id.IsFile ? PasswordInput.Password : null);
            var details = ThemeResources.Apply(new Window
            {
                Owner = this, Title = Loc.T("Certificate details"), Width = 560,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
            }, (BackgroundProperty, "SurfaceBrush"), (ForegroundProperty, "TextBrush"), (FontFamilyProperty, "UiFont"));
            var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new System.Windows.Controls.TextBox
            {
                Text = TrustCertificateDialog.Describe(certificate), IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
            });
            var export = new System.Windows.Controls.Button
            {
                Content = Loc.T("Export certificate (.cer)"),
                Style = (Style)FindResource("SecondaryButton"),
                Margin = new Thickness(0, 12, 0, 0),
            };
            export.Click += (_, _) =>
            {
                var picker = new SaveFileDialog { Filter = Loc.T("Certificates (*.cer)|*.cer"), DefaultExt = ".cer", AddExtension = true,
                    FileName = CertificateExportFileName(certificate), OverwritePrompt = true };
                if (picker.ShowDialog(details) != true) return;
                try
                {
                    var bytes = certificate.Export(X509ContentType.Cert);
                    // Off this thread, so waiting for the small file cannot block its own continuation.
                    Task.Run(() => AtomicFileWriter.WriteAsync(picker.FileName, bytes, overwrite: true)).GetAwaiter().GetResult();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                {
                    ShowError(ErrorCatalog.SignatureCertificateExport, ex, details);
                    return;
                }
                new DialogService(details).ShowInfo(Loc.F("Saved the certificate as \"{0}\".", Path.GetFileName(picker.FileName)));
            };
            panel.Children.Add(export);
            details.Content = panel;
            details.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        { ShowError(ErrorCatalog.SignatureCertificateOpen, ex); }
    }

    internal static string CertificateExportFileName(X509Certificate2 certificate)
    {
        const int maxNameLength = 80;
        var subject = certificate.GetNameInfo(X509NameType.SimpleName, false);
        var validParts = subject.Split(Path.GetInvalidFileNameChars());
        var words = string.Join(' ', validParts).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var name = string.Join(' ', words).TrimEnd(' ', '.');
        var stem = name.Split('.', 2)[0].TrimEnd();
        var reserved = stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"
            or ['C', 'O', 'M', >= '1' and <= '9']
            or ['L', 'P', 'T', >= '1' and <= '9'];

        var limit = reserved ? maxNameLength - 1 : maxNameLength;
        if (name.Length > limit)
        {
            if (char.IsHighSurrogate(name[limit - 1]))
                limit--;
            name = name[..limit].TrimEnd(' ', '.');
        }

        if (reserved)
            name = name.Insert(stem.Length, "_");
        return (name.Length == 0 ? "certificate" : name) + ".cer";
    }

    private void OnCreateId(object sender, RoutedEventArgs e)
    {
        var dialog = new CreateDigitalIdDialog { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var id = _store.Create(dialog.SignerName, dialog.Email, dialog.Organization, dialog.Password);
            LoadIds(Key(id));
            PasswordInput.Password = dialog.Password;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            ShowError(ErrorCatalog.SignatureCreateId, ex);
        }
    }

    private void OnBackUpId(object sender, RoutedEventArgs e)
    {
        if (SelectedFileId() is not { FilePath: { } idPath } id)
        {
            return;
        }

        var picker = new SaveFileDialog
        {
            Title = Loc.T("Back up this ID"),
            FileName = Path.GetFileName(idPath),
            Filter = Loc.T("Digital ID files (*.pfx;*.p12)|*.pfx;*.p12"),
            DefaultExt = ".pfx",
        };
        if (picker.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            DigitalIdStore.BackUp(id, PasswordInput.Password, picker.FileName);
            new DialogService(this).ShowInfo(Loc.F("Saved a copy of \"{0}\". Keep it somewhere safe: anyone with this file and its password can sign as you.", id.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            ShowError(ex is CryptographicException ? ErrorCatalog.SignaturePassword : ErrorCatalog.SignatureCopyId, ex);
        }
    }

    private void OnDeleteId(object sender, RoutedEventArgs e)
    {
        if (SelectedFileId() is not { } id)
        {
            return;
        }

        var question = Loc.F("Delete \"{0}\"?\n\nDocuments already signed with it stay valid, but it can sign nothing more. The file goes to the Recycle Bin. If this ID came from a certificate authority, back it up first.", id.Name);
        if (!new DialogService(this).AskYesNoDefaultNo(question))
        {
            return;
        }

        try
        {
            _store.Delete(id, PasswordInput.Password);
            PasswordInput.Clear();
            LoadIds(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            ShowError(ex is CryptographicException ? ErrorCatalog.SignaturePassword : ErrorCatalog.SignatureChangePassword, ex);
        }
    }

    /// <summary>The selected ID file, once its password has been typed.</summary>
    private DigitalId? SelectedFileId()
    {
        if (IdList.SelectedItem is not DigitalId { IsFile: true } id)
        {
            return null;
        }

        if (PasswordInput.Password.Length == 0)
        {
            ShowError(ErrorCatalog.SignaturePasswordRequired);
            return null;
        }

        return id;
    }

    private void OnAddFile(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = Loc.T("Add a digital ID file"),
            Filter = Loc.T("Digital ID files (*.pfx;*.p12)|*.pfx;*.p12"),
            CheckFileExists = true,
        };
        if (picker.ShowDialog(this) != true)
        {
            return;
        }

        var failed = false;
        while (true)
        {
            var prompt = new PasswordDialog(Path.GetFileName(picker.FileName), failed) { Owner = this };
            if (prompt.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var id = _store.Import(picker.FileName, prompt.Password);
                LoadIds(Key(id));
                PasswordInput.Password = prompt.Password;
                return;
            }
            catch (CryptographicException)
            {
                failed = true; // Wrong password (or not a valid ID file): ask again.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError(ErrorCatalog.SignatureImportId, ex);
                return;
            }
        }
    }

    private void OnContinue(object sender, RoutedEventArgs e)
    {
        if (IdList.SelectedItem is not DigitalId id)
        {
            ShowError(ErrorCatalog.SignatureIdRequired);
            return;
        }

        Uri? timestampUrl = null;
        if (TimestampBox.IsChecked == true
            && (!Uri.TryCreate(TimestampUrlInput.Text.Trim(), UriKind.Absolute, out timestampUrl) || timestampUrl.Scheme is not ("http" or "https")))
        {
            ShowError(ErrorCatalog.SignatureTimestampUrl);
            return;
        }

        X509Certificate2 certificate;
        try
        {
            certificate = DigitalIdStore.Open(id, id.IsFile ? PasswordInput.Password : null);
        }
        catch (CryptographicException ex)
        {
            ShowError(id.IsFile ? ErrorCatalog.SignaturePassword : ErrorCatalog.SignatureCertificateOpen, ex);
            return;
        }

        ErrorInfo? problem = !certificate.HasPrivateKey ? ErrorCatalog.SignatureNoPrivateKey
            : certificate.NotAfter < DateTime.Now ? ErrorCatalog.SignatureExpired
            : certificate.NotBefore > DateTime.Now ? ErrorCatalog.SignatureNotYetValid
            : null;
        if (problem is not null)
        {
            certificate.Dispose();
            ShowError(problem);
            return;
        }

        var handwritten = VisibleOption.IsChecked == true ? (HandwrittenChoice.SelectedItem as HandwrittenOption)?.Signature : null;
        Options = new DigitalSignOptions(
            certificate,
            Clean(ReasonInput.Text),
            Clean(LocationInput.Text),
            VisibleOption.IsChecked == true,
            handwritten?.Image,
            timestampUrl,
            !_alreadySigned && (CertifyChoice.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag is string tag ? (PdfCertification)int.Parse(tag, System.Globalization.CultureInfo.InvariantCulture) : PdfCertification.None,
            LongTermBox.IsChecked == true);
        _settings.LongTermValidation = Options.LongTermValidation;

        _settings.LastId = Key(id);
        _settings.Reason = Options.Reason;
        _settings.Location = Options.Location;
        if (!_lockOnly)
        {
            _settings.Visible = Options.Visible; // Not when locking a hand-signed page: keep the usual choice.
        }

        _settings.HandwrittenId = handwritten?.Id;
        _settings.Timestamp = timestampUrl is not null;
        if (timestampUrl is not null)
        {
            _settings.TimestampUrl = timestampUrl.ToString();
        }

        _settings.Save();
        DialogResult = true;
    }

    /// <summary>An entry of the handwritten-signature list; the first one (no signature) has a label instead.</summary>
    public sealed record HandwrittenOption(string Label, SavedSignature? Signature);

    private static string? Clean(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void ShowError(ErrorInfo error, Exception ex, Window owner)
    {
        App.LogError(error, ex);
        new ErrorDialog(error, ex) { Owner = owner }.ShowDialog();
    }

    private void ShowError(ErrorInfo error, Exception? ex = null)
    {
        App.LogError(error, ex);
        _problemReport!.Show(error, ex);
    }

}
