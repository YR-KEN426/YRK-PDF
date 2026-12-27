using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;

namespace Yrk.PdfStudio.App.Views;

public partial class AboutDialog : Window
{
    private readonly MainViewModel.AboutModel _model;

    public AboutDialog(MainViewModel.AboutModel model)
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this);
        // The tabs line up with the text below. A margin on the first tab itself would cut off its right edge.
        Tabs.ApplyTemplate();
        ((FrameworkElement)Tabs.Template.FindName("HeaderPanel", Tabs)).Margin = new Thickness(10, 0, 0, 0);
        _model = model;
        VersionText.Text = Loc.F("Version {0}", model.Version);
        var legalNotesLabel = Loc.T("Legal notes and limitations (opens the user guide)");
        var legalNotesLink = new Hyperlink(new Run(legalNotesLabel)) { Focusable = true };
        AutomationProperties.SetName(legalNotesLink, legalNotesLabel);
        legalNotesLink.Click += OnOpenLegalNotes;
        LegalNotesText.Inlines.Add(legalNotesLink);
        WebsiteText.Inlines.Add(Services.Feedback.WebsiteLink(this));
        WebVersionText.Inlines.Add(Services.Feedback.WebVersionLink(this));
        SupportEmailText.Inlines.Add(Services.Feedback.SupportEmailLink(this));
        SourceText.Text = model.UpdateSource;
        AutoCheckBox.IsChecked = model.CheckAutomatically;
        AutoCheckBox.IsEnabled = model.CanUpdate;
        CheckButton.IsEnabled = model.CanUpdate;
        if (model.UsesStoreUpdates)
        {
            AutoCheckBox.Visibility = Visibility.Collapsed;
            CheckButton.Visibility = Visibility.Collapsed;
        }
        AutoCheckBox.Checked += (_, _) => _model.CheckAutomatically = true;
        AutoCheckBox.Unchecked += (_, _) => _model.CheckAutomatically = false;
        if (model.IsUpdateReady)
        {
            ResultText.Text = model.UpdateReadyText;
        }

        ShowRestartButton();

        LicenseList.ItemsSource = LicenseFiles(AppContext.BaseDirectory);
        LicenseList.SelectedIndex = 0;
        if (model.OpenUpdates)
        {
            Tabs.SelectedItem = UpdatesTab;
        }
    }

    private async void OnOpenLegalNotes(object sender, RoutedEventArgs e)
    {
        // The user guide opens in a tab of the main window, at the chapter with the HTML id "legal".
        if (Owner is not MainWindow window)
            return;

        Close();
        await window.OpenUserGuideAsync("legal");
    }

    private void ShowRestartButton() =>
        RestartButton.Visibility = !_model.UsesStoreUpdates && _model.IsUpdateReady ? Visibility.Visible : Visibility.Collapsed;

    internal sealed record LicenseFile(string Name, string Path);

    /// <summary>
    /// The program's license and notice, the summary of open-source components, and every license text in
    /// the licenses folder, named by their place in the installation so equal file names can be told apart.
    /// </summary>
    internal static IReadOnlyList<LicenseFile> LicenseFiles(string root)
    {
        var files = new List<LicenseFile>();
        foreach (var name in new[] { "LICENSE.txt", "NOTICE.txt", "THIRD-PARTY-NOTICES.md" })
        {
            // A missing summary stays in the list: choosing it says that it is missing.
            if (name == "THIRD-PARTY-NOTICES.md" || File.Exists(Path.Combine(root, name)))
                files.Add(new(name, Path.Combine(root, name)));
        }

        var folder = Path.Combine(root, "licenses");
        if (Directory.Exists(folder))
        {
            files.AddRange(Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase)
                .Select(file => new LicenseFile(Path.GetRelativePath(root, file).Replace('\\', '/'), file)));
        }

        return files;
    }

    internal static string LicenseText(LicenseFile file)
    {
        try
        {
            return File.ReadAllText(file.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Loc.F("{0} is missing from the installation.", file.Name);
        }
    }

    private void OnLicenseSelected(object sender, SelectionChangedEventArgs e)
    {
        NoticesText.Text = LicenseList.SelectedItem is LicenseFile file ? LicenseText(file) : string.Empty;
        NoticesText.ScrollToHome();
        CopyFeedback.Text = string.Empty;
    }

    private void OnCopyLicense(object sender, RoutedEventArgs e)
    {
        try
        {
            CopyText(NoticesText.Text);
            CopyFeedback.Text = Loc.T("Copied");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            CopyFeedback.Text = Loc.T("Could not copy. Try again."); // Another program holds the clipboard.
        }

        UIElementAutomationPeer.FromElement(CopyFeedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal Action<string> CopyText { get; set; } = Clipboard.SetText;

    private async void OnCheckNow(object sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        ResultText.Text = Loc.T("Checking…");
        var checking = true;
        try
        {
            ResultText.Text = await _model.CheckNowAsync(percent => Dispatcher.BeginInvoke(() =>
            {
                if (checking && IsLoaded) ResultText.Text = Loc.F("Downloading the update… {0}%", percent);
            }));
        }
        finally
        {
            checking = false;
            CheckButton.IsEnabled = _model.CanUpdate;
            ShowRestartButton();
        }
    }

    private async void OnRestartToUpdate(object sender, RoutedEventArgs e)
    {
        Close(); // Questions about unsaved work need the main window.
        await _model.RestartToUpdateAsync();
    }
}
