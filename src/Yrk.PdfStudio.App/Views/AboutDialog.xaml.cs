using System.IO;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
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
        _model = model;
        VersionText.Text = Loc.F("Version {0}", model.Version);
        var legalNotesLabel = Loc.T("Legal notes and limitations");
        var legalNotesLink = new Hyperlink(new Run(legalNotesLabel)) { Focusable = true };
        AutomationProperties.SetName(legalNotesLink, legalNotesLabel);
        legalNotesLink.Click += OnOpenLegalNotes;
        LegalNotesText.Inlines.Add(legalNotesLink);
        WebsiteText.Inlines.Add(Services.Feedback.WebsiteLink(this));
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

        NoticesText.Text = Notices();
    }

    private void OnOpenLegalNotes(object sender, RoutedEventArgs e)
    {
        // TODO: Open the legal notes anchor once the guide has that chapter.
        // Help and F1 open the localized guide in a tab of the main window.
        var guide = Owner?.InputBindings.OfType<KeyBinding>()
            .FirstOrDefault(binding => binding.Key == Key.F1 && binding.Modifiers == ModifierKeys.None);
        if (guide?.Command is not { } command || !command.CanExecute(guide.CommandParameter))
            return;

        var parameter = guide.CommandParameter;
        Close();
        command.Execute(parameter);
    }

    private void ShowRestartButton() =>
        RestartButton.Visibility = !_model.UsesStoreUpdates && _model.IsUpdateReady ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// The program's own notice, the summary of open-source components, the program's license, and every
    /// license text in the licenses folder.
    /// </summary>
    private static string Notices()
    {
        var summary = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
        if (!File.Exists(summary))
            return Loc.T("THIRD-PARTY-NOTICES.md is missing from the installation.");

        var text = new StringBuilder();
        var notice = Path.Combine(AppContext.BaseDirectory, "NOTICE.txt");
        if (File.Exists(notice))
            text.Append(File.ReadAllText(notice)).Append("\n\n");
        text.Append(File.ReadAllText(summary));
        var license = Path.Combine(AppContext.BaseDirectory, "LICENSE.txt");
        if (File.Exists(license))
            text.Append(CultureInfo.CurrentCulture, $"\n\n==== {Path.GetFileNameWithoutExtension(license)} ====\n\n").Append(File.ReadAllText(license));
        var folder = Path.Combine(AppContext.BaseDirectory, "licenses");
        if (Directory.Exists(folder))
        {
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
                text.Append(CultureInfo.CurrentCulture, $"\n\n==== licenses/{name} ====\n\n").Append(File.ReadAllText(file));
            }
        }
        return text.ToString();
    }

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
