using System.Windows;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.App.Views;

public partial class CreateDigitalIdDialog : Window
{
    private readonly InlineProblemReport? _problemReport;
    internal Action<string> CopyReportText { get => _problemReport!.CopyText; set => _problemReport!.CopyText = value; }

    private const int MinPasswordLength = 6;

    public CreateDigitalIdDialog()
    {
        InitializeComponent();
        _problemReport = new InlineProblemReport(ErrorText, CopyButton, CopyFeedback);
        WindowSizing.FitToWorkArea(this);
        Loaded += (_, _) => NameInput.Focus();
    }

    public string SignerName => NameInput.Text.Trim();

    public string? Email => string.IsNullOrWhiteSpace(EmailInput.Text) ? null : EmailInput.Text.Trim();

    public string? Organization => string.IsNullOrWhiteSpace(OrganizationInput.Text) ? null : OrganizationInput.Text.Trim();

    public string Password => PasswordInput.Password;

    private void OnInputChanged(object sender, RoutedEventArgs e)
    {
        _problemReport?.Clear();
        if (ErrorText is not null) ErrorText.Visibility = Visibility.Collapsed;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        var problem = SignerName.Length == 0 ? ErrorCatalog.SignatureNameRequired
            : Email is { } email && !email.Contains('@', StringComparison.Ordinal) ? ErrorCatalog.SignatureEmailInvalid
            : Password.Length < MinPasswordLength ? ErrorCatalog.SignaturePasswordTooShort
            : Password != ConfirmInput.Password ? ErrorCatalog.SignaturePasswordsMismatch
            : null;
        if (problem is not null)
        {
            _problemReport!.Show(problem, null, MinPasswordLength);
            return;
        }

        _problemReport!.Clear();
        ErrorText.Visibility = Visibility.Collapsed;
        DialogResult = true;
    }
}
