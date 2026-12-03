using System.Windows;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.App.Views;

public partial class CertifiedCopyDialog : Window
{
    private bool _ready;

    public CertifiedCopyDialog(IReadOnlyList<SavedSignature> signatures)
    {
        InitializeComponent();

        var choices = new List<SignatureOption> { new(Loc.T("No signature (sign separately)"), null) };
        choices.AddRange(signatures.Select((signature, index) =>
            new SignatureOption(Loc.F("Saved signature {0}", index + 1), signature)));
        SignatureChoice.ItemsSource = choices;
        SignatureChoice.SelectedIndex = signatures.Count > 0 ? 1 : 0;

        _ready = true;
        UpdatePreview();
        Loaded += (_, _) => PurposeInput.Focus();
    }

    public CertifiedCopyOptions? Options { get; private set; }

    private CertifiedCopyOptions CurrentOptions => new(
        PurposeInput.Text,
        DateBox.IsChecked == true,
        (SignatureChoice.SelectedItem as SignatureOption)?.Signature?.Image);

    private sealed record SignatureOption(string Label, SavedSignature? Signature);

    private void OnOptionsChanged(object sender, RoutedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        if (_ready)
        {
            Preview.Source = StampRenderer.RenderCertifiedCopy(CurrentOptions, pixelsPerPoint: 2).Image;
        }
    }

    private void OnPlace(object sender, RoutedEventArgs e)
    {
        Options = CurrentOptions;
        DialogResult = true;
    }
}
