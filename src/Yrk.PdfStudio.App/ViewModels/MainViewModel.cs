using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Imaging;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.App.ViewModels;

public enum ZoomMode
{
    Custom,
    FitWidth,
    FitPage,
}

public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>Gap above, between and around pages, in DIPs. Must match the page list in MainWindow.xaml.</summary>
    public const double PageGap = 12;

    private const string AppName = "YRK PDF";
    private static string FitWidthText => Loc.T("Fit width");
    private static string FitPageText => Loc.T("Fit page");
    private const double PointsToDips = 96.0 / 72.0;
    private const double MaxRenderPixels = 24_000_000;
    private const int RenderAheadPages = 1;
    private const int KeepRenderedPages = 3;

    private const double DetailMargin = 0.25; // share of the visible size rendered around it

    // Up to 6400 %: drawings need it, and the visible part is rendered sharply at any zoom (see UpdateDetail).
    private static readonly double[] ZoomSteps = [0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0, 6.4, 8.0, 10.0, 12.5, 16.0, 20.0, 25.0, 32.0, 40.0, 50.0, 64.0];

    private readonly IPdfEngine _engine;
    private readonly IDialogService _dialogs;

    private IPdfDocument? _document;
    /// <summary>The working copy the open document is read from, when it has changes the file does not have yet.</summary>
    private string? _workingCopy;

    private ObservableCollection<PageViewModel> _pages = [];
    private IReadOnlyList<BookmarkViewModel> _bookmarks = [];
    private double[] _pageTops = [];
    private double _totalHeight;
    private double _maxPageWidthPoints;
    private double _scrollOffset;
    private double _viewportWidth;
    private double _viewportHeight;
    private double? _requestedScrollOffset;
    private ViewState? _pendingRestore;
    private int? _navigationTarget;
    private double _zoom = 1.0;
    private ZoomMode _zoomMode = ZoomMode.FitWidth;
    private int _currentPageIndex;
    private bool _isSidebarOpen = true;
    private readonly string? _settingsPath;
    private double _dpiScale = 1.0;

    private string _searchText = string.Empty;
    private bool _matchCase;
    private string _searchStatus = string.Empty;
    private CancellationTokenSource? _searchCancellation;
    private string? _activeQuery;
    private PdfSearchOptions _activeOptions;
    private bool _isSearchRunning;
    private readonly List<SearchHit> _hits = [];
    private SearchHit? _currentHit;

    public MainViewModel(IPdfEngine engine, IDialogService dialogs, ISignatureStore signatureStore)
        : this(engine, dialogs, signatureStore, TrustedCertificateStore.Default)
    {
    }

    internal MainViewModel(IPdfEngine engine, IDialogService dialogs, ISignatureStore signatureStore,
        TrustedCertificateStore trustedCertificateStore)
        : this(engine, dialogs, signatureStore, trustedCertificateStore, null)
    {
    }

    // The explicit settings path is for tests; the four-argument form above is kept for reflection-based callers.
    internal MainViewModel(IPdfEngine engine, IDialogService dialogs, ISignatureStore signatureStore,
        TrustedCertificateStore trustedCertificateStore, string? settingsPath)
    {
        _settingsPath = settingsPath;
        RestoreSidebarPreference();
        _trustedCertificateStore = trustedCertificateStore;
        _engine = engine;
        lock (ReadingDataTabs)
        {
            ReadingDataTabs.RemoveAll(reference => !reference.TryGetTarget(out _));
            ReadingDataTabs.Add(new(this));
        }
        _dialogs = dialogs;
        SubscribeToLanguage();
        _signatureStore = signatureStore;

        OpenCommand = new AsyncRelayCommand(OpenWithDialogAsync);
        CloseCommand = new AsyncRelayCommand(CloseWithPromptAsync);
        ZoomInCommand = new RelayCommand(() => ZoomBy(1));
        ZoomOutCommand = new RelayCommand(() => ZoomBy(-1));
        ActualSizeCommand = new RelayCommand(() => SetZoom(1.0));
        FitWidthCommand = new RelayCommand(() => ZoomMode = ZoomMode.FitWidth);
        FitPageCommand = new RelayCommand(() => ZoomMode = ZoomMode.FitPage);
        NextPageCommand = new RelayCommand(() => GoToPage(CurrentPageIndex + 1));
        PreviousPageCommand = new RelayCommand(() => GoToPage(CurrentPageIndex - 1));
        FirstPageCommand = new RelayCommand(() => GoToPage(0));
        LastPageCommand = new RelayCommand(() => GoToPage(Pages.Count - 1));
        FindNextCommand = new RelayCommand(() => Find(forward: true));
        FindPreviousCommand = new RelayCommand(() => Find(forward: false));
        ToggleSidebarCommand = new RelayCommand(() =>
        {
            IsSidebarOpen = !IsSidebarOpen;
            AppSettings.Update(settings => settings.IsSidebarOpen = IsSidebarOpen, _settingsPath);
        });
        InitializeEditing();
    }

    /// <summary>Asks the view to scroll the page list to a vertical offset (DIPs).</summary>
    public event EventHandler<double>? ScrollRequested;

    public IAsyncRelayCommand OpenCommand { get; }

    public IAsyncRelayCommand CloseCommand { get; }

    public IRelayCommand ZoomInCommand { get; }

    public IRelayCommand ZoomOutCommand { get; }

    public IRelayCommand ActualSizeCommand { get; }

    public IRelayCommand FitWidthCommand { get; }

    public IRelayCommand FitPageCommand { get; }

    public IRelayCommand NextPageCommand { get; }

    public IRelayCommand PreviousPageCommand { get; }

    public IRelayCommand FirstPageCommand { get; }

    public IRelayCommand LastPageCommand { get; }

    public IRelayCommand FindNextCommand { get; }

    public IRelayCommand FindPreviousCommand { get; }

    public IRelayCommand ToggleSidebarCommand { get; }

    public bool HasDocument => _document is not null;

    public bool ShowsDocument => HasDocument || IsReopeningDocument;

    private string? _reopeningFileName;
    private int _documentReopenDepth;
    /// <summary>Keeps Home hidden while the current document is released and replaced.</summary>
    public bool IsReopeningDocument => _documentReopenDepth > 0;

    private void BeginDocumentReopen()
    {
        if (_documentReopenDepth++ == 0) RaiseReopeningPropertiesChanged();
    }

    private void EndDocumentReopen()
    {
        if (--_documentReopenDepth != 0) return;
        if (_document is null) ClearDocumentView();
        _reopeningFileName = null;
        RaiseReopeningPropertiesChanged();
    }

    private void RaiseReopeningPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsReopeningDocument));
        OnPropertyChanged(nameof(ShowsDocument));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(TabTitle));
    }

    private string? DisplayFileName => _document is not null
        ? Path.GetFileName(_convertedFrom ?? _document.FilePath)
        : IsReopeningDocument ? _reopeningFileName : null;

    public string WindowTitle => DisplayFileName is { } name
        ? $"{(IsDirty ? "• " : string.Empty)}{name} - {AppName}"
        : AppName;

    public ObservableCollection<PageViewModel> Pages
    {
        get => _pages;
        private set
        {
            if (SetProperty(ref _pages, value))
            {
                ClearSnapshot();
                if (!_keepRedactionMarks && !_keepVersions) ForgetReference(); // An edit of text or a picture reopens the same pages.
                if (!_keepRedactionMarks) ClearRedactionMarks(); // Marks and text edits belong to the old pages (page tools move the marks instead).
                ClearNewFields();
                ClearTextEdits();
                ClearMeasurementsOnPagesChange();
            }
        }
    }

    public IReadOnlyList<BookmarkViewModel> Bookmarks
    {
        get => _bookmarks;
        private set
        {
            if (SetProperty(ref _bookmarks, value))
            {
                OnPropertyChanged(nameof(HasBookmarks));
            }
        }
    }

    public bool HasBookmarks => _bookmarks.Count > 0;

    public bool IsSidebarOpen
    {
        get => _isSidebarOpen;
        set => SetProperty(ref _isSidebarOpen, value);
    }

    internal void RestoreSidebarPreference() => IsSidebarOpen = AppSettings.Load(_settingsPath).IsSidebarOpen;

    public int CurrentPageIndex => _currentPageIndex;

    /// <summary>The 1-based page number shown in (and typed into) the toolbar.</summary>
    public string PageInput
    {
        get => HasDocument ? (_currentPageIndex + 1).ToString(CultureInfo.CurrentCulture) : string.Empty;
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number))
            {
                GoToPage(number - 1);
            }

            OnPropertyChanged();
        }
    }

    public string PageCountText => HasDocument ? $"/ {Pages.Count}" : string.Empty;

    public double Zoom => _zoom;

    public ZoomMode ZoomMode
    {
        get => _zoomMode;
        set
        {
            _zoomMode = value;
            OnPropertyChanged();
            if (value != ZoomMode.Custom)
            {
                ApplyZoom(ComputeFitZoom(value), keepAnchor: true);
            }

            OnPropertyChanged(nameof(ZoomText));
        }
    }

    public static IReadOnlyList<string> ZoomPresets =>
        [FitWidthText, FitPageText, "50%", "75%", "100%", "125%", "150%", "200%", "300%", "400%"];

    public string ZoomText
    {
        get => _zoomMode switch
        {
            ZoomMode.FitWidth => FitWidthText,
            ZoomMode.FitPage => FitPageText,
            _ => $"{Math.Round(_zoom * 100)}%",
        };
        set
        {
            var text = (value ?? string.Empty).Trim();
            if (text.Equals(FitWidthText, StringComparison.OrdinalIgnoreCase))
            {
                ZoomMode = ZoomMode.FitWidth;
            }
            else if (text.Equals(FitPageText, StringComparison.OrdinalIgnoreCase))
            {
                ZoomMode = ZoomMode.FitPage;
            }
            else if (double.TryParse(text.TrimEnd('%'), NumberStyles.Float, CultureInfo.CurrentCulture, out var percent) && percent > 0)
            {
                SetZoom(percent / 100);
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Physical pixels per DIP of the monitor showing the window.</summary>
    public double DpiScale
    {
        get => _dpiScale;
        set
        {
            if (SetProperty(ref _dpiScale, Math.Max(0.5, value)))
            {
                UpdateVisiblePages();
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ClearSearch();
            }
        }
    }

    public bool MatchCase
    {
        get => _matchCase;
        set
        {
            if (SetProperty(ref _matchCase, value))
            {
                ClearSearch();
            }
        }
    }

    public string SearchStatus
    {
        get => _searchStatus;
        private set => SetProperty(ref _searchStatus, Loc.T(value));
    }

    public Task OpenFileAsync(string path) => OpenFileInCurrentTabAsync(path);

    internal async Task<bool> OpenFileInCurrentTabAsync(string path, bool fromRecent = false, bool reportError = true)
    {
        if (fromRecent && !File.Exists(path))
        {
            RecentFiles.Remove(path);
            _dialogs.ShowError(ErrorCatalog.FileMissing);
            return false;
        }

        if (!await ConfirmDiscardOrSaveAsync()) return false;
        StatusMessage = string.Empty;
        var opened = IsDrawing(path)
            ? await OpenDrawingAsync(path, reportError)
            : await OpenDocumentAsync(path, password: null, restore: null, keepEdits: false, reportError: reportError);
        if (opened)
        {
            _suppressReadingPosition = false;
            RecentFiles.Add(path);
        }
        return opened;
    }

    private IAsyncRelayCommand<string>? _openRecentCommand;

    /// <summary>Opens a file from the recent list (in a new tab when this one shows a document).</summary>
    public IAsyncRelayCommand<string> OpenRecentCommand => _openRecentCommand ??= new AsyncRelayCommand<string>(async path =>
    {
        if (string.IsNullOrEmpty(path) || IsBusy)
        {
            return;
        }

        await RequestOpenFileAsync(path, fromRecent: true);
    });

    private IRelayCommand? _clearRecentCommand;

    public IRelayCommand ClearRecentCommand => _clearRecentCommand ??= new RelayCommand(() =>
    {
        if (_dialogs.ConfirmClearRecent() is not { } choice) return;
        if (!RecentFiles.Clear(choice))
            _dialogs.ShowInfo(Loc.T("Some recent-file data could not be cleared. Close other programs that may be using it and try again."));
    });

    /// <summary>
    /// Opens <paramref name="path"/> and replaces the current document. With <paramref name="keepEdits"/>
    /// the unsaved overlays and field values are re-attached (used when reloading the same file).
    /// </summary>
    /// <param name="copyPath">A working copy of <paramref name="path"/> to read instead (see <see cref="ApplyNewFieldsAsync"/>).</param>
    private Task<bool> OpenDocumentAsync(string path, string? password, ViewState? restore, bool keepEdits, string? copyPath = null, byte[]? copyBytes = null, bool reportError = true) =>
        ReplaceDocumentAsync(path, password, restore, keepEdits, copyPath, copyBytes, reportError);

    private async Task<bool> ReplaceDocumentAsync(string path, string? password, ViewState? restore, bool keepEdits,
        string? copyPath, byte[]? copyBytes, bool reportError, IPdfDocument? fieldsSource = null)
    {
        if (fieldsSource is not null && !ReferenceEquals(_document, fieldsSource)) return false;

        var reopening = HasDocument || IsReopeningDocument;
        try
        {
            if (reopening) BeginDocumentReopen();
            return await OpenDocumentCoreAsync(path, password, restore, keepEdits, copyPath, copyBytes, reportError, fieldsSource);
        }
        finally
        {
            if (reopening) EndDocumentReopen();
        }
    }

    private async Task<bool> OpenDocumentCoreAsync(string path, string? password, ViewState? restore, bool keepEdits,
        string? copyPath, byte[]? copyBytes, bool reportError, IPdfDocument? fieldsSource)
    {
        while (true)
        {
            try
            {
                // A working copy still represents the originally opened disk version.
                var fingerprint = (copyPath is not null || copyBytes is not null) && IsDocumentPath(path)
                    ? _diskFingerprint : DiskFingerprint.Read(path);
                var document = copyBytes is not null ? await _engine.OpenBytesAsync(copyBytes, path, password)
                    : copyPath is null ? await _engine.OpenAsync(path, password) : await _engine.OpenCopyAsync(path, copyPath, password);
                if (fieldsSource is not null && !ReferenceEquals(_document, fieldsSource))
                {
                    await document.DisposeAsync();
                    return false;
                }

                var oldPages = Pages;
                var outerKeepMarks = _keepRedactionMarks;
                var keepMarks = fieldsSource is not null || outerKeepMarks; // Form steps and Undo/Redo of them keep the marks.
                if (copyPath == _workingCopy)
                {
                    _workingCopy = null; // Read again by the new document: releasing the old one must not delete it.
                }

                await ReleaseDocumentAsync();
                // The old document may have been released while another file was opened in this tab.
                if (fieldsSource is not null && (_document is not null || !ReferenceEquals(Pages, oldPages)))
                {
                    await document.DisposeAsync();
                    return false;
                }

                _workingCopy = copyPath;
                if (!keepEdits)
                {
                    ClearEdits();
                }

                _password = password;
                if (restore is null)
                {
                    RestoreSidebarPreference();
                    var page = ReadingPositions.GetPageIndex(path);
                    if (page > 0 && page < document.PageSizes.Count)
                    {
                        restore = new ViewState(ZoomMode.FitWidth, 0, 0, page, page, 0);
                    }
                }
                _diskFingerprint = fingerprint;
                // An owner unlock reopens the same pages. Keep marks and their undo steps until the output is confirmed.
                _keepRedactionMarks = keepMarks;
                try
                {
                    LoadDocument(document, restore, keepPages: keepEdits && (HasRedactionMarks || _parkedRedactionMarks.Count > 0));
                }
                finally
                {
                    _keepRedactionMarks = outerKeepMarks;
                }

                // The same marks (not copies: undo steps hold them) follow their pages by page identity.
                if (keepMarks && ReferenceEquals(_document, document))
                {
                    RemapRedactionMarks();
                }
                else
                {
                    RemapReference(); // The point, if the page list above kept it.
                }

                if (copyBytes is not null)
                {
                    _documentModified = true;
                    OnEditsChanged();
                }
                return true;
            }
            catch (PdfPasswordRequiredException ex)
            {
                password = _dialogs.PromptPassword(Path.GetFileName(path), ex.PasswordWasWrong);
                if (password is null)
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ReportOpenError(Path.GetExtension(path).Equals(".ai", StringComparison.OrdinalIgnoreCase)
                    ? ErrorCatalog.FileOpenIllustrator : ErrorCatalog.FileOpen, path, ex, reportError);
                return false;
            }
        }
    }

    private void ReportOpenError(ErrorInfo error, string path, Exception ex, bool reportError = true)
    {
        if (reportError) _dialogs.ShowError(error, ex, Path.GetFileName(path));
        else App.LogError(error, ex);
    }

    /// <summary>Called by the view whenever the page list scrolls or resizes.</summary>
    public void UpdateViewport(double offset, double width, double height)
    {
        var moved = Math.Abs(offset - _scrollOffset) > 0.5;
        var resized = Math.Abs(width - _viewportWidth) > 0.5 || Math.Abs(height - _viewportHeight) > 0.5;
        // Offset changes also come from zoom, layout, restore and ScrollViewer clamping.
        // Only explicit user navigation resumes reading history.
        _scrollOffset = offset;
        _viewportWidth = width;
        _viewportHeight = height;
        if (_pendingRestore is not null && _requestedScrollOffset is double requested && Math.Abs(requested - offset) < 1.5)
        {
            _pendingRestore = null; // The reopened document is back where it was.
        }

        if (resized && _document is not null && _zoomMode != ZoomMode.Custom)
        {
            var fit = ComputeFitZoom(_zoomMode);
            if (Math.Abs(fit - _zoom) > 0.0005)
            {
                if (_pendingRestore is { } restore)
                {
                    // The offset on screen is still the old one: go to the remembered place at the new size instead.
                    ApplyZoom(fit, keepAnchor: false);
                    RequestScroll(RestoredOffset(restore));
                    return;
                }

                ApplyZoom(fit, keepAnchor: true);
                return;
            }
        }

        UpdateVisiblePages(moved);
    }

    /// <summary>Goes to a named destination of the open file; stays where it is when the file has no such name.</summary>
    public async Task GoToNamedDestinationAsync(string name)
    {
        if (_document is { } document && await document.GetNamedDestinationPageAsync(name) is { } page && document == _document)
            GoToPage(page);
    }

    public void GoToPage(int index)
    {
        // A list of pages can select its first page while the new pages are being set, before they have a position.
        if (_document is null || Pages.Count == 0 || _pageTops.Length != Pages.Count)
        {
            return;
        }

        OnUserNavigation();
        index = Math.Clamp(index, 0, Pages.Count - 1);
        SetCurrentPage(index);
        RequestScroll(_pageTops[index] - PageGap, navigationTarget: index);
    }

    /// <summary>Called by the view for user scrolling, never for layout or requested offsets.</summary>
    public void OnUserNavigation()
    {
        if (_document is not null && !IsBusy && !IsReopeningDocument) _suppressReadingPosition = false;
    }

    public void NavigateTo(BookmarkViewModel? bookmark)
    {
        if (bookmark?.PageIndex is int pageIndex)
        {
            GoToPage(pageIndex);
        }
    }

    public void ZoomBy(int direction)
    {
        if (_document is null)
        {
            return;
        }

        var next = direction > 0
            ? ZoomSteps.FirstOrDefault(step => step > _zoom + 0.001, ZoomSteps[^1])
            : ZoomSteps.LastOrDefault(step => step < _zoom - 0.001, ZoomSteps[0]);
        SetZoom(next);
    }

    /// <summary>Called by the view when a thumbnail scrolls into view.</summary>
    public void RequestThumbnail(PageViewModel page)
    {
        if (_document is null || !Pages.Contains(page) || page.Thumbnail is not null || page.PendingThumbnail is not null)
        {
            return;
        }

        _ = LoadThumbnailAsync(_document, page);
    }

    /// <summary>Called by the view when a thumbnail scrolls out of view.</summary>
    public void ReleaseThumbnail(PageViewModel page)
    {
        page.PendingThumbnail?.Cancel();
        page.PendingThumbnail = null;
        if (!IsReopeningDocument) page.Thumbnail = null;
    }

    internal void ReleaseThumbnailsOutsideRange(int firstIndex, int lastIndex)
    {
        const int margin = 20;
        if (IsReopeningDocument || firstIndex < 0 || lastIndex < firstIndex) return;
        foreach (var page in Pages)
            if ((page.Thumbnail is not null || page.PendingThumbnail is not null)
                && (page.Index < firstIndex - margin || page.Index > lastIndex + margin))
                ReleaseThumbnail(page);
    }

    private async Task OpenWithDialogAsync()
    {
        var paths = _dialogs.PickPdfFiles();
        if (paths.Count == 1)
        {
            await RequestOpenFileAsync(paths[0]);
        }
        else if (paths.Count > 1 && OpenManyInTabsRequested is { } openMany)
        {
            await openMany(paths);
        }
    }

    private void LoadDocument(IPdfDocument document, ViewState? restore, bool keepPages = false)
    {
        _document = document;
        if (!_keepVersions) _recoveredRemoval = RecoveryStore.NeedsIllustratorRemoval(document.FilePath);
        if (!_keepVersions) _focusNewField = null; // Another file can have a field with the same name.
        if (!keepPages)
        {
            var pages = document.PageSizes.Select((size, index) => new PageViewModel(index, size)).ToList();
            _maxPageWidthPoints = pages.Count == 0 ? 0 : pages.Max(page => page.WidthPoints);
            foreach (var item in _placedItems.Where(item => item.PageIndex < pages.Count))
            {
                pages[item.PageIndex].Items.Add(item);
            }

            Pages = new ObservableCollection<PageViewModel>(pages);
        }

        RefreshReadingMarks();
        Bookmarks = []; // The replacement is ready; do not keep its predecessor's outline if loading fails.
        _currentPageIndex = restore is null ? 0 : Math.Clamp(restore.PageIndex, 0, Math.Max(0, Pages.Count - 1));
        _zoomMode = restore?.ZoomMode ?? ZoomMode.FitWidth;
        ApplyZoom(_zoomMode == ZoomMode.Custom ? restore!.Zoom : ComputeFitZoom(_zoomMode), keepAnchor: false);
        if (restore is null)
        {
            RequestScroll(0, navigationTarget: 0);
        }
        else
        {
            _pendingRestore = restore;
            RequestScroll(RestoredOffset(restore));
        }

        RaiseDocumentPropertiesChanged();
        _ = LoadBookmarksAsync(document);
        _ = LoadCommentsAsync(document);
        _signatureLoadTask = LoadSignaturesAsync(document);
        _ = LoadLayersAsync(document);
    }

    private async Task CloseWithPromptAsync()
    {
        if (RequestCloseTab())
        {
            return; // The window closes the whole tab (and asks to save).
        }

        if (await ConfirmDiscardOrSaveAsync())
        {
            await ReleaseDocumentAsync();
            ClearEdits();
        }
    }

    /// <summary>Closes the native document and clears the view; unsaved edits are kept.</summary>
    private async Task ReleaseDocumentAsync()
    {
        if (_document is not { } document)
        {
            return;
        }

        if (IsReopeningDocument) _reopeningFileName = DisplayFileName;
        var compactAfterClose = !IsReopeningDocument && Pages.Count > 50;
        SaveReadingPosition();
        ClearSearch();
        CancelPageGesture();
        ClearSnapshot();
        CancelDigitalPlacement();
        ClearSignatures();
        ClearLayers();
        ClearTextSelection();
        SelectedComment = null;
        _commentsGeneration++;
        Comments.Clear();
        OnPropertyChanged(nameof(HasComments));
        foreach (var page in Pages)
        {
            page.CancelPendingRender();
            page.CancelPendingDetail();
            page.PendingThumbnail?.Cancel();
            page.PendingThumbnail = null;
            if (compactAfterClose)
            {
                page.ReleaseImage();
                page.Thumbnail = null;
            }
        }

        _document = null;
        _diskFingerprint = null;
        _convertedFrom = null;
        if (!IsReopeningDocument) ClearDocumentView();
        RaiseDocumentPropertiesChanged();

        await document.DisposeAsync();
        if (_workingCopy is { } copy)
        {
            _workingCopy = null;
            TryDelete(copy); // Only read while its document was open.
        }

        ClearVersions(); // Kept when the document is only reopened for a step (see ApplyNowAsync).
        if (compactAfterClose)
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
    }

    private void ClearDocumentView()
    {
        Pages = [];
        ReadingMarks = [];
        Bookmarks = [];
        _pageTops = [];
        _totalHeight = 0;
        _currentPageIndex = 0;
        _navigationTarget = null;
        _requestedScrollOffset = null;
        _pendingRestore = null;
        RaiseDocumentPropertiesChanged();
    }

    internal void SaveReadingPosition()
    {
        if (!_suppressReadingPosition && _document is not null && Pages.Count > 0)
            ReadingPositions.Save(_document.FilePath, _currentPageIndex);
    }

    private void RaiseDocumentPropertiesChanged()
    {
        _readingMarkCommand?.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasDocument));
        OnPropertyChanged(nameof(ShowsDocument));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(TabTitle));
        OnPropertyChanged(nameof(PageCountText));
        OnPropertyChanged(nameof(CurrentPageIndex));
        OnPropertyChanged(nameof(PageInput));
        OnPropertyChanged(nameof(ZoomMode));
        OnPropertyChanged(nameof(ZoomText));
    }

    private async Task LoadBookmarksAsync(IPdfDocument document)
    {
        try
        {
            var bookmarks = await document.GetBookmarksAsync();
            if (document == _document)
            {
                Bookmarks = bookmarks.Select(BookmarkViewModel.From).ToList();
            }
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException)
        {
            // A broken outline should never block reading the document.
        }
    }

    // --- Zoom and layout -------------------------------------------------------------------

    private void SetZoom(double zoom)
    {
        _zoomMode = ZoomMode.Custom;
        OnPropertyChanged(nameof(ZoomMode));
        ApplyZoom(zoom, keepAnchor: true);
    }

    private void ApplyZoom(double zoom, bool keepAnchor)
    {
        zoom = Math.Clamp(zoom, ZoomSteps[0], ZoomSteps[^1]);

        // Keep the point at the center of the viewport in place while the pages resize.
        var anchorPage = -1;
        var anchorFraction = 0.0;
        if (keepAnchor && _pageTops.Length > 0)
        {
            var center = _scrollOffset + (_viewportHeight / 2);
            anchorPage = PageIndexAt(center);
            anchorFraction = (center - _pageTops[anchorPage]) / Math.Max(1, Pages[anchorPage].DisplayHeight);
        }

        _zoom = zoom;
        foreach (var page in Pages)
        {
            page.SetDisplaySize(page.WidthPoints * PointsToDips * zoom, page.HeightPoints * PointsToDips * zoom);
        }

        RecomputeLayout();
        OnPropertyChanged(nameof(Zoom));
        OnPropertyChanged(nameof(OverlayUnit));
        OnPropertyChanged(nameof(MeasureStroke));
        OnPropertyChanged(nameof(ZoomText));

        if (anchorPage >= 0)
        {
            var anchor = Pages[anchorPage];
            RequestScroll(_pageTops[anchorPage] + (anchorFraction * anchor.DisplayHeight) - (_viewportHeight / 2));
        }
    }

    private double ComputeFitZoom(ZoomMode mode)
    {
        if (Pages.Count == 0 || _viewportWidth <= 0 || _viewportHeight <= 0)
        {
            return _zoom;
        }

        var availableWidth = Math.Max(50, _viewportWidth - (2 * PageGap));
        var availableHeight = Math.Max(50, _viewportHeight - (2 * PageGap));
        if (mode == ZoomMode.FitPage)
        {
            var page = Pages[Math.Clamp(_currentPageIndex, 0, Pages.Count - 1)];
            return Math.Min(
                availableWidth / (page.WidthPoints * PointsToDips),
                availableHeight / (page.HeightPoints * PointsToDips));
        }

        return availableWidth / (_maxPageWidthPoints * PointsToDips);
    }

    private void RecomputeLayout()
    {
        _pageTops = new double[Pages.Count];
        var top = PageGap;
        for (var i = 0; i < Pages.Count; i++)
        {
            _pageTops[i] = top;
            top += Pages[i].DisplayHeight + PageGap;
        }

        _totalHeight = top;
    }

    /// <summary>The page whose slot (page plus the gap below it) contains the given offset.</summary>
    private int PageIndexAt(double offset)
    {
        var index = Array.BinarySearch(_pageTops, offset);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return Math.Clamp(index, 0, _pageTops.Length - 1);
    }

    /// <summary>The offset of the place on a page that <paramref name="restore"/> remembers, at the current size.</summary>
    private double RestoredOffset(ViewState restore) =>
        restore.TopPage < Pages.Count
            ? _pageTops[restore.TopPage] + (restore.TopFraction * Pages[restore.TopPage].DisplayHeight)
            : restore.ScrollOffset;

    private void RequestScroll(double offset, int? navigationTarget = null)
    {
        offset = Math.Max(0, offset);
        _requestedScrollOffset = offset;
        _navigationTarget = navigationTarget;
        ScrollRequested?.Invoke(this, offset);
    }

    private void SetCurrentPage(int index)
    {
        if (_currentPageIndex == index)
        {
            return;
        }

        _currentPageIndex = index;
        OnPropertyChanged(nameof(CurrentPageIndex));
        OnPropertyChanged(nameof(PageInput));
    }

    private void UpdateVisiblePages(bool moved = false)
    {
        if (_document is null || _pageTops.Length == 0)
        {
            return;
        }

        UpdateCurrentPage(moved);

        var first = PageIndexAt(_scrollOffset);
        var last = PageIndexAt(_scrollOffset + _viewportHeight);
        for (var i = 0; i < Pages.Count; i++)
        {
            if (i >= first - RenderAheadPages && i <= last + RenderAheadPages)
            {
                RequestRender(Pages[i]);
                RequestFormFields(Pages[i]);
            }
            else if (i < first - KeepRenderedPages || i > last + KeepRenderedPages)
            {
                Pages[i].ReleaseImage();
            }
        }
    }

    private void UpdateCurrentPage(bool moved)
    {
        // After an explicit jump (page box, bookmark, search) show the requested page, even when
        // a short last page cannot scroll to the top, until the user scrolls somewhere else.
        if (_navigationTarget is int target)
        {
            var arrived = _requestedScrollOffset is double requested && Math.Abs(requested - _scrollOffset) < 1.5;
            if (arrived || !moved)
            {
                SetCurrentPage(target);
                return;
            }

            _navigationTarget = null;
        }

        var atEnd = _scrollOffset > 0 && _scrollOffset + _viewportHeight >= _totalHeight - 1;
        SetCurrentPage(atEnd ? Pages.Count - 1 : PageIndexAt(_scrollOffset + (PageGap * 2)));
    }

    // --- Rendering -------------------------------------------------------------------------

    private void RequestRender(PageViewModel page)
    {
        if (_document is null || !Pages.Contains(page)) return;
        var (pixelWidth, pixelHeight) = GetRenderSize(page.DisplayWidth, page.DisplayHeight);
        if ((page.Image is not null && page.RenderedPixelWidth == pixelWidth) || page.PendingPixelWidth == pixelWidth)
        {
            return;
        }

        page.CancelPendingRender();
        _ = RenderPageAsync(_document!, page, pixelWidth, pixelHeight);
    }

    private (int Width, int Height) GetRenderSize(double displayWidth, double displayHeight)
    {
        var width = Math.Ceiling(displayWidth * _dpiScale);
        var height = Math.Ceiling(displayHeight * _dpiScale);

        // The whole page is capped at very high zoom; UpdateDetail renders the visible part sharply.
        var pixels = width * height;
        if (pixels > MaxRenderPixels)
        {
            var factor = Math.Sqrt(MaxRenderPixels / pixels);
            width = Math.Floor(width * factor);
            height = Math.Floor(height * factor);
        }

        return ((int)Math.Max(1, width), (int)Math.Max(1, height));
    }

    /// <summary>
    /// Called by the view (after scrolling or zooming settles) with the part of a page that is on screen,
    /// in page DIPs. When the page is too large to render whole at full resolution, that part is rendered
    /// sharply on its own and shown over the (capped) page image.
    /// </summary>
    public void UpdateDetail(PageViewModel page, Rect visible)
    {
        if (_document is not { } document || !Pages.Contains(page) || visible.IsEmpty || visible.Width < 1 || visible.Height < 1)
        {
            return;
        }

        var fullWidth = Math.Ceiling(page.DisplayWidth * _dpiScale);
        var fullHeight = Math.Ceiling(page.DisplayHeight * _dpiScale);
        if (fullWidth * fullHeight <= MaxRenderPixels || fullWidth > int.MaxValue / 2 || fullHeight > int.MaxValue / 2)
        {
            page.ClearDetail();
            return;
        }

        if (page.DetailCovers(visible))
        {
            return;
        }

        // A margin around the visible part, so small scrolls need no new render.
        var margin = Math.Max(visible.Width, visible.Height) * DetailMargin;
        var area = Rect.Intersect(new Rect(visible.X - margin, visible.Y - margin, visible.Width + (2 * margin), visible.Height + (2 * margin)), new Rect(0, 0, page.DisplayWidth, page.DisplayHeight));
        var region = new PdfPixelRegion(
            (int)Math.Floor(area.X * _dpiScale),
            (int)Math.Floor(area.Y * _dpiScale),
            Math.Max(1, (int)Math.Ceiling(area.Width * _dpiScale)),
            Math.Max(1, (int)Math.Ceiling(area.Height * _dpiScale)));
        _ = RenderDetailAsync(document, page, (int)fullWidth, (int)fullHeight, region);
    }

    private async Task RenderDetailAsync(IPdfDocument document, PageViewModel page, int fullWidth, int fullHeight, PdfPixelRegion region)
    {
        var cancellation = page.BeginDetail();
        try
        {
            var bitmap = await document.RenderPageRegionAsync(page.Index, fullWidth, fullHeight, region, PdfWorkPriority.Interactive, cancellation.Token);
            if (!cancellation.IsCancellationRequested && document == _document && Math.Abs(Math.Ceiling(page.DisplayWidth * _dpiScale) - fullWidth) < 1)
            {
                page.SetDetail(
                    BitmapFactory.Create(bitmap),
                    new Rect(region.X / _dpiScale, region.Y / _dpiScale, region.Width / _dpiScale, region.Height / _dpiScale));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or PdfException)
        {
            // Scrolled or zoomed away, or the document closed; the capped page image stays.
        }
    }

    private async Task RenderPageAsync(IPdfDocument document, PageViewModel page, int pixelWidth, int pixelHeight)
    {
        using var cancellation = new CancellationTokenSource();
        page.BeginRender(cancellation, pixelWidth);
        try
        {
            var bitmap = await document.RenderPageAsync(page.Index, pixelWidth, pixelHeight, PdfWorkPriority.Interactive, cancellation.Token);
            if (!cancellation.IsCancellationRequested && document == _document)
            {
                page.SetImage(BitmapFactory.Create(bitmap), pixelWidth);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or PdfException)
        {
            // Cancelled because the page scrolled away, the zoom changed or the document closed;
            // a page that fails to render stays blank instead of interrupting reading.
        }
        finally
        {
            page.EndRender(cancellation);
        }
    }

    private async Task LoadThumbnailAsync(IPdfDocument document, PageViewModel page)
    {
        var cancellation = new CancellationTokenSource();
        page.PendingThumbnail = cancellation;
        try
        {
            var (pixelWidth, pixelHeight) = GetRenderSize(page.ThumbnailWidth, page.ThumbnailHeight);
            var bitmap = await document.RenderPageAsync(page.Index, pixelWidth, pixelHeight, PdfWorkPriority.Background, cancellation.Token);
            if (!cancellation.IsCancellationRequested && document == _document)
            {
                page.Thumbnail = BitmapFactory.Create(bitmap);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or PdfException)
        {
        }
        finally
        {
            if (page.PendingThumbnail == cancellation)
            {
                page.PendingThumbnail = null;
            }

            cancellation.Dispose();
        }
    }

    // --- Search ----------------------------------------------------------------------------

    private void Find(bool forward)
    {
        var query = _searchText.Trim();
        if (_document is null || query.Length == 0)
        {
            return;
        }

        var options = _matchCase ? PdfSearchOptions.MatchCase : PdfSearchOptions.None;
        if (query != _activeQuery || options != _activeOptions)
        {
            _ = RunSearchAsync(_document, query, options);
            return;
        }

        if (_hits.Count == 0)
        {
            return;
        }

        var index = _currentHit is null ? -1 : _hits.IndexOf(_currentHit);
        var next = forward
            ? (index + 1) % _hits.Count
            : (index <= 0 ? _hits.Count - 1 : index - 1);
        MoveToHit(_hits[next]);
    }

    private async Task RunSearchAsync(IPdfDocument document, string query, PdfSearchOptions options)
    {
        ClearSearch();
        _activeQuery = query;
        _activeOptions = options;
        _isSearchRunning = true;
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;

        // Search from the current page onwards (wrapping around) so the first hit is the nearest one.
        var start = _currentPageIndex;
        var pageCount = document.PageCount;
        try
        {
            for (var n = 0; n < pageCount; n++)
            {
                var pageIndex = (start + n) % pageCount;
                var matches = await document.FindTextAsync(pageIndex, query, options, PdfWorkPriority.Background, cancellation.Token);
                if (cancellation.IsCancellationRequested || document != _document)
                {
                    return;
                }

                foreach (var match in matches)
                {
                    var highlights = match.Rects.Select(rect => new HighlightViewModel(rect)).ToList();
                    Pages[pageIndex].AddHighlights(highlights);
                    _hits.Add(new SearchHit(match, highlights));
                }

                if (_currentHit is null && _hits.Count > 0)
                {
                    MoveToHit(_hits[0]);
                }
                else
                {
                    UpdateSearchStatus(pagesSearched: n + 1, pageCount);
                }
            }

            _hits.Sort(static (a, b) => a.Match.PageIndex != b.Match.PageIndex
                ? a.Match.PageIndex.CompareTo(b.Match.PageIndex)
                : a.Match.CharIndex.CompareTo(b.Match.CharIndex));
            _isSearchRunning = false;
            UpdateSearchStatus();
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException ||
            (ex is PdfException && cancellation.IsCancellationRequested))
        {
        }
        catch (PdfException)
        {
            _isSearchRunning = false;
            SearchStatus = "Search failed";
        }
        finally
        {
            if (_searchCancellation == cancellation)
            {
                _searchCancellation = null;
                _isSearchRunning = false;
            }

            cancellation.Dispose();
        }
    }

    private void MoveToHit(SearchHit hit)
    {
        if (_currentHit is not null)
        {
            foreach (var highlight in _currentHit.Highlights)
            {
                highlight.IsCurrent = false;
            }
        }

        _currentHit = hit;
        foreach (var highlight in hit.Highlights)
        {
            highlight.IsCurrent = true;
        }

        // Scroll only when the hit is off screen, placing it a third of the way down the viewport.
        var page = Pages[hit.Match.PageIndex];
        var y = _pageTops[page.Index] + ((hit.Match.Rects.Count > 0 ? hit.Match.Rects[0].Y : 0) * page.DisplayHeight);
        if (y < _scrollOffset + PageGap || y > _scrollOffset + _viewportHeight - 40)
        {
            RequestScroll(y - (_viewportHeight / 3), navigationTarget: page.Index);
        }

        UpdateSearchStatus();
    }

    private void UpdateSearchStatus(int pagesSearched = 0, int pageCount = 0)
    {
        if (_isSearchRunning)
        {
            var progress = pageCount > 0 ? $" {pagesSearched * 100 / pageCount}%" : string.Empty;
            SearchStatus = _hits.Count == 0
                ? Loc.T("Searching…") + progress
                : Loc.F("Result {0} of {1}+ · searching…", _hits.IndexOf(_currentHit!) + 1, _hits.Count) + progress;
            return;
        }

        SearchStatus = _hits.Count == 0
            ? Loc.T("No results")
            : Loc.F("Result {0} of {1}", _hits.IndexOf(_currentHit!) + 1, _hits.Count);
    }

    private void ClearSearch()
    {
        _searchCancellation?.Cancel();
        _searchCancellation = null;
        _isSearchRunning = false;
        foreach (var pageIndex in _hits.Select(hit => hit.Match.PageIndex).Distinct())
        {
            if (pageIndex < Pages.Count)
            {
                Pages[pageIndex].ClearHighlights();
            }
        }

        _hits.Clear();
        _currentHit = null;
        _activeQuery = null;
        SearchStatus = string.Empty;
    }

    private sealed record SearchHit(PdfTextMatch Match, IReadOnlyList<HighlightViewModel> Highlights);
}
