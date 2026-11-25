using System.Diagnostics;
using System.IO;
using System.Windows;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.App.Views;

public partial class ConvertScanResultDialog : Window
{
    private readonly InlineProblemReport? _problemReport;
    internal Action<string> CopyReportText { get => _problemReport!.CopyText; set => _problemReport!.CopyText = value; }

    private readonly ConvertScanResult _result;
    internal Action<string> CopyText { get; set; } = Clipboard.SetText;
    public ConvertScanResultDialog(ConvertScanResult result)
    {
        InitializeComponent();
        _problemReport = new InlineProblemReport(ErrorText, CopyButton, CopyFeedback);
        WindowSizing.FitToWorkArea(this);
        _result = result;
        OutputWarningText.Visibility = _result.OutputFiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Text = result.Summary;
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var folder in _result.OutputFiles.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            var error = ErrorCatalog.ConvertScanOpenFolder;
            App.LogError(error, ex);
            _problemReport!.Show(error, ex);
        }
    }

    private void OnCopyText(object sender, RoutedEventArgs e)
    {
        try
        {
            CopyText(_result.AllText);
            _problemReport!.Clear();
            ErrorText.Text = string.Empty;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            var error = ErrorCatalog.ConvertScanCopyText;
            App.LogError(error, ex);
            _problemReport!.Show(error, ex);
        }
    }
}
