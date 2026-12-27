using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>Digital signatures: signing with a certificate and the Signatures panel.</summary>
public sealed partial class MainViewModel
{
    private readonly TrustedCertificateStore _trustedCertificateStore;
    private bool _trustSubscribed;
    private IAsyncRelayCommand<SignatureInfoViewModel>? _trustCertificateCommand;
    public IAsyncRelayCommand<SignatureInfoViewModel> TrustCertificateCommand => _trustCertificateCommand ??= new AsyncRelayCommand<SignatureInfoViewModel>(async signature =>
    {
        if (signature?.CanTrustCertificate != true) return;
        if (!_dialogs.ConfirmTrustCertificate(signature.Info.Certificate!)) return;
        try
        {
            _trustedCertificateStore.Add(signature.Info.Certificate!);
            await _signatureLoadTask;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        { _dialogs.ShowError(ErrorCatalog.SignatureTrust, ex); }
    });

    public IRelayCommand ShowTrustedCertificatesCommand => new RelayCommand(() => _dialogs.ShowTrustedCertificates(_trustedCertificateStore));

    private void OnTrustChanged(object? sender, EventArgs e)
    {
        if (_document is { } document) _signatureLoadTask = LoadSignaturesAsync(document);
    }

    private const double DefaultDigitalSignatureWidth = 200; // points
    private const double DefaultDigitalSignatureHeight = 56; // points

    private const string DigitalPreviewFill = "DigitalPreviewFillBrush";
    private const string DigitalPreviewStroke = "AccentBrush";

    private DigitalSignOptions? _pendingDigitalSign;
    private IReadOnlyList<SignatureInfoViewModel> _signatures = [];
    private bool _isCheckingSignatures;
    private int _signaturesGeneration;
    private Task _signatureLoadTask = Task.CompletedTask;
    private Task _signatureFirstPassTask = Task.CompletedTask;
    private IAsyncRelayCommand? _digitalSignCommand;
    private IRelayCommand<SignatureInfoViewModel>? _showCertificateCommand;
    private IAsyncRelayCommand<SignatureInfoViewModel>? _viewSignedVersionCommand;
    private IAsyncRelayCommand<SignatureInfoViewModel>? _saveVersionBeforeSigningCommand;
    private IRelayCommand<SignatureInfoViewModel>? _goToSignatureCommand;

    /// <summary>Asks the view to show the Signatures panel.</summary>
    public event EventHandler? SignaturePanelRequested;

    public IAsyncRelayCommand DigitalSignCommand => _digitalSignCommand ??= new AsyncRelayCommand(() => StartDigitalSignAsync());

    public IRelayCommand<SignatureInfoViewModel> ShowCertificateCommand => _showCertificateCommand ??= new RelayCommand<SignatureInfoViewModel>(signature =>
    {
        if (signature?.Info.Certificate is { } certificate)
        {
            _dialogs.ShowCertificate(certificate);
        }
    });

    public IAsyncRelayCommand<SignatureInfoViewModel> ViewSignedVersionCommand => _viewSignedVersionCommand ??= new AsyncRelayCommand<SignatureInfoViewModel>(
        signature => ViewSignedVersionAsync(signature,
            path => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"\"{path}\"") { UseShellExecute = false })));

    public IAsyncRelayCommand<SignatureInfoViewModel> SaveVersionBeforeSigningCommand => _saveVersionBeforeSigningCommand ??= new AsyncRelayCommand<SignatureInfoViewModel>(SaveVersionBeforeSigningAsync);

    public IRelayCommand<SignatureInfoViewModel> GoToSignatureCommand => _goToSignatureCommand ??= new RelayCommand<SignatureInfoViewModel>(signature =>
    {
        if (signature?.Info.PageIndex is { } page && page < Pages.Count)
        {
            GoToPage(page);
        }
    });

    public IRelayCommand ShowSignaturePanelCommand => new RelayCommand(() => SignaturePanelRequested?.Invoke(this, EventArgs.Empty));

    public bool IsPlacingDigitalSignature => _pendingDigitalSign is not null;

    public IReadOnlyList<SignatureInfoViewModel> Signatures
    {
        get => _signatures;
        private set
        {
            _signatures = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSignatures));
            RaiseBannerChanged();
        }
    }

    public bool HasSignatures => _signatures.Count > 0;

    public bool ShowSignatureBanner => _isCheckingSignatures || HasSignatures;

    public string SignatureBannerText => Loc.T(
        _isCheckingSignatures ? "Checking signatures…"
        : _signatures.Any(s => s.Info.Status == PdfSignatureStatus.Invalid) ? "At least one signature is invalid."
        : HasSignatures && HasDeletedSavedPages ? "This signed document has unsaved changes."
        : _signatures.Any(s => s.Info.ModifiedAfterSigning) ? "Signed, but the document was changed after signing"
        : _signatures.Any(s => s.Info.FormFilledAfterSigning) ? "Signed, but form fields were filled in after signing"
        : _signatures.Any(s => s.Info.Status == PdfSignatureStatus.Unsupported) ? "Signed, but at least one signature can't be checked."
        : _signatures.Any(s => s.Info.Status != PdfSignatureStatus.Valid) ? (_signatures.Count == 1 ? "Signed, but the signer's identity couldn't be verified." : "Signed, but at least one signer's identity couldn't be verified.")
        : _signatures.Any(s => s.Info.IsRevocationUnchecked) ? "Valid, but revocation could not be checked"
        : _signatures.Count == 1 ? "Signed and the signature is valid."
        : "Signed and all signatures are valid.");

    public SignatureInfoViewModel? BannerSample => _isCheckingSignatures ? null
        : _signatures.FirstOrDefault(s => s.Info.Status == PdfSignatureStatus.Invalid)
          ?? _signatures.FirstOrDefault(s => s.Info.ModifiedAfterSigning)
          ?? _signatures.FirstOrDefault(s => s.Info.FormFilledAfterSigning)
          ?? _signatures.FirstOrDefault(s => s.Info.Status != PdfSignatureStatus.Valid)
          ?? _signatures.FirstOrDefault(s => s.Info.IsRevocationUnchecked)
          ?? (_signatures.Count > 0 ? _signatures[0] : null);

    // --- Signing ------------------------------------------------------------------------------

    /// <param name="lockOnly">Right after placing a handwritten signature (see <see cref="SignatureDialogResult.LockWithDigitalId"/>).</param>
    private async Task StartDigitalSignAsync(bool lockOnly = false)
    {
        if (_document is null || IsBusy
            || !await EnsureAllowedAsync(Core.Pdf.Security.PdfPermissions.FillForms, "sign it")
            || _document is not { } document)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _signatureFirstPassTask;
        }
        finally
        {
            IsBusy = false;
        }

        if (!ReferenceEquals(_document, document))
        {
            return;
        }

        CommitEditsRequested?.Invoke(this, EventArgs.Empty);
        EndPlacement();
        if (HasSignatures && !_dialogs.ConfirmSignAgain(Signatures.Count, IsDirty))
        {
            return;
        }

        if (_dialogs.AskDigitalSign(SavedSignatures, lockOnly, alreadySigned: HasSignatures) is not { } options)
        {
            return;
        }

        if (!options.Visible)
        {
            await SignDigitallyAsync(options, null);
            return;
        }

        SelectItem(null);
        _pendingDigitalSign = options;
        OnPropertyChanged(nameof(IsPlacing));
        OnPropertyChanged(nameof(IsPlacingDigitalSignature));
        OnPropertyChanged(nameof(PlacementHint));
    }

    private static void UpdateDigitalPlacementPreview(Gesture gesture, NormalizedPoint point) =>
        gesture.Page.SetThemedPreview(new RectangleGeometry(ToPoints(gesture.Page, gesture.Start, point)), DigitalPreviewFill, DigitalPreviewStroke, 1);

    private async Task EndDigitalPlacementAsync(PageViewModel page, NormalizedPoint start, NormalizedPoint end, bool isClick)
    {
        if (_pendingDigitalSign is not { } options)
        {
            return;
        }

        NormalizedRect bounds;
        if (isClick)
        {
            // A click places a box of the default size centred on the point, kept inside the page.
            var width = Math.Min(1, DefaultDigitalSignatureWidth / page.WidthPoints);
            var height = Math.Min(1, DefaultDigitalSignatureHeight / page.HeightPoints);
            bounds = new NormalizedRect(
                Math.Clamp(end.X - (width / 2), 0, 1 - width),
                Math.Clamp(end.Y - (height / 2), 0, 1 - height),
                width,
                height);
        }
        else
        {
            bounds = Normalize(start, end);
            if (bounds.Width * page.WidthPoints < 20 || bounds.Height * page.HeightPoints < 10)
            {
                return; // Too small to read: keep placing.
            }
        }

        _pendingDigitalSign = null; // The options (and certificate) now belong to the signing step.
        RaisePlacementChanged();
        await SignDigitallyAsync(options, (page, bounds));
    }

    /// <summary>
    /// Saves pending edits, signs the result into a file the user picks, and opens the signed file.
    /// Nothing on disk changes unless signing succeeds.
    /// </summary>
    private async Task SignDigitallyAsync(DigitalSignOptions options, (PageViewModel Page, NormalizedRect Bounds)? placement)
    {
        using var certificate = options.Certificate;
        if (_document is not { } document || IsBusy)
        {
            return;
        }

        var (confirmed, password) = ConfirmPassword(Core.Pdf.Security.PdfPermissions.FillForms | Core.Pdf.Security.PdfPermissions.Annotate, "sign it");
        if (!confirmed)
        {
            return;
        }

        var source = GetSaveSourcePath(document);
        var targetPath = _dialogs.PickSavePdfFile(
            SignedFileName.Suggest(source, Loc.T(SignedFileName.SignedSuffix)), Path.GetDirectoryName(source), "Save the signed document");
        if (targetPath is null)
        {
            return;
        }

        var saved = await TransformToFileAsync(
            targetPath,
            options.LongTermValidation ? "Signing and getting validation data…" : options.TimestampUrl is null ? "Signing…" : "Signing and getting a timestamp…",
            async (_, input, cancellationToken) =>
            {
                var signingTime = DateTimeOffset.Now;
                PdfSignatureAppearance? appearance = null;
                if (placement is { } p)
                {
                    var image = DigitalSignatureRenderer.Render(
                        p.Bounds.Width * p.Page.WidthPoints,
                        p.Bounds.Height * p.Page.HeightPoints,
                        certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, forIssuer: false),
                        signingTime,
                        options.Reason,
                        options.Handwritten);
                    appearance = new PdfSignatureAppearance(p.Page.Index, p.Bounds, ImageConversion.ToPdfImage(image));
                }

                var request = new PdfSignRequest(
                    certificate,
                    appearance,
                    options.Reason,
                    options.Location,
                    TimestampAuthority: options.TimestampUrl is { } url ? new HttpTimestampAuthority(url) : null,
                    SigningTime: signingTime,
                    Certification: options.Certification,
                    RevocationSource: options.LongTermValidation ? new HttpRevocationSource() : null,
                    Password: password);
                return await PdfSigner.SignAsync(input, request, cancellationToken);
            });
        if (saved is not null)
        {
            StatusMessage = Loc.F("Signed and saved {0}", Path.GetFileName(saved));
        }
    }

    private void CancelDigitalPlacement()
    {
        if (_pendingDigitalSign is { } options)
        {
            _pendingDigitalSign = null;
            options.Certificate.Dispose();
            RaisePlacementChanged();
        }
    }

    private void RaisePlacementChanged()
    {
        OnPropertyChanged(nameof(IsPlacing));
        OnPropertyChanged(nameof(IsPlacingDigitalSignature));
        OnPropertyChanged(nameof(PlacementHint));
    }

    // --- Verification -------------------------------------------------------------------------

    private async Task LoadSignaturesAsync(IPdfDocument document)
    {
        if (!_trustSubscribed)
        {
            WeakEventManager<TrustedCertificateStore, EventArgs>.AddHandler(_trustedCertificateStore, nameof(TrustedCertificateStore.Changed), OnTrustChanged);
            _trustSubscribed = true;
        }
        IReadOnlyList<X509Certificate2> trusted = [];
        var firstPass = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _signatureFirstPassTask = firstPass.Task;
        var generation = ++_signaturesGeneration;
        var password = _password;
        IReadOnlyList<PdfSignatureInfo> results;
        byte[] bytes;
        try
        {
            try
            {
                Signatures = [];
                trusted = _trustedCertificateStore.LoadAll();
                // A quick pass without network access; it already tells most users what they need.
                bytes = await document.ReadSourceBytesAsync();
                results = await Task.Run(() => PdfSignatureVerifier.Verify(bytes,
                    new PdfVerifyOptions(CheckRevocation: false) { UserTrustedCertificates = trusted }, password: password));
                if (generation != _signaturesGeneration || results.Count == 0)
                {
                    return;
                }

                Signatures = results.Select(r => new SignatureInfoViewModel(r)).ToList();
            }
            finally
            {
                // Signing waits only for the offline result, and can continue even if loading failed.
                firstPass.TrySetResult();
            }

            // Then ask the certificate authorities whether any certificate was revoked.
            if (results.Any(r => r.Identity == PdfSignerIdentity.Trusted))
            {
                SetChecking(true);
                results = await Task.Run(() => PdfSignatureVerifier.Verify(bytes,
                    new PdfVerifyOptions(CheckRevocation: true) { UserTrustedCertificates = trusted }, password: password));
                if (generation == _signaturesGeneration)
                {
                    Signatures = results.Select(r => new SignatureInfoViewModel(r)).ToList();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PdfException or CryptographicException or ObjectDisposedException)
        {
            // Signatures can't be read; the document still opens.
        }
        finally
        {
            foreach (var certificate in trusted) certificate.Dispose();
            if (generation == _signaturesGeneration)
            {
                SetChecking(false);
            }
        }
    }

    private void ClearSignatures()
    {
        _signaturesGeneration++;
        _signatureLoadTask = Task.CompletedTask;
        _signatureFirstPassTask = Task.CompletedTask;
        _isCheckingSignatures = false;
        Signatures = [];
    }

    private void SetChecking(bool value)
    {
        _isCheckingSignatures = value;
        RaiseBannerChanged();
    }

    private void RaiseBannerChanged()
    {
        OnPropertyChanged(nameof(ShowSignatureBanner));
        OnPropertyChanged(nameof(SignatureBannerText));
        OnPropertyChanged(nameof(BannerSample));
    }

    /// <summary>Opens the bytes this signature covers in a second window, as they were when signed.</summary>
    internal async Task ViewSignedVersionAsync(SignatureInfoViewModel? signature, Action<string> openRevision)
    {
        if (signature is null || _document is not { } document)
        {
            return;
        }

        try
        {
            var source = await document.ReadSourceBytesAsync();
            if (document != _document) return;
            var revision = PdfSignatureVerifier.GetSignedRevision(source, signature.Info);
            // Its own folder: another tab can hold a file with the same name and signer.
            var folder = Directory.CreateDirectory(Path.Combine(PdfTemporaryFiles.Shared.GetFolder("revisions"), Guid.NewGuid().ToString("N")));
            var path = Path.Combine(folder.FullName, $"{Path.GetFileNameWithoutExtension(GetSaveSourcePath(document))} (as signed by {Sanitize(signature.Info.SignerName)}).pdf");
            await File.WriteAllBytesAsync(path, revision);
            openRevision(path);
        }
        catch (ObjectDisposedException) when (document != _document)
        {
            // The tab closed while its source was being read.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _dialogs.ShowError(ErrorCatalog.SignatureOpenRevision, ex);
        }
    }

    private async Task SaveVersionBeforeSigningAsync(SignatureInfoViewModel? signature)
    {
        if (signature is null || !signature.CanSaveVersionBeforeSigning || _document is not { } document || IsBusy)
        {
            return;
        }

        string? tempPath = null;
        string? savedPath = null;
        var password = _password;
        IsBusy = true;
        StatusMessage = "Saving…";
        try
        {
            var source = await document.ReadSourceBytesAsync();
            var result = await Task.Run(() => PdfSignatureVerifier.GetRevisionBeforeSignature(source, signature.Info, password));
            if (result.FailureReason == PdfRevisionFailureReason.NoEarlierRevision)
            {
                _dialogs.ShowError(ErrorCatalog.SignatureNoRevision);
                return;
            }

            if (result.FailureReason == PdfRevisionFailureReason.InvalidByteRange || result.Bytes is not { } bytes)
            {
                _dialogs.ShowError(ErrorCatalog.SignatureInvalidRange);
                return;
            }

            var lostSignatures = string.Join("\n", result.LostSignatures.Select(info => Loc.F("• Signed by {0}: {1}",
                string.IsNullOrWhiteSpace(info.SignerName) ? Loc.T("unknown signer") : info.SignerName,
                info.SigningTime is { } time ? DigitalSignatureRenderer.FormatTime(time.ToLocalTime()) : Loc.T("Signing time unknown"))));
            var message = Loc.F("The saved copy will lose these signatures:\n{0}", lostSignatures);
            if (result.LosesLaterEdits)
            {
                message += "\n\n" + Loc.T("Edits made after this signature will also be lost.");
            }

            message += "\n\n" + Loc.T("The original file is not changed. Copies already sent to others still carry the signature. Continue?");
            if (!_dialogs.Confirm(message))
            {
                return;
            }

            var saveSource = Path.GetFullPath(GetSaveSourcePath(document));
            var suggestedName = SignedFileName.SuggestBeforeSigning(saveSource, Loc.T(SignedFileName.BeforeSigningSuffix));
            var sourcePath = Path.GetFullPath(document.FilePath);
            string targetPath;
            while (true)
            {
                var chosenPath = _dialogs.PickSavePdfFile(suggestedName, Path.GetDirectoryName(saveSource), Loc.T("Save version before signing…"));
                if (chosenPath is null)
                {
                    return;
                }

                targetPath = Path.GetFullPath(chosenPath);
                // The path text alone misses aliases of the open file (8.3 short names, hard links).
                if (!string.Equals(targetPath, sourcePath, StringComparison.OrdinalIgnoreCase)
                    && !(File.Exists(targetPath) && FileIdentity.AreSameFile(sourcePath, targetPath)))
                {
                    break;
                }

                _dialogs.ShowError(ErrorCatalog.SignatureChooseName);
            }

            tempPath = Path.Combine(Path.GetDirectoryName(targetPath)!, $"~{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.yrk-writing");
            await PdfTemporaryFiles.WriteDurableAsync(tempPath, bytes);
            if (File.Exists(targetPath) && FileIdentity.AreSameFile(sourcePath, targetPath))
            {
                _dialogs.ShowError(ErrorCatalog.SignatureChooseName);
                return;
            }

            File.Move(tempPath, targetPath, overwrite: true);
            savedPath = targetPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PdfException)
        {
            _dialogs.ShowError(ErrorCatalog.SignatureSaveRevision, ex);
            return;
        }
        finally
        {
            if (tempPath is not null)
            {
                TryDelete(tempPath);
            }

            IsBusy = false;
            if (StatusMessage == Loc.T("Saving…"))
            {
                StatusMessage = string.Empty;
            }
        }

        if (savedPath is not null && _dialogs.AskYesNo(Loc.F("Saved {0}. Open it now?", Path.GetFileName(savedPath))))
        {
            await RequestOpenFileAsync(savedPath);
        }
    }

    private static string Sanitize(string name)
    {
        var clean = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return clean.Length > 0 ? clean : "signer";
    }

}
