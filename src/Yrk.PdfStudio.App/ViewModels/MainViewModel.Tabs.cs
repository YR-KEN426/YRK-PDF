using System.IO;
using Yrk.PdfStudio.App.Services;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>
/// Each open file is one <see cref="MainViewModel"/> shown as a tab; the window shows the active one.
/// These members are what the tab strip and the window need from a tab.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _isActiveTab;
    private EventHandler? _onLanguageChanged;

    /// <summary>The user chose a file to open. The window selects its tab.</summary>
    public event Func<string, bool, Task>? OpenFileRequested;

    /// <summary>The window opens the selected files sequentially in tabs.</summary>
    public event Func<IReadOnlyList<string>, Task>? OpenManyInTabsRequested;

    public bool ConfirmOpenManyFiles(int count) => count <= 20 || _dialogs.Confirm(
        Loc.F("Open {0} files in tabs? This may take a while.", count));

    /// <summary>Close was chosen (Ctrl+W): the window closes this tab.</summary>
    public event EventHandler? CloseTabRequested;

    /// <summary>File name for the tab, with a dot while there are unsaved changes.</summary>
    public string TabTitle => DisplayFileName is not { } name
        ? Loc.T("New tab")
        : (IsDirty ? "• " : string.Empty) + name;

    /// <summary>The file this tab shows (the drawing for converted DWG/DXF), to avoid opening it twice.</summary>
    public string? DocumentPath => _convertedFrom ?? _document?.FilePath;

    public bool IsActiveTab
    {
        get => _isActiveTab;
        set
        {
            if (_isActiveTab != value) _textEditRequest++;
            SetProperty(ref _isActiveTab, value);
        }
    }

    /// <summary>Where this tab was scrolled to, restored when it becomes active again.</summary>
    public double ScrollOffset => _scrollOffset;

    /// <summary>
    /// Closes the document and clears edits (after <see cref="ConfirmDiscardOrSaveAsync"/>).
    /// When <paramref name="keepAlive"/> is true, keeps event subscriptions for the tab that remains as Home.
    /// </summary>
    public async Task CloseTabAsync(bool keepAlive = false)
    {
        await ReleaseDocumentAsync();
        ClearEdits();
        if (!keepAlive && _onLanguageChanged is not null)
        {
            Loc.LanguageChanged -= _onLanguageChanged;
#if !YRK_STORE
            UpdateReady -= _onUpdateReady;
#endif
        }
    }

#if !YRK_STORE
    private EventHandler? _onUpdateReady;
#endif

    private void SubscribeToLanguage()
    {
        _onLanguageChanged = (_, _) =>
        {
            RefreshReadingMarks();
            OnPropertyChanged(string.Empty); // Recompute every translated text.
            _selectedItem?.RefreshLanguage();
            foreach (var scale in MeasureScales) scale.RefreshLanguage();
        };
        Loc.LanguageChanged += _onLanguageChanged;
#if !YRK_STORE
        _onUpdateReady = (_, _) =>
        {
            OnPropertyChanged(nameof(IsUpdateReady));
            OnPropertyChanged(nameof(UpdateReadyText));
            OnPropertyChanged(nameof(ShowUpdateBanner));
            OnPropertyChanged(nameof(IsUpdateDownloading));
            OnPropertyChanged(nameof(IsUpdateStopped));
            OnPropertyChanged(nameof(UpdateDownloadPercent));
            OnPropertyChanged(nameof(UpdateBannerText));
            _retryUpdateCommand?.NotifyCanExecuteChanged();
        };
        UpdateReady += _onUpdateReady;
#endif
    }

    private Task RequestOpenFileAsync(string path, bool fromRecent = false) =>
        OpenFileRequested is { } open ? open(path, fromRecent) : OpenFileInCurrentTabAsync(path, fromRecent);

    internal void ShowSkippedOpenFiles(IReadOnlyList<string> paths)
    {
        var names = string.Join(Environment.NewLine, paths.Take(5).Select(Path.GetFileName));
        var message = Loc.F("Skipped {0} file(s) that could not be opened.", paths.Count) + "\n\n" + names;
        if (paths.Count > 5) message += "\n" + Loc.F("…and {0} more", paths.Count - 5);
        _dialogs.ShowError(ErrorCatalog.FileOpen with { Message = message });
    }

    private bool RequestCloseTab()
    {
        if (CloseTabRequested is null)
        {
            return false;
        }

        CloseTabRequested(this, EventArgs.Empty);
        return true;
    }
}
