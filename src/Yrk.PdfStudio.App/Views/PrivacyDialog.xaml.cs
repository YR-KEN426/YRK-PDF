using System.Diagnostics;
using System.IO;
using System.Windows;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;

namespace Yrk.PdfStudio.App.Views;

/// <summary>What the app does and does not do with the user's data, and where it keeps its own.</summary>
public partial class PrivacyDialog : Window
{
    private readonly MainViewModel.AboutModel? _about;
    private bool _ready;

    /// <summary>UI-only preview; no settings, recent files or user stores are loaded.</summary>
    public PrivacyDialog() : this(null) { }

    public PrivacyDialog(MainViewModel.AboutModel? about)
    {
        _about = about;
        InitializeComponent();
        UninstallNoteText.Text = !PackageIdentity.Current.HasIdentity
            ? Loc.T("The uninstaller asks whether to delete the app's data and keeps it by default. Open the data folder to delete files you no longer need.")
            : PackageIdentity.Current.SharesDataWithWebsiteVersion
            ? Loc.T("This copy keeps its data in the same folder as the version installed from the YRK PDF website, so uninstalling the Microsoft Store version does not delete it. Open the data folder to delete files you no longer need.")
            : Loc.T("Uninstalling the Microsoft Store version deletes the data it created, such as stamps, signatures and Digital IDs. Back up your data before you uninstall.");
        AutoUpdateBox.IsChecked = about?.CheckAutomatically ?? false;
        AutoUpdateBox.Visibility = about?.CanUpdate == true ? Visibility.Visible : Visibility.Collapsed;
        ShowRecentBox.IsChecked = about?.ShowRecentOnHome ?? true;
        var originalAuthorName = about?.CommentAuthorName ?? string.Empty;
        CommentAuthorNameBox.Text = originalAuthorName;
        if (about is not null)
        {
            Closed += (_, _) =>
            {
                if (CommentAuthorNameBox.Text != originalAuthorName)
                    about.CommentAuthorName = CommentAuthorNameBox.Text;
            };
        }
        ShowUpdateLine();
        _ready = true;
    }

    /// <summary>The update line says exactly what this copy does.</summary>
    private void ShowUpdateLine() =>
        UpdatesText.Text = _about?.UsesStoreUpdates == true
            ? Loc.T("1. Updates: updates are managed through Microsoft Store.")
            : _about?.CanUpdate != true
            ? Loc.T("1. Updates: this copy has no update address, so it never checks.")
            : _about.CheckAutomatically
                ? Loc.T("1. Updates: shortly after the app starts, it asks its download page on GitHub whether a newer version exists, over an encrypted connection. Nothing about you or your files is sent; like any website, GitHub sees your internet address.")
                : Loc.T("1. Updates: automatic checks are off. Nothing is sent unless you click \"Check for updates now\" in About.");

    private void OnAutoUpdateChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _about is null) return;
        _about.CheckAutomatically = AutoUpdateBox.IsChecked == true;
        ShowUpdateLine();
    }

    private void OnShowRecentChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _about is null) return;
        _about.ShowRecentOnHome = ShowRecentBox.IsChecked == true;
    }

    private void OnClearRecent(object sender, RoutedEventArgs e)
    {
        if (new DialogService(this).ConfirmClearRecent() is not { } choice) return;
        if (!RecentFiles.Clear(choice))
            new DialogService(this).ShowInfo(Loc.T("Some recent-file data could not be cleared. Close other programs that may be using it and try again."));
        else if (!HomeRecentTools.Clear())
            new DialogService(this).ShowInfo(Loc.T("Recently used tools could not be cleared. Close other programs that may be using the settings and try again."));
        else
            ClearRecentButton.IsEnabled = false;
    }

    private void OnReadPrivacyPolicy(object sender, RoutedEventArgs e) =>
        new PrivacyPolicyDialog { Owner = this }.ShowDialog();

    private void OnBackup(object sender, RoutedEventArgs e) => new BackupDialog { Owner = this }.ShowDialog();
    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new ImportDialog { Owner = this };
        dialog.ShowDialog();
        if (!dialog.RestartRequested) return;
        var main = Owner as MainWindow;
        Close(); // End both modal dialogs before asking about documents in the main window.
        if (main is not null) await main.RestartAfterImportAsync();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        foreach (var folder in PackageIdentity.ChooseFoldersToOpen(
            PackageIdentity.Current.GetDataFolders(), Directory.Exists, PackageIdentity.HasAnyFile))
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false });
        }
    }
}
