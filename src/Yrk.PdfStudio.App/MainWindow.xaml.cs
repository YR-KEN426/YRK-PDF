using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.Views;
using Yrk.PdfStudio.Core.Pdf;

namespace Yrk.PdfStudio.App;

public partial class MainWindow : Window
{
    private readonly Func<MainViewModel> _createTab;
    private readonly SemaphoreSlim _openTabsGate = new(1);
    private MainViewModel _viewModel;
    private bool _syncingThumbnailSelection;
    private bool _thumbnailTrimPending;
    private bool _closeConfirmed;
    private bool _closeInProgress;
    private bool _restoringScroll;
    private string? _openedDrawing;

    static MainWindow() =>
        EventManager.RegisterClassHandler(typeof(Window), LoadedEvent, new RoutedEventHandler(OnToolWindowLoaded));

    private static void OnToolWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window { Owner: MainWindow owner } dialog || e.Source != dialog) return;
        // The same dialog opens from the start page, menus and toolbar commands.
        var id = dialog switch
        {
            FileListDialog list => list.ImageOptions.Visibility == Visibility.Collapsed ? "combine" : "images",
            ScanDialog => "scanpdf",
            BatchDialog => "batch",
            ConvertScanDialog => "convertscan",
            ETaxInvoiceDialog => "etax",
            AmountWordsDialog => "amount",
            SplitDialog => "split",
            ScanCleanupDialog => "scan",
            CompressDialog => "compress",
            OcrDialog => "ocr",
            DigitalSignDialog => "digital",
            StampDialog => "stamp",
            CertifiedCopyDialog => "certified",
            PageMarksDialog => "marks",
            CompareWindow => "compare",
            ProtectDialog => "protect",
            ExportDialog export when export.PagesPanel.Visibility != Visibility.Collapsed => ExportToolId(export),
            _ => null,
        };
        if (id is not null) owner.RecordOpenedTool(id);
    }

    private static string? ExportToolId(ExportDialog export)
    {
        if (export.WordFormat.IsChecked == true) return "word";
        if (export.ExcelFormat.IsChecked == true) return "excel";
        if (export.PowerPointFormat.IsChecked == true) return "powerpoint";
        if (export.PngFormat.IsChecked == true || export.JpegFormat.IsChecked == true) return "pictures";
        return null;
    }

    /// <param name="createTab">Makes the view model for a new tab (one per open file).</param>
    public MainWindow(MainViewModel viewModel, Func<MainViewModel> createTab)
    {
        InitializeComponent();
        WindowSizing.FitToWorkArea(this, capMaximum: false);
        _createTab = createTab;
        _viewModel = viewModel;
        ThumbnailList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnThumbnailScrollChanged));
        PageScroller.AddHandler(ScrollBar.ScrollEvent, new ScrollEventHandler(OnPageScrollerUserScroll));
        Tabs.Add(viewModel);
        TabStrip.ItemsSource = Tabs;
        Tabs.CollectionChanged += (_, _) => UpdateTabStrip();
        Attach(viewModel);
        InitializeHome();
        InitializeTopBar();
        InitializeAmountHint();
        // Alt + the menu's letter opens it, as in Office.
        foreach (var (key, button, open) in new (Key, Button, RoutedEventHandler)[]
        {
            (Key.F, FileMenuButton, OnFileMenuClick), (Key.V, ViewMenuButton, OnViewMenuClick), (Key.I, InsertMenuButton, OnInsertMenuClick), (Key.T, ToolsMenuButton, OnToolsButtonClick),
            (Key.S, SettingsMenuButton, OnSettingsButtonClick), (Key.H, HelpMenuButton, OnHelpButtonClick),
        })
        {
            InputBindings.Add(new KeyBinding(new CommunityToolkit.Mvvm.Input.RelayCommand(() => open(button, new RoutedEventArgs())), key, ModifierKeys.Alt));
        }

        InputBindings.Add(new KeyBinding(new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => OpenUserGuideAsync()), Key.F1, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(ReopenClosedTabAsync), Key.T, ModifierKeys.Control | ModifierKeys.Shift));

        Loaded += (_, _) =>
        {
            _viewModel.DpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            UpdatePageCursor();
        };
    }

    /// <summary>One view model per open file; the window shows <see cref="_viewModel"/>.</summary>
    public System.Collections.ObjectModel.ObservableCollection<MainViewModel> Tabs { get; } = [];

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || (!Tabs.Any(t => t.IsDirty) && !Tabs.Any(t => t.PageClipboard.HasUnpastedCut)))
        {
            if (!e.Cancel)
                foreach (var tab in Tabs) tab.SaveReadingPosition();
            return;
        }

        // Cancel now (Closing cannot wait), then ask for every tab with changes and close once all are settled.
        // The questions run after Closing has returned: WPF refuses Close() and new dialogs while a window is
        // closing, and a "Don't save" answer finishes without ever yielding.
        e.Cancel = true;
        if (_closeInProgress) return;
        _closeInProgress = true;
        await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        try
        {
            if (await ConfirmAllTabsAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally { _closeInProgress = false; }
    }

    /// <summary>Asks to save or discard each tab with changes. False when the user cancels.</summary>
    private async Task<bool> ConfirmAllTabsAsync()
    {
        if (!ConfirmCutPagesClose()) return false;
        CommitInPlaceEdits();
        foreach (var tab in Tabs.Where(t => t.IsDirty).ToList())
        {
            SwitchTo(tab); // So the user sees which document is meant.
            if (!await tab.ConfirmDiscardOrSaveAsync())
            {
                return false;
            }
        }

        return true;
    }

    // All tabs normally share one clipboard. Confirm each distinct owner only once.
    private bool ConfirmCutPagesClose() => Tabs.Select(t => t.PageClipboard).Distinct().All(clipboard =>
        clipboard.ConfirmClose(message => CreateCutPagesCloseDialog(message).ShowResult() == MessageBoxResult.Yes));

    private Views.MessageDialog CreateCutPagesCloseDialog(string message) =>
        new(message, DialogService.Caption,
            [new("Continue closing", MessageBoxResult.Yes, 'C', true), new("Cancel", MessageBoxResult.Cancel, 'A')],
            MessageBoxResult.Cancel, MessageBoxResult.Cancel, MessageBoxImage.Warning, this);

    // --- Tabs ----------------------------------------------------------------------------------

    private void Attach(MainViewModel tab)
    {
        tab.RestoreSidebarPreference();
        _viewModel = tab;
        tab.ScrollRequested += OnScrollRequested;
        tab.PropertyChanged += OnViewModelPropertyChanged;
        tab.CommitEditsRequested += OnCommitEditsRequested;
        tab.CommentEditRequested += OnCommentEditRequested;
        tab.SnapshotSaveFinished += OnSnapshotSaveFinished;
        tab.SignaturePanelRequested += OnSignaturePanelRequested;
        tab.OpenFileRequested += OpenInTabAsync;
        tab.OpenManyInTabsRequested += OpenManyInTabsAsync;
        tab.CloseTabRequested += OnCloseTabRequested;
        tab.IsActiveTab = true;
        tab.ConfirmAllTabsAsync = ConfirmAllTabsAsync;
        if (IsLoaded)
        {
            tab.DpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        }

        // The page list keeps the old scroll position until the new pages are laid out: hold the
        // viewport reports back, then return to where this tab was.
        _restoringScroll = true;
        var offset = tab.ScrollOffset;
        DataContext = tab;
        // The Edit tab belongs to the window. Switching documents does not raise its Checked event.
        if (EditTab.IsChecked == true && tab.CurrentTool != AnnotationTool.EditText)
        {
            tab.CurrentTool = AnnotationTool.EditText;
        }
        else if (EditTab.IsChecked != true && tab.CurrentTool == AnnotationTool.EditText)
        {
            tab.CurrentTool = AnnotationTool.Select;
        }
        Dispatcher.BeginInvoke(
            () =>
            {
                PageScroller.UpdateLayout();
                PageScroller.ScrollToVerticalOffset(offset);
                PageScroller.UpdateLayout();
                _restoringScroll = false;
                ReportViewport();
                UpdatePageCursor();
            },
            DispatcherPriority.Loaded);
    }

    private void Detach(MainViewModel tab)
    {
        tab.ScrollRequested -= OnScrollRequested;
        tab.PropertyChanged -= OnViewModelPropertyChanged;
        tab.CommitEditsRequested -= OnCommitEditsRequested;
        tab.CommentEditRequested -= OnCommentEditRequested;
        tab.SnapshotSaveFinished -= OnSnapshotSaveFinished;
        tab.SignaturePanelRequested -= OnSignaturePanelRequested;
        tab.OpenFileRequested -= OpenInTabAsync;
        tab.OpenManyInTabsRequested -= OpenManyInTabsAsync;
        tab.CloseTabRequested -= OnCloseTabRequested;
        tab.IsActiveTab = false;
    }

    private void SwitchTo(MainViewModel tab, bool keepStatus = false)
    {
        if (tab == _viewModel)
        {
            return;
        }

        CommitInPlaceEdits();
        if (_viewModel.CurrentTool == AnnotationTool.Snapshot && _gesturePage is { } snapshotPage)
        {
            _gesturePage = null;
            _viewModel.CancelPageGesture();
            snapshotPage.ReleaseMouseCapture();
        }
        _gesturePage = null;
        _rulerPage = null;
        Detach(_viewModel);
        if (!keepStatus) tab.StatusMessage = string.Empty;
        Attach(tab);
    }

    /// <summary>Opens files in order and selects the first one that opened successfully.</summary>
    public async Task OpenManyInTabsAsync(IReadOnlyList<string> paths)
    {
        await _openTabsGate.WaitAsync();
        try
        {
            if (!_viewModel.ConfirmOpenManyFiles(paths.Count)) return;
            MainViewModel? firstOpened = null;
            var skipped = new List<string>();
            foreach (var path in paths)
            {
                var opened = await OpenInTabCoreAsync(path, fromRecent: false, reportError: paths.Count == 1);
                if (opened is null) skipped.Add(path);
                else firstOpened ??= opened;
            }
            if (firstOpened is not null) SwitchTo(firstOpened, keepStatus: firstOpened.HasDiskChangeWarning);
            if (paths.Count > 1 && skipped.Count > 0) _viewModel.ShowSkippedOpenFiles(skipped);
        }
        finally
        {
            _openTabsGate.Release();
        }
    }

    /// <summary>
    /// Opens a file: in the current tab when it is empty, in the tab that already shows it, or in a new tab.
    /// Used by Open, drag and drop, and files sent from Explorer while the app is running.
    /// </summary>
    public async Task OpenInTabAsync(string path, bool fromRecent = false)
    {
        await _openTabsGate.WaitAsync();
        try { await OpenInTabCoreAsync(path, fromRecent, reportError: true); }
        finally { _openTabsGate.Release(); }
    }

    private async Task<MainViewModel?> OpenInTabCoreAsync(string path, bool fromRecent, bool reportError)
    {
        var normalized = OpenFilePath.FullPathOrOriginal(path);
        var existing = Tabs.FirstOrDefault(t => t.DocumentPath is { } open &&
            StringComparer.OrdinalIgnoreCase.Equals(OpenFilePath.FullPathOrOriginal(open), normalized));
        if (existing is not null)
        {
            SwitchTo(existing);
            await existing.RefreshOpenFileAsync(path, fromRecent, reportError);
            return existing;
        }

        if (!_viewModel.HasDocument)
        {
            var empty = _viewModel;
            return await empty.OpenFileInCurrentTabAsync(path, fromRecent, reportError) ? empty : null;
        }

        var previous = _viewModel;
        var tab = _createTab();
        Tabs.Insert(Tabs.IndexOf(previous) + 1, tab);
        SwitchTo(tab);
        if (await tab.OpenFileInCurrentTabAsync(path, fromRecent, reportError)) return tab;

        if (_viewModel == tab) SwitchTo(previous);
        Tabs.Remove(tab);
        await tab.CloseTabAsync();
        return null;
    }

    /// <summary>
    /// Tabs show whenever a file is open, even one, so it can be closed with its × (back to the start page) without
    /// closing the program. Only the start page on its own has no tab.
    /// </summary>
    private void UpdateTabStrip() =>
        TabStripBar.Visibility = Tabs.Count > 1 || Tabs.Any(t => t.ShowsDocument) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Files of closed tabs, the last closed on top, for Ctrl+Shift+T (as in a browser).</summary>
    private readonly List<string> _closedFiles = [];

    private const int MaxClosedFiles = 20;

    /// <summary>Opens the file of the tab closed last again (Ctrl+Shift+T); files deleted since are skipped.</summary>
    private async Task ReopenClosedTabAsync()
    {
        while (_closedFiles.Count > 0)
        {
            var path = _closedFiles[^1];
            _closedFiles.RemoveAt(_closedFiles.Count - 1);
            if (File.Exists(path))
            {
                await OpenInTabAsync(path);
                return;
            }
        }
    }

    private async Task CloseTabAsync(MainViewModel tab)
    {
        if (tab.IsDirty)
        {
            SwitchTo(tab);
            CommitInPlaceEdits();
            if (!await tab.ConfirmDiscardOrSaveAsync())
            {
                return;
            }
        }

        tab.ForgetRecovery(); // Saved or discarded.
        if (tab.DocumentPath is { } closing)
        {
            _closedFiles.Remove(closing);
            _closedFiles.Add(closing);
            if (_closedFiles.Count > MaxClosedFiles)
            {
                _closedFiles.RemoveAt(0);
            }
        }

        if (Tabs.Count == 1)
        {
            await tab.CloseTabAsync(keepAlive: true); // The last tab stays, empty.
            return;
        }

        var index = Tabs.IndexOf(tab);
        if (tab == _viewModel)
        {
            SwitchTo(Tabs[index == Tabs.Count - 1 ? index - 1 : index + 1]);
        }

        Tabs.Remove(tab);
        await tab.CloseTabAsync();
    }

    /// <summary>Shows the window above others (a file was sent from Explorer).</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void SwitchTabBy(int step)
    {
        if (Tabs.Count > 1)
        {
            SwitchTo(Tabs[(Tabs.IndexOf(_viewModel) + step + Tabs.Count) % Tabs.Count]);
        }
    }


    private async void OnCloseTabRequested(object? sender, EventArgs e)
    {
        if (sender is MainViewModel tab)
        {
            await CloseTabAsync(tab);
        }
    }

    private void OnCommitEditsRequested(object? sender, EventArgs e) => CommitInPlaceEdits();

    private void OnSignaturePanelRequested(object? sender, EventArgs e)
    {
        // Explicitly requested from the signature banner; do not save this temporary reveal.
        _viewModel.IsSidebarOpen = true;
        SignaturesTab.IsSelected = true;
    }

    private void OnTabClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MainViewModel tab })
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                _ = CloseTabAsync(tab);
            }
            else
            {
                SwitchTo(tab);
            }

            e.Handled = true;
        }
    }

    private async void OnTabCloseClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MainViewModel tab })
        {
            await CloseTabAsync(tab);
        }
    }

    // A new tab shows the start page, as in a browser.
    private void OnNewTabClick(object sender, RoutedEventArgs e) => ShowHome();

    private bool _cancelledEditingToolWithEscape;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat)
            {
                _cancelledEditingToolWithEscape = _viewModel.TryCancelEditingTool();
                if (_cancelledEditingToolWithEscape && _gesturePage is { } page)
                {
                    _gesturePage = null;
                    page.ReleaseMouseCapture();
                }
            }

            if (_cancelledEditingToolWithEscape)
            {
                e.Handled = true;
                return;
            }
        }

        // Handle only bare F4 here, before child editors. ComboBox owns F4 for its dropdown;
        // Alt+F4 (Key.System) and all modified gestures continue through WPF unchanged.
        if (!e.Handled && e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!IsEnabled || (IsVisible && !IsActive)
                || OwnedWindows.Cast<Window>().Any(window => window.IsVisible)
                || FindAncestor<ComboBox>(e.OriginalSource as DependencyObject) is not null
                || FindAncestor<ComboBox>(Keyboard.FocusedElement as DependencyObject) is not null)
            {
                base.OnPreviewKeyDown(e);
                return;
            }

            if (!e.IsRepeat) _viewModel.ToggleSidebarCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Ctrl+Tab and Ctrl+Shift+Tab move between tabs, Ctrl+PageDown/PageUp too (as in browsers).
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key is Key.Tab or Key.PageDown or Key.PageUp)
        {
            var back = e.Key == Key.PageUp || (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            if (Tabs.Count > 1)
            {
                SwitchTabBy(back ? -1 : 1);
                e.Handled = true;
                return;
            }
        }

        // Page data wins on thumbnails; an image-only clipboard still follows the existing picture path.
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control
            && (!ThumbnailList.IsKeyboardFocusWithin || !_viewModel.PageClipboard.HasContent)
            && _viewModel.HasDocument && !IsTyping() && _viewModel.PastePicture())
        {
            e.Handled = true;
            return;
        }

        // As in Acrobat: hold Space to drag the page with the hand, H to keep the hand tool on.
        if (_viewModel.HasDocument && Keyboard.Modifiers == ModifierKeys.None && !IsTyping())
        {
            if (e.Key == Key.Space && !SnapshotToggle.IsKeyboardFocusWithin && !SnapshotActions.IsKeyboardFocusWithin)
            {
                if (!_spaceHeld)
                {
                    _spaceHeld = true;
                    UpdatePageCursor();
                }

                e.Handled = true; // Also keeps Space from pressing the focused toolbar button.
                return;
            }

            if (e.Key == Key.H && !e.IsRepeat)
            {
                HandToggle.IsChecked = HandToggle.IsChecked != true;
                e.Handled = true;
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space && _spaceHeld)
        {
            _spaceHeld = false;
            UpdatePageCursor();
            e.Handled = true;
        }

        base.OnPreviewKeyUp(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_spaceHeld)
        {
            _spaceHeld = false; // The key-up goes to the other window.
            UpdatePageCursor();
        }
    }

    /// <summary>Keys go to a text box (a form field, the zoom or search box) rather than to the page.</summary>
    private static bool IsTyping() =>
        Keyboard.FocusedElement is TextBoxBase or PasswordBox || Keyboard.FocusedElement is ComboBox { IsEditable: true };

    /// <summary>Moving focus away commits a text box that is being edited on the page.</summary>
    private void CommitInPlaceEdits() => PageScroller.Focus();

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _viewModel.DpiScale = newDpi.DpiScaleX;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.ShowRulers) or nameof(MainViewModel.Zoom) or nameof(MainViewModel.MeasureScale)
            or nameof(MainViewModel.MeasureUnit) or nameof(MainViewModel.CurrentPageIndex) or nameof(MainViewModel.Pages) or "")
        {
            // After layout, so the page positions are current.
            Dispatcher.BeginInvoke(UpdateRulers, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        if (e.PropertyName is nameof(MainViewModel.HasDocument) or nameof(MainViewModel.ShowsDocument)
            or nameof(MainViewModel.IsReopeningDocument) or "")
        {
            UpdateTabStrip();
        }

        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SnapshotSelection):
                SnapshotOverlay.InvalidateArrange();
                break;
            case nameof(MainViewModel.CurrentPageIndex):
                SyncThumbnailSelection();
                break;
            case nameof(MainViewModel.HasDocument) when _viewModel.HasDocument:
                PageScroller.Focus();
                break;
            case nameof(MainViewModel.TabTitle) when ReferenceEquals(sender, _viewModel):
                TrackOpenedDrawing();
                break;
            // These commands open no WPF tool window. Their status changes after the file picker accepts a path.
            case nameof(MainViewModel.StatusMessage) when sender is MainViewModel tab && tab.IsBusy:
                if (tab.StatusMessage == Loc.T("Converting to PDF/A…")) RecordOpenedTool("pdfa");
                else if (tab.StatusMessage == Loc.T("Removing protection…")) RecordOpenedTool("unprotect");
                break;
            case nameof(MainViewModel.PlacementHint) when sender is MainViewModel tab && tab.IsPlacing:
                if (tab.PlacementHint == Loc.T("Click where you want to type. Press Esc to cancel.")) RecordOpenedTool("addtext");
                else if (tab.PlacementHint == Loc.T("Click where the picture should go. Press Esc to cancel.")) RecordOpenedTool("addpicture");
                break;
            case nameof(MainViewModel.IsPlacing) or nameof(MainViewModel.CurrentTool):
                UpdatePageCursor();
                break;
        }
    }

    private void TrackOpenedDrawing()
    {
        var path = _viewModel.DocumentPath;
        var extension = Path.GetExtension(path);
        var drawing = string.Equals(extension, ".dwg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".dxf", StringComparison.OrdinalIgnoreCase) ? path : null;
        if (drawing is not null && !string.Equals(drawing, _openedDrawing, StringComparison.OrdinalIgnoreCase))
            RecordOpenedTool("dwg");
        _openedDrawing = drawing;
    }

    /// <summary>Hand for moving the page; cross for drawing and placing; I-beam where dragging selects or marks text.</summary>
    private void UpdatePageCursor() =>
        PageScroller.Cursor = _panning ? Cursors.ScrollAll
            : IsHandActive ? Cursors.Hand
            : _viewModel.IsPlacing
            ? Cursors.Cross
            : _viewModel.CurrentTool switch
            {
                AnnotationTool.Select or AnnotationTool.Highlight or AnnotationTool.Underline or AnnotationTool.StrikeOut or AnnotationTool.EditText => Cursors.IBeam,
                _ => Cursors.Cross,
            };

    // --- Page list ---------------------------------------------------------------------------

    private void OnScrollRequested(object? sender, double offset)
    {
        // Wait for layout so the new page sizes are measured before scrolling.
        Dispatcher.InvokeAsync(
            () =>
            {
                PageScroller.UpdateLayout();
                PageScroller.ScrollToVerticalOffset(offset);
                PageScroller.UpdateLayout();
                ReportViewport();
            },
            DispatcherPriority.Loaded);
    }

    private void OnPageScrollerScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource == PageScroller)
        {
            ReportViewport();
        }
    }

    private void OnPageScrollerUserScroll(object sender, ScrollEventArgs e)
    {
        if (e.OriginalSource is ScrollBar bar && bar.TemplatedParent == PageScroller
            && e.ScrollEventType != ScrollEventType.EndScroll)
            _viewModel.OnUserNavigation();
    }

    private void OnPageScrollerKeyDown(object sender, KeyEventArgs e)
    {
        // Editors inside pages own their arrow/home/end keys. Ctrl+PageUp/Down switches tabs.
        if (e.OriginalSource == PageScroller && (Keyboard.Modifiers & ModifierKeys.Alt) == 0
            && !((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key is Key.PageUp or Key.PageDown)
            && e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.PageUp or Key.PageDown or Key.Home or Key.End)
            _viewModel.OnUserNavigation();
    }

    private void ReportViewport()
    {
        if (_restoringScroll)
        {
            return; // A tab switch is in progress: the offset still belongs to the previous tab.
        }

        _viewModel.UpdateViewport(PageScroller.VerticalOffset, PageScroller.ViewportWidth, PageScroller.ViewportHeight);
        UpdateRulers();

        // Sharp detail at high zoom, once scrolling or zooming pauses.
        _detailTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(150), System.Windows.Threading.DispatcherPriority.Background, (_, _) => RequestDetail(), Dispatcher);
        _detailTimer.Stop();
        _detailTimer.Start();
    }

    private System.Windows.Threading.DispatcherTimer? _detailTimer;

    /// <summary>Tells the view model which part of each page on screen is visible (page DIPs).</summary>
    private void RequestDetail()
    {
        _detailTimer?.Stop();
        if (PageItems is null)
        {
            return;
        }

        var viewport = new Rect(0, 0, PageScroller.ViewportWidth, PageScroller.ViewportHeight);
        for (var i = 0; i < PageItems.Items.Count; i++)
        {
            if (PageItems.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container
                || container.DataContext is not PageViewModel page || !container.IsVisible)
            {
                continue;
            }

            var origin = container.TransformToAncestor(PageScroller).Transform(new Point(0, 0));
            var pageRect = new Rect(origin, new Size(page.DisplayWidth, page.DisplayHeight));
            if (!pageRect.IntersectsWith(viewport))
            {
                continue;
            }

            var visible = Rect.Intersect(pageRect, viewport);
            visible.Offset(-origin.X, -origin.Y);
            _viewModel.UpdateDetail(page, visible);
        }
    }

    // --- Hand tool: drag the pages around (also with Space held, or with the middle button) -------

    private bool _spaceHeld;
    private bool _panning;
    private Point _panStart;
    private Point _panStartOffset;

    private bool IsHandActive => HandToggle.IsChecked == true || _spaceHeld;

    private void OnHandToggleChanged(object sender, RoutedEventArgs e)
    {
        if (HandToggle.IsChecked == true && _viewModel.CurrentTool == AnnotationTool.Snapshot)
            _viewModel.CurrentTool = AnnotationTool.Select;
        UpdatePageCursor();
        PageScroller.Focus(); // So Space and H keep working after clicking the button.
    }

    private void OnPageScrollerPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var hand = e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && IsHandActive);
        if (!hand || _panning || IsOnControl(e.OriginalSource as DependencyObject, middle: e.ChangedButton == MouseButton.Middle))
        {
            return;
        }

        CommitInPlaceEdits();
        _panning = true;
        _panStart = e.GetPosition(PageScroller);
        _panStartOffset = new Point(PageScroller.HorizontalOffset, PageScroller.VerticalOffset);
        PageScroller.CaptureMouse();
        UpdatePageCursor();
        e.Handled = true;
    }

    private void OnPageScrollerPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning)
        {
            return;
        }

        var position = e.GetPosition(PageScroller);
        if (position != _panStart) _viewModel.OnUserNavigation();
        PageScroller.ScrollToHorizontalOffset(_panStartOffset.X - (position.X - _panStart.X));
        PageScroller.ScrollToVerticalOffset(_panStartOffset.Y - (position.Y - _panStart.Y));
        e.Handled = true;
    }

    private void OnPageScrollerPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning)
        {
            PageScroller.ReleaseMouseCapture(); // Ends the drag in OnPageScrollerLostMouseCapture.
            e.Handled = true;
        }
    }

    private void OnPageScrollerLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_panning && e.OriginalSource == PageScroller)
        {
            _panning = false;
            UpdatePageCursor();
        }
    }

    /// <summary>
    /// Scroll bars always work as usual. With the hand tool, form fields and the boxes of placed text and
    /// pictures still take the click (as in Acrobat); the middle button drags the page from anywhere on it.
    /// </summary>
    private bool IsOnControl(DependencyObject? source, bool middle)
    {
        for (var element = source; element is not null && element != PageScroller; element = Parent(element))
        {
            if (element is ScrollBar || (!middle && !_spaceHeld && element is TextBoxBase or ButtonBase or ComboBox or ListBox))
            {
                return true;
            }
        }

        return false;

        static DependencyObject? Parent(DependencyObject element) =>
            element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
    }

    private void OnPageScrollerPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            if (e.Delta != 0) _viewModel.OnUserNavigation();
            return;
        }

        e.Handled = true;
        _viewModel.ZoomBy(e.Delta > 0 ? 1 : -1);
    }

    // --- Sidebar -----------------------------------------------------------------------------

    private void SyncThumbnailSelection()
    {
        if (ThumbnailList.SelectedItems.Count > 1)
        {
            return; // Keep a multi-page selection made for page tools.
        }

        _syncingThumbnailSelection = true;
        try
        {
            ThumbnailList.SelectedIndex = _viewModel.HasDocument ? _viewModel.CurrentPageIndex : -1;
            if (ThumbnailList.SelectedItem is { } item)
            {
                ThumbnailList.ScrollIntoView(item);
            }
        }
        finally
        {
            _syncingThumbnailSelection = false;
        }
    }

    private void OnThumbnailSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncingThumbnailSelection && ThumbnailList.SelectedItems.Count == 1 && ThumbnailList.SelectedIndex >= 0)
        {
            _viewModel.GoToPage(ThumbnailList.SelectedIndex);
        }
    }

    private void OnThumbnailLoaded(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is PageViewModel page)
        {
            _viewModel.RequestThumbnail(page);
        }
    }

    private void OnThumbnailScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, FindDescendant<ScrollViewer>(ThumbnailList))
            || _thumbnailTrimPending) return;
        _thumbnailTrimPending = true;
        // ScrollChanged can precede the final arrangement of recycled containers.
        Dispatcher.BeginInvoke(TrimThumbnailCache, DispatcherPriority.Background);
    }

    private void TrimThumbnailCache()
    {
        _thumbnailTrimPending = false;
        if (FindDescendant<VirtualizingStackPanel>(ThumbnailList) is not { } panel) return;
        var realized = panel.Children.OfType<ListBoxItem>()
            .Where(item => item.TransformToAncestor(ThumbnailList).TransformBounds(new Rect(item.RenderSize))
                .IntersectsWith(new Rect(ThumbnailList.RenderSize)))
            .Select(item => item.DataContext).OfType<PageViewModel>().ToArray();
        if (realized.Length == 0) return;
        _viewModel.ReleaseThumbnailsOutsideRange(realized.Min(page => page.Index), realized.Max(page => page.Index));
        foreach (var page in realized) _viewModel.RequestThumbnail(page);
    }

    private void OnThumbnailUnloaded(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is PageViewModel page)
        {
            _viewModel.ReleaseThumbnail(page);
        }
    }

    private void OnBookmarkSelected(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        _viewModel.NavigateTo(e.NewValue as BookmarkViewModel);

    private void OnReadingMarkClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ReadingMarkViewModel mark })
        {
            _viewModel.GoToPage(mark.PageIndex);
            e.Handled = true;
        }
    }

    private void OnReadingMarkRename(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ReadingMarkViewModel mark })
            _viewModel.EditReadingMark(mark.PageIndex);
    }

    private void OnReadingMarkColour(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ReadingMarkViewModel mark })
            _viewModel.EditReadingMark(mark.PageIndex, focusColour: true);
    }

    private void OnReadingMarkRemove(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ReadingMarkViewModel mark })
            _viewModel.RemoveReadingMark(mark.PageIndex);
    }

    // --- Toolbar -----------------------------------------------------------------------------

    private void OnOpenExecuted(object sender, ExecutedRoutedEventArgs e) => _viewModel.OpenCommand.Execute(null);

    private void OnFindExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (HomePage.IsVisible)
        {
            // On the start page Ctrl+F is for finding a tool.
            HomeSearchBox.Focus();
            HomeSearchBox.SelectAll();
            return;
        }

        FocusDocumentSearch();
    }

    private void OnFormTextLoaded(object sender, RoutedEventArgs e) => FocusNewField((TextBox)sender);

    private void OnFormTextEnabledChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        FocusNewField((TextBox)sender);

    private void FocusNewField(TextBox editor)
    {
        // The document can finish loading its widgets while the busy overlay still disables input.
        if (editor.IsLoaded && editor.IsEnabled && IsActive &&
            editor.DataContext is FormFieldViewModel field && _viewModel.TakeFieldFocus(field))
            editor.Focus();
    }

    /// <summary>The toolbar shows the font and size of the form field being typed in.</summary>
    private void OnFormFieldFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FormFieldViewModel field })
        {
            _viewModel.SelectFormField(field);
        }
    }

    private void OnTextBoxGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Deferred so a mouse click does not immediately replace the selection with a caret.
        var textBox = (TextBox)sender;
        Dispatcher.InvokeAsync(textBox.SelectAll, DispatcherPriority.Input);
    }

    private void OnPageInputKeyDown(object sender, KeyEventArgs e)
    {
        var textBox = (TextBox)sender;
        switch (e.Key)
        {
            case Key.Enter:
                textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                textBox.SelectAll();
                e.Handled = true;
                break;
            case Key.Escape:
                textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
                PageScroller.Focus();
                e.Handled = true;
                break;
        }
    }

    private void OnZoomBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            BindingOperations.GetBindingExpression(ZoomBox, ComboBox.TextProperty)?.UpdateSource();
            PageScroller.Focus();
            e.Handled = true;
        }
    }

    private void OnZoomBoxDropDownClosed(object? sender, EventArgs e)
    {
        if (ZoomBox.SelectedItem is string preset)
        {
            _viewModel.ZoomText = preset;
            ZoomBox.SelectedIndex = -1;
            PageScroller.Focus();
        }
    }

    private void OnSearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                var command = (Keyboard.Modifiers & ModifierKeys.Shift) != 0
                    ? _viewModel.FindPreviousCommand
                    : _viewModel.FindNextCommand;
                command.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                PageScroller.Focus();
                e.Handled = true;
                break;
        }
    }

    // --- Fill & Sign -------------------------------------------------------------------------

    private void OnSaveExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        CommitInPlaceEdits();
        _viewModel.SaveCommand.Execute(null);
    }

    private FrameworkElement? _gesturePage;

    private async void OnPageMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var page = (FrameworkElement)sender;
        if (page.DataContext is not PageViewModel pageViewModel || page.ActualWidth <= 0 || page.ActualHeight <= 0)
        {
            return;
        }

        var point = Relative(page, e);
        if (e.ClickCount == 2 && _viewModel.IsMeasuring)
        {
            _viewModel.FinishMeasurementCommand.Execute(null); // The first click already added the last point.
            e.Handled = true;
            return;
        }

        CommitInPlaceEdits();
        if (_viewModel.IsPlacing && !_viewModel.IsPlacingDigitalSignature)
        {
            _viewModel.OnPageClicked(pageViewModel, point.X, point.Y);
            e.Handled = true;
            return;
        }

        _viewModel.OnPageClicked(pageViewModel, point.X, point.Y); // Deselects placed items.
        if (EditTab.IsChecked == true && !_viewModel.IsPlacing
            && _viewModel.CurrentTool is AnnotationTool.Select or AnnotationTool.EditText)
        {
            e.Handled = true;
            var model = _viewModel;
            if (await model.TrySelectSavedItemAsync(pageViewModel, point.X, point.Y)) return;
            if (model != _viewModel || EditTab.IsChecked != true || !model.Pages.Contains(pageViewModel)) return;
        }
        if (_viewModel.BeginPageGesture(pageViewModel, point))
        {
            // Item enumeration is asynchronous: a quick click may already have ended.
            if (Mouse.LeftButton != MouseButtonState.Pressed)
            {
                e.Handled = true;
                await _viewModel.EndPageGesture(point);
                return;
            }
            _gesturePage = page;
            page.CaptureMouse();
            e.Handled = true;
        }
    }

    // --- Rulers -----------------------------------------------------------------------------

    private PageViewModel? _rulerPage;
    private int _rulerVersion;

    /// <summary>Lines the rulers up with the page under the mouse (or the current page) and sets their scale.</summary>
    private async void UpdateRulers()
    {
        if (!_viewModel.ShowRulers || PageItems is null)
        {
            return;
        }

        var page = _rulerPage is { } hovered && _viewModel.Pages.Contains(hovered)
            ? hovered
            : _viewModel.Pages.ElementAtOrDefault(_viewModel.CurrentPageIndex);
        if (page is null || PageItems.ItemContainerGenerator.ContainerFromItem(page) is not FrameworkElement container || !container.IsVisible)
        {
            return;
        }

        var origin = container.TranslatePoint(new Point(0, 0), PageScroller);
        TopRuler.Origin = origin.X;
        LeftRuler.Origin = origin.Y;
        TopRuler.Length = page.DisplayWidth;
        LeftRuler.Length = page.DisplayHeight;

        var version = ++_rulerVersion;
        var (dipsPerUnit, _) = await _viewModel.GetRulerScaleAsync(page);
        if (version == _rulerVersion)
        {
            TopRuler.DipsPerUnit = LeftRuler.DipsPerUnit = dipsPerUnit;
        }
    }

    private void TrackRulerCursor(PageViewModel page, MouseEventArgs e)
    {
        if (!_viewModel.ShowRulers)
        {
            return;
        }

        var position = e.GetPosition(PageScroller);
        TopRuler.CursorPosition = position.X;
        LeftRuler.CursorPosition = position.Y;
        if (_rulerPage != page)
        {
            _rulerPage = page; // The rulers follow the page the mouse is on.
            UpdateRulers();
        }
    }

    private void OnPageScrollerMouseLeave(object sender, MouseEventArgs e)
    {
        TopRuler.CursorPosition = LeftRuler.CursorPosition = double.NaN;
    }

    private void OnPageMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageViewModel hovered })
        {
            TrackRulerCursor(hovered, e);
        }

        if (_gesturePage is not null && sender == _gesturePage)
        {
            _viewModel.UpdatePageGesture(Relative(_gesturePage, e));
        }
        else if (_gesturePage is null && _viewModel.IsMeasuring && sender is FrameworkElement { DataContext: PageViewModel page } element)
        {
            _viewModel.HoverPage(page, Relative(element, e));
        }
    }

    private async void OnPageMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_gesturePage is not { } page || sender != page)
        {
            return;
        }

        var point = Relative(page, e);
        _gesturePage = null;
        page.ReleaseMouseCapture();
        e.Handled = true;
        await _viewModel.EndPageGesture(point);
    }

    private void OnPageLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_gesturePage is not null && sender == _gesturePage)
        {
            _gesturePage = null;
            _viewModel.CancelPageGesture(); // For example Alt+Tab in the middle of a drag.
        }
    }

    private void OnPageMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || sender is not FrameworkElement { DataContext: PageViewModel clickedPage } pageElement)
            return;
        // Leave editors, form controls and child menus to handle their own right clicks.
        for (var source = e.OriginalSource as DependencyObject; source is not null && source != pageElement;
             source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source))
        {
            if (source is TextBoxBase or PasswordBox or ComboBox or ButtonBase ||
                source is FrameworkElement { ContextMenu: not null }) return;
        }

        // A measurement label or count mark: offer to remove it.
        if (sender is FrameworkElement { DataContext: PageViewModel page } element && element.ActualWidth > 0
            && _viewModel.MeasureItemAt(page, Relative(element, e)) is { } measureItem)
        {
            var delete = new MenuItem { Header = measureItem is MeasurementViewModel ? "Delete measurement" : "Delete count mark" };
            delete.Click += (_, _) => _viewModel.DeleteMeasureItem(measureItem);
            var itemMenu = new ContextMenu();
            itemMenu.Items.Add(delete);
            itemMenu.Items.Add(CreatePageReadingMarkItem(clickedPage));
            itemMenu.IsOpen = true;
            e.Handled = true;
            return;
        }

        var menu = new ContextMenu { PlacementTarget = pageElement };
        if (_viewModel.HasTextSelection)
        {
            menu.Items.Add(new MenuItem { Header = "Copy", Command = ApplicationCommands.Copy, CommandTarget = this });
            menu.Items.Add(new Separator());
            foreach (var (header, kind) in new[] { ("Highlight", PdfAnnotationKind.Highlight), ("Underline", PdfAnnotationKind.Underline), ("Strike out", PdfAnnotationKind.StrikeOut) })
            {
                var item = new MenuItem { Header = header };
                item.Click += async (_, _) => await _viewModel.MarkupSelectionAsync(kind);
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(CreatePageReadingMarkItem(clickedPage));

        menu.IsOpen = true;
        e.Handled = true;
    }

    private PageViewModel? _thumbnailContextPage;

    /// <summary>The label is clicked where it is drawn, so the click area needs its real size.</summary>
    private void MeasureLabel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MeasurementViewModel measurement)
        {
            measurement.LabelSize = e.NewSize;
        }
    }

    private void OnThumbnailRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        _thumbnailContextPage = item?.DataContext as PageViewModel;
        // Right click on a page that is already selected keeps the multi-page selection for Copy/Cut/Delete.
        // Right click on an unselected page lets the list select it (as before), so every menu command
        // acts on the page the user clicked instead of an older selection.
        if (item is null || item.IsSelected) e.Handled = true;
    }

    private void OnThumbnailContextMenuOpened(object sender, RoutedEventArgs e) =>
        UpdatePageReadingMarkItem(ThumbnailReadingMarkItem, _thumbnailContextPage);

    private void OnThumbnailContextMenuClosed(object sender, RoutedEventArgs e) => _thumbnailContextPage = null;

    private MenuItem CreatePageReadingMarkItem(PageViewModel page)
    {
        var item = new MenuItem();
        UpdatePageReadingMarkItem(item, page);
        item.Click += OnPageReadingMarkClick;
        return item;
    }

    private void UpdatePageReadingMarkItem(MenuItem item, PageViewModel? page)
    {
        item.Tag = page;
        item.Visibility = page is null ? Visibility.Collapsed : Visibility.Visible;
        item.Header = _viewModel.ReadingMarks.Any(mark => mark.PageIndex == page?.Index)
            ? Loc.T("Edit reading mark…") : Loc.T("Add reading mark…");
        item.IsEnabled = page is not null && _viewModel.HasDocument && !_viewModel.IsBusy;
    }

    private void OnPageReadingMarkClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: PageViewModel page }) _viewModel.EditReadingMark(page.Index);
    }

    /// <summary>Mouse position as a fraction of the page, kept inside the page.</summary>
    private static NormalizedPoint Relative(FrameworkElement page, MouseEventArgs e)
    {
        var position = e.GetPosition(page);
        return new NormalizedPoint(
            Math.Clamp(position.X / page.ActualWidth, 0, 1),
            Math.Clamp(position.Y / page.ActualHeight, 0, 1));
    }

    private void OnCopyCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = _viewModel.HasTextSelection;
        e.Handled = true;
    }

    private void OnCopyExecuted(object sender, ExecutedRoutedEventArgs e) => _viewModel.CopySelection();

    private async void OnDeleteComment(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CommentViewModel comment)
        {
            await _viewModel.DeleteCommentAsync(comment);
        }
    }

    private async void OnCommentEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CommentViewModel comment)
        {
            await _viewModel.SaveCommentAsync(comment);
        }
    }

    /// <summary>A new note: show the comments panel and put the caret in its text.</summary>
    private void OnCommentEditRequested(object? sender, CommentViewModel comment)
    {
        // The user just placed a note. Reveal its editor without changing the saved preference.
        _viewModel.IsSidebarOpen = true;
        CommentsTab.IsSelected = true;
        Dispatcher.InvokeAsync(
            () =>
            {
                CommentList.ScrollIntoView(comment);
                if (CommentList.ItemContainerGenerator.ContainerFromItem(comment) is ListBoxItem container
                    && FindDescendant<TextBox>(container) is { } editor)
                {
                    editor.Focus();
                }
            },
            DispatcherPriority.Loaded);
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private void OnSignButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        var number = 0;
        foreach (var signature in _viewModel.SavedSignatures)
        {
            var remove = new Button
            {
                Content = ThemeResources.Apply(new TextBlock
                {
                    Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12,
                }, (TextBlock.ForegroundProperty, "TextBrush")),
                Style = (Style)FindResource("ToolbarButton"),
                ToolTip = "Delete this saved signature",
                Margin = new Thickness(12, 0, 0, 0),
            };
            remove.Click += (_, args) =>
            {
                args.Handled = true;
                menu.IsOpen = false;
                _viewModel.DeleteSignatureCommand.Execute(signature);
            };

            var header = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(remove, Dock.Right);
            header.Children.Add(remove);
            // B-057: ink is drawn for paper, so keep a white card behind it; black ink vanished on the dark menu.
            header.Children.Add(new Border
            {
                Background = (Brush)FindResource("PaperBrush"), CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 2, 4, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new Image { Source = signature.Image, Height = 36, MaxWidth = 180, Stretch = Stretch.Uniform },
            });
            var item = new MenuItem { Header = header, Command = _viewModel.PlaceSignatureCommand, CommandParameter = signature };
            AutomationProperties.SetName(item, Loc.F("Saved signature {0}", ++number));
            menu.Items.Add(item);
        }

        if (_viewModel.SavedSignatures.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(new MenuItem { Header = "Create new signature…", Command = _viewModel.NewSignatureCommand });
        menu.IsOpen = true;
        if (menu.IsOpen) RecordOpenedTool("sign");
    }

    private static PlacedItemViewModel? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as PlacedItemViewModel;

    private Canvas? _itemDragCanvas;
    private Point _itemDragPoint;
    private double _rotationPointerStart;
    private double _rotationValueStart;
    private PlacedItemViewModel? _opacityDragItem;

    private Vector ItemPointerDelta()
    {
        var point = Mouse.GetPosition(_itemDragCanvas!);
        var delta = point - _itemDragPoint;
        _itemDragPoint = point;
        return delta;
    }

    private void OnItemDragStarted(object sender, DragStartedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            CommitInPlaceEdits();
            _viewModel.BeginItemDrag(item);
            // Thumb deltas are in its rotated coordinate system. Read the pointer in the
            // stable page canvas instead; its Viewbox also accounts for the current zoom.
            _itemDragCanvas = FindAncestor<Canvas>((DependencyObject)sender);
            _itemDragPoint = Mouse.GetPosition(_itemDragCanvas!);
        }
    }

    private void OnItemMoveDelta(object sender, DragDeltaEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            var delta = ItemPointerDelta();
            _viewModel.MoveItem(item, delta.X, delta.Y);
        }
    }

    private void OnItemResizeDelta(object sender, DragDeltaEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            var delta = ItemPointerDelta();
            MainViewModel.ResizeItem(item, delta.X, delta.Y);
        }
    }

    private void OnItemDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            _viewModel.EndItemDrag(item);
            _itemDragCanvas = null;
        }
    }

    private double ItemPointerAngle(PlacedItemViewModel item)
    {
        var point = Mouse.GetPosition(_itemDragCanvas!);
        return Math.Atan2(point.Y - item.Top - item.Height / 2, point.X - item.Left - item.Width / 2) * 180 / Math.PI;
    }

    private void OnItemRotationStarted(object sender, DragStartedEventArgs e)
    {
        OnItemDragStarted(sender, e);
        if (ItemOf(sender) is { } item)
        {
            _rotationPointerStart = ItemPointerAngle(item);
            _rotationValueStart = item.Rotation;
            item.IsRotating = true;
        }
        e.Handled = true;
    }

    private void OnItemRotationDelta(object sender, DragDeltaEventArgs e)
    {
        if (ItemOf(sender) is { } item)
            _viewModel.RotateItem(item, _rotationValueStart + ItemPointerAngle(item) - _rotationPointerStart,
                (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        e.Handled = true;
    }

    private void OnItemRotationCompleted(object sender, DragCompletedEventArgs e)
    {
        if (ItemOf(sender) is { } item) item.IsRotating = false;
        OnItemDragCompleted(sender, e);
        e.Handled = true;
    }

    private void OnItemRotate90(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            CommitInPlaceEdits();
            _viewModel.RotateItem90(item);
        }
        e.Handled = true;
    }

    private void OnItemOpacityDragStarted(object sender, DragStartedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            _opacityDragItem = item;
            _viewModel.BeginItemOpacityChange(item);
        }
        e.Handled = true;
    }

    private void OnItemOpacityDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_opacityDragItem is { } item) _viewModel.EndItemOpacityChange(item, e.Canceled);
        _opacityDragItem = null;
        e.Handled = true;
    }

    private void OnItemOpacityMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Begin before Slider's move-to-point class handler changes Value.
        if (FindAncestor<Slider>(e.OriginalSource as DependencyObject) is null || ItemOf(sender) is not { } item) return;
        _opacityDragItem = item;
        _viewModel.BeginItemOpacityChange(item);
    }

    // Popup input routes through its logical parent to the page, which would deselect the item.
    // Stop bubbling after Slider/Thumb process the press; leave preview input unhandled.
    private void OnItemOpacityPopupMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnItemActionsLoaded(object sender, RoutedEventArgs e)
    {
        var bar = (StackPanel)sender;
        bar.LayoutUpdated -= ClampItemActions;
        bar.LayoutUpdated += ClampItemActions;
        bar.Unloaded -= OnItemActionsUnloaded;
        bar.Unloaded += OnItemActionsUnloaded;

        void ClampItemActions(object? _, EventArgs args)
        {
            if (!PageScroller.IsVisible || !bar.IsVisible || bar.RenderSize.Width <= 0 || bar.RenderSize.Height <= 0
                || VisualTreeHelper.GetParent(bar) is not FrameworkElement item
                || FindAncestor<ScrollContentPresenter>(item) is not { } viewport
                || bar.RenderTransform is not TransformGroup group
                || group.Children[^1] is not TranslateTransform offset)
            {
                return;
            }

            var itemToViewport = item.TransformToAncestor(viewport);
            if (itemToViewport.Inverse is not { } viewportToItem) return;
            var visible = new Rect(viewport.RenderSize);
            var correction = new Vector();
            if (visible.IntersectsWith(itemToViewport.TransformBounds(new Rect(item.RenderSize))))
            {
                var current = bar.TransformToAncestor(viewport).TransformBounds(new Rect(bar.RenderSize));
                var applied = itemToViewport.Transform(new Point(offset.X, offset.Y)) - itemToViewport.Transform(new Point());
                current.Offset(-applied);
                var delta = ClampItemActionsOffset(current, visible);
                correction = viewportToItem.Transform((Point)delta) - viewportToItem.Transform(new Point());
            }

            if (Math.Abs(offset.X - correction.X) > 0.01) offset.X = correction.X;
            if (Math.Abs(offset.Y - correction.Y) > 0.01) offset.Y = correction.Y;
        }

        void OnItemActionsUnloaded(object _, RoutedEventArgs args)
        {
            bar.LayoutUpdated -= ClampItemActions;
            bar.Unloaded -= OnItemActionsUnloaded;
        }
    }

    internal static Vector ClampItemActionsOffset(Rect bar, Rect viewport) =>
        new(
            Math.Clamp(bar.Left, viewport.Left, Math.Max(viewport.Left, viewport.Right - bar.Width)) - bar.Left,
            Math.Clamp(bar.Top, viewport.Top, Math.Max(viewport.Top, viewport.Bottom - bar.Height)) - bar.Top);

    private void OnItemOpacityMouseUp(object sender, MouseButtonEventArgs e) => FinishItemOpacityChange();

    private void OnItemOpacityLostCapture(object sender, MouseEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Released) FinishItemOpacityChange();
    }

    private void FinishItemOpacityChange()
    {
        if (_opacityDragItem is { } item) _viewModel.EndItemOpacityChange(item);
        _opacityDragItem = null;
    }

    private void OnItemOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider { IsLoaded: true } && ItemOf(sender) is { } item && item.Opacity != e.NewValue)
        {
            _viewModel.ChangeItemOpacity(item, e.NewValue);
        }
    }

    private void OnItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && ItemOf(sender) is { IsText: true } item)
        {
            _viewModel.BeginEditText(item);
            e.Handled = true;
        }
    }

    /// <summary>A text box placed just now is visible from the start, so only Loaded tells that it appeared.</summary>
    private void OnTextEditorLoaded(object sender, RoutedEventArgs e) => FocusTextEditor(sender);

    private void OnTextEditorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => FocusTextEditor(sender);

    private void FocusTextEditor(object sender)
    {
        if (sender is TextBox { IsVisible: true } editor)
        {
            // After the click that placed it has finished, or the page keeps the keyboard.
            Dispatcher.InvokeAsync(
                () =>
                {
                    if (editor.IsVisible)
                    {
                        Keyboard.Focus(editor);
                        editor.CaretIndex = editor.Text.Length;
                    }
                },
                DispatcherPriority.ApplicationIdle);
        }
    }

    private void OnTextEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox editor && !IsMenu(e.NewFocus) && ItemOf(sender) is { } item)
        {
            _viewModel.CommitText(item, editor.Text);
        }
    }

    private void OnTextEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CommitInPlaceEdits();
            e.Handled = true;
        }
    }

    // --- Page tools ----------------------------------------------------------------------------

    // These bindings live on ThumbnailList: text controls retain WPF's own copy/cut/paste commands.
    private void OnPageClipboardCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        var pages = ClipboardTargetPages();
        e.CanExecute = !IsTyping() && (e.Command == ApplicationCommands.Copy ? _viewModel.CanCopyPages && pages.Count > 0
            : e.Command == ApplicationCommands.Cut ? _viewModel.CanCutPages(pages)
            : e.Command == ApplicationCommands.Paste && _viewModel.CanPastePages && _viewModel.PageClipboard.HasContent);
        e.Handled = true;
    }

    private async void OnPageClipboardExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        var model = _viewModel;
        var pages = ClipboardTargetPages(); // Capture before page changes rebuild the selection.
        if (e.Command == ApplicationCommands.Paste)
            await _viewModel.PastePagesAsync((pages.Count > 0 ? pages.Max() : _viewModel.CurrentPageIndex) + 1);
        else if (pages.Count > 0)
            await _viewModel.CopyPagesAsync(pages, cut: e.Command == ApplicationCommands.Cut);
        // RunBusyAsync commits text editors by moving focus to the page. Keep page shortcuts usable.
        if (IsActive && model == _viewModel && !IsTyping()) ThumbnailList.Focus();
    }

    private List<int> ClipboardTargetPages() => ThumbnailList.SelectedItems.Count > 0
        ? ThumbnailList.SelectedItems.OfType<PageViewModel>().Select(p => p.Index).Order().ToList()
        : _viewModel.HasDocument ? [_viewModel.CurrentPageIndex] : [];

    /// <summary>The pages selected in the sidebar, or the current page when at most one is selected.</summary>
    private List<int> TargetPages()
    {
        if (ThumbnailList.SelectedItems.Count > 1)
        {
            return ThumbnailList.SelectedItems.OfType<PageViewModel>().Select(p => p.Index).Order().ToList();
        }

        return _viewModel.HasDocument ? [_viewModel.CurrentPageIndex] : [];
    }

    private async void OnRotateLeft(object sender, RoutedEventArgs e) => await RunOnTargetPages(pages => _viewModel.RotatePagesAsync(pages, -1));

    private async void OnRotateRight(object sender, RoutedEventArgs e) => await RunOnTargetPages(pages => _viewModel.RotatePagesAsync(pages, 1));

    private async void OnDeletePages(object sender, RoutedEventArgs e) => await RunOnTargetPages(_viewModel.DeletePagesAsync);

    private async void OnExtractPages(object sender, RoutedEventArgs e) => await RunOnTargetPages(_viewModel.ExtractPagesAsync);

    private async void OnInsertPages(object sender, RoutedEventArgs e) =>
        await RunOnTargetPages(pages => _viewModel.InsertPagesFromFileAsync(pages.Max() + 1));

    private async void OnInsertBlankPage(object sender, RoutedEventArgs e) =>
        await RunOnTargetPages(_viewModel.InsertBlankPageAsync);

    private async Task RunOnTargetPages(Func<IReadOnlyList<int>, Task> action)
    {
        var pages = TargetPages();
        if (pages.Count > 0)
        {
            CommitInPlaceEdits();
            await action(pages);
        }
    }

    private void OnThumbnailKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            OnDeletePages(sender, e);
            e.Handled = true;
        }
    }

    private void OnEditTabChecked(object sender, RoutedEventArgs e) => _viewModel.CurrentTool = AnnotationTool.EditText;

    private void OnEditTabUnchecked(object sender, RoutedEventArgs e)
    {
        _viewModel.ClearSavedItemSelection();
        _viewModel.ClearTextEditStatus();
        if (_viewModel.CurrentTool == AnnotationTool.EditText)
        {
            _viewModel.CurrentTool = AnnotationTool.Select;
        }
    }

    // A line being edited: focus it when it opens; Enter keeps the change, Escape drops it.
    /// <summary>A new line editor is visible from the start, so only Loaded tells that it appeared.</summary>
    private void OnLineEditorLoaded(object sender, RoutedEventArgs e) => FocusLineEditor(sender);

    private void OnLineEditorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => FocusLineEditor(sender);

    private void FocusLineEditor(object sender)
    {
        if (sender is TextBox { IsVisible: true } box)
        {
            // After the click that opened it has finished, or the page keeps the keyboard and typing goes nowhere.
            Dispatcher.BeginInvoke(() =>
            {
                // Not when another tool was chosen meanwhile (B-046): the editor would keep the keyboard on its own.
                if (box.IsVisible && box.DataContext is TextEditViewModel { IsEditing: true }
                    && _viewModel.CurrentTool == AnnotationTool.EditText)
                {
                    Keyboard.Focus(box);
                    box.SelectAll();
                }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>Enter in the count type name box applies the name (keys would otherwise go to page shortcuts).</summary>
    private void OnCountNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            PageScroller.Focus();
            e.Handled = true;
        }
    }

    private void OnLineEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: TextEditViewModel edit } box || e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        e.Handled = true;
        _viewModel.EndTextEdit(edit, box.Text, cancel: e.Key == Key.Escape, apply: e.Key == Key.Enter);
        PageScroller.Focus();
    }

    private void OnLineEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: TextEditViewModel { IsEditing: true } edit } box && !IsMenu(e.NewFocus))
        {
            _viewModel.EndTextEdit(edit, box.Text, cancel: false);
        }
    }

    private void OnMeasureTabChecked(object sender, RoutedEventArgs e) => _viewModel.CurrentTool = AnnotationTool.MeasureDistance;

    private void OnMeasureTabUnchecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsMeasuring)
        {
            _viewModel.CurrentTool = AnnotationTool.Select;
        }
    }

    private void OnRedactTabChecked(object sender, RoutedEventArgs e) => _viewModel.CurrentTool = AnnotationTool.Redact;

    private void OnRedactTabUnchecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentTool == AnnotationTool.Redact)
        {
            _viewModel.CurrentTool = AnnotationTool.Select;
        }
    }

    /// <summary>The arrow next to Open: recently opened files, newest first.</summary>
    private void OnRecentMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        AddRecentFiles(menu);
        menu.IsOpen = true;
    }

    /// <summary>The File menu (Alt+F): the commands Office users look for first.</summary>
    private void OnFileMenuClick(object sender, RoutedEventArgs e)
    {
        var hasDocument = _viewModel.HasDocument;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "Open…", Command = ApplicationCommands.Open, CommandTarget = this, InputGestureText = "Ctrl+O" });
        var recent = new MenuItem { Header = "Recent files" };
        AddRecentFiles(recent);
        menu.Items.Add(recent);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Save", Command = ApplicationCommands.Save, CommandTarget = this, InputGestureText = "Ctrl+S", IsEnabled = _viewModel.CanSave });
        menu.Items.Add(new MenuItem { Header = "Save a copy…", Command = _viewModel.SaveAsCommand, InputGestureText = "Ctrl+Shift+S", IsEnabled = hasDocument });
        var export = new MenuItem { Header = "Export", IsEnabled = hasDocument };
        foreach (var (header, format) in new[]
        {
            ("Word (.docx)…", Services.ExportFormat.Word), ("Excel (.xlsx)…", Services.ExportFormat.Excel), ("PowerPoint (.pptx)…", Services.ExportFormat.PowerPoint),
            ("Images (PNG)…", Services.ExportFormat.Png), ("Images (JPEG)…", Services.ExportFormat.Jpeg), ("Plain text (.txt)…", Services.ExportFormat.Text),
        })
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await _viewModel.ExportAsync(format);
            export.Items.Add(item);
        }

        menu.Items.Add(export);
        menu.Items.Add(new MenuItem { Header = "Print…", Command = _viewModel.PrintCommand, InputGestureText = "Ctrl+P", IsEnabled = hasDocument });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Protect with password…", Command = _viewModel.ProtectCommand, IsEnabled = hasDocument });
        menu.Items.Add(new MenuItem { Header = "Remove password protection…", Command = _viewModel.RemoveProtectionCommand, IsEnabled = _viewModel.IsProtected });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Close file", Command = _viewModel.CloseCommand, InputGestureText = "Ctrl+W", IsEnabled = hasDocument });
        var reopen = new MenuItem { Header = "Reopen closed file", InputGestureText = "Ctrl+Shift+T", IsEnabled = _closedFiles.Count > 0 };
        reopen.Click += async (_, _) => await ReopenClosedTabAsync();
        menu.Items.Add(reopen);
        menu.IsOpen = true;
    }

    /// <summary>The View menu (Alt+V): page size, sidebar, rulers and moving around.</summary>
    private void OnViewMenuClick(object sender, RoutedEventArgs e)
    {
        var hasDocument = _viewModel.HasDocument;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        var home = new MenuItem { Header = "Start page" };
        home.Click += (_, _) => ShowHome();
        menu.Items.Add(home);
        menu.Items.Add(new MenuItem { Header = "Sidebar (F4)", Command = _viewModel.ToggleSidebarCommand, IsCheckable = true, IsChecked = _viewModel.IsSidebarOpen });
        menu.Items.Add(new MenuItem { Header = "Rulers", Command = _viewModel.ToggleRulersCommand, InputGestureText = "Ctrl+R", IsCheckable = true, IsChecked = _viewModel.ShowRulers, IsEnabled = hasDocument });
        var hand = new MenuItem { Header = "Hand tool", InputGestureText = "H", IsCheckable = true, IsChecked = HandToggle.IsChecked == true, IsEnabled = hasDocument };
        hand.Click += (_, _) => HandToggle.IsChecked = hand.IsChecked;
        menu.Items.Add(hand);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Fit page", Command = _viewModel.FitPageCommand, InputGestureText = "Ctrl+0", IsEnabled = hasDocument });
        menu.Items.Add(new MenuItem { Header = "Fit width", Command = _viewModel.FitWidthCommand, InputGestureText = "Ctrl+2", IsEnabled = hasDocument });
        menu.Items.Add(new MenuItem { Header = "Actual size", Command = _viewModel.ActualSizeCommand, InputGestureText = "Ctrl+1", IsEnabled = hasDocument });
        menu.Items.Add(new MenuItem { Header = "Zoom in", Command = _viewModel.ZoomInCommand, InputGestureText = "Ctrl++", IsEnabled = hasDocument });
        menu.Items.Add(new MenuItem { Header = "Zoom out", Command = _viewModel.ZoomOutCommand, InputGestureText = "Ctrl+-", IsEnabled = hasDocument });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "First page", Command = _viewModel.FirstPageCommand, InputGestureText = "Ctrl+Home", IsEnabled = hasDocument });
        menu.Items.Add(new MenuItem { Header = "Last page", Command = _viewModel.LastPageCommand, InputGestureText = "Ctrl+End", IsEnabled = hasDocument });
        menu.IsOpen = true;
    }

    /// <summary>Recently opened files, newest first, then "Clear the list".</summary>
    private void AddRecentFiles(ItemsControl menu)
    {
        foreach (var file in Services.RecentFiles.Items)
        {
            var item = new MenuItem
            {
                Header = file.Name.Replace("_", "__", StringComparison.Ordinal), // Not an access key.
                ToolTip = file.Path,
                Tag = UiTranslator.KeepText,
                Command = _viewModel.OpenRecentCommand,
                CommandParameter = file.Path,
            };
            AutomationProperties.SetName(item, file.Name);
            menu.Items.Add(item);
        }

        if (menu.Items.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No recent files yet", IsEnabled = false });
        }
        else
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Clear the list (also bookmarks and reading positions)", Command = _viewModel.ClearRecentCommand });
        }
    }

    /// <summary>The rulers' corner: pick the unit (shared with measuring) and the drawing scale.</summary>
    private void OnRulerCornerClick(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "Unit", IsEnabled = false });
        foreach (var unit in _viewModel.MeasureUnits)
        {
            var item = new MenuItem { Header = unit, Tag = UiTranslator.KeepText, IsCheckable = true, IsChecked = unit == _viewModel.MeasureUnit };
            item.Click += (_, _) => _viewModel.MeasureUnit = unit;
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var scales = new MenuItem { Header = "Scale" };
        foreach (var scale in _viewModel.MeasureScales)
        {
            var item = new MenuItem { Header = scale.ToString(), Tag = UiTranslator.KeepText, IsCheckable = true, IsChecked = scale == _viewModel.MeasureScale };
            item.Click += (_, _) => _viewModel.MeasureScale = scale;
            scales.Items.Add(item);
        }

        menu.Items.Add(scales);
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>Everything that can be added to a page, in one place: shortcuts to the tools on the tabs.</summary>
    private void OnInsertMenuClick(object sender, RoutedEventArgs e)
    {
        var open = _viewModel.HasDocument;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };

        MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header, IsEnabled = open };
            item.Click += (_, _) => action();
            return item;
        }

        MenuItem Tool(string header, AnnotationTool tool) => Item(header, () =>
        {
            CommentTab.IsChecked = true;
            _viewModel.ChooseDrawingTool(tool);
        });

        menu.Items.Add(Item("Text", () =>
        {
            FillSignTab.IsChecked = true;
            _viewModel.AddTextCommand.Execute(null);
        }));
        menu.Items.Add(Item("Picture…", () =>
        {
            FillSignTab.IsChecked = true;
            _viewModel.AddPictureCommand.Execute(null);
        }));
        menu.Items.Add(Item("Amount in words…", () => _viewModel.AmountWordsCommand.Execute(null)));
        var symbols = new MenuItem { Header = "Symbol", IsEnabled = open };
        foreach (var symbol in MainViewModel.Symbols)
        {
            var item = new MenuItem { Header = symbol, Tag = UiTranslator.KeepText, FontFamily = new FontFamily(MainViewModel.SymbolFont), FontSize = 16 };
            item.Click += (_, _) => _viewModel.PlaceSymbol(symbol);
            symbols.Items.Add(item);
        }

        menu.Items.Add(symbols);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Sign", () =>
        {
            FillSignTab.IsChecked = true;
            Dispatcher.BeginInvoke(() => OnSignButtonClick(SignButton, new RoutedEventArgs()), DispatcherPriority.Loaded);
        }));
        menu.Items.Add(Item("Digital signature", () => _viewModel.DigitalSignCommand.Execute(null)));
        menu.Items.Add(Item("Rubber stamp", () => _viewModel.StampCommand.Execute(null)));
        menu.Items.Add(Item("Certified copy", () => _viewModel.CertifiedCopyCommand.Execute(null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Tool("Line", AnnotationTool.Line));
        menu.Items.Add(Tool("Arrow", AnnotationTool.Arrow));
        menu.Items.Add(Tool("Rectangle", AnnotationTool.Rectangle));
        menu.Items.Add(Tool("Ellipse", AnnotationTool.Ellipse));
        menu.Items.Add(Tool("Pen", AnnotationTool.Pen));
        menu.Items.Add(Tool("Note", AnnotationTool.Note));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Insert pages from file…", () => OnInsertPages(sender, e)));
        menu.Items.Add(Item("Insert blank page", () => OnInsertBlankPage(sender, e)));
        menu.Items.Add(Item("Watermark, header and page numbers…", () => _viewModel.PageMarksCommand.Execute(null)));
        menu.IsOpen = true;
    }

    private void OnToolsButtonClick(object sender, RoutedEventArgs e) => CreateToolsMenu((UIElement)sender).IsOpen = true;

    internal ContextMenu CreateToolsMenu(UIElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "Combine files…", Command = _viewModel.CombineFilesCommand });
        menu.Items.Add(new MenuItem { Header = "Images to PDF…", Command = _viewModel.ImagesToPdfCommand });
        menu.Items.Add(new MenuItem { Header = Loc.T("Scan to PDF…"), Command = _viewModel.ScanToPdfCommand });
        menu.Items.Add(new MenuItem { Header = "e-Tax Invoice…", Command = _viewModel.ETaxInvoiceCommand });
        menu.Items.Add(new MenuItem { Header = "Process many files…", Command = _viewModel.BatchCommand });
        menu.Items.Add(new MenuItem { Header = Loc.T("Convert scanned documents…"), Command = _viewModel.ConvertScanCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Split this PDF…", Command = _viewModel.SplitCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Compress this PDF…", Command = _viewModel.CompressCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Save as PDF/A (for archiving)…", Command = _viewModel.SaveAsPdfACommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Watermark, header and page numbers…", Command = _viewModel.PageMarksCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Export to Word, Excel or images…", Command = _viewModel.ExportCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Recognize text (OCR)…", Command = _viewModel.RecognizeTextCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Clean up scan (straighten, edges, blank pages)…", Command = _viewModel.CleanUpScanCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Compare with another version…", Command = _viewModel.CompareCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Protect with password…", Command = _viewModel.ProtectCommand, IsEnabled = _viewModel.HasDocument });
        menu.Items.Add(new MenuItem { Header = "Remove password protection…", Command = _viewModel.RemoveProtectionCommand, IsEnabled = _viewModel.IsProtected });
        return menu;
    }

    private void OnSettingsButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };

        // Written in both languages (and never translated) so it can be found whichever is shown.
        var language = new MenuItem { Header = "Language / ภาษา", Tag = UiTranslator.KeepText };
        foreach (var (code, name) in new[] { (Loc.English, "English"), (Loc.Thai, "ไทย (Thai)") })
        {
            language.Items.Add(new MenuItem
            {
                Header = name,
                Tag = UiTranslator.KeepText,
                IsCheckable = true,
                IsChecked = Loc.Language == code,
                Command = _viewModel.SetLanguageCommand,
                CommandParameter = code,
            });
        }

        menu.Items.Add(language);
        if (Application.Current is App { Themes: { } themes }) menu.Items.Add(CreateThemeMenu(themes));
        if (!Services.PackageIdentity.Current.UsesStoreUpdates)
            menu.Items.Add(new MenuItem { Header = "Updates…", Command = _viewModel.ShowUpdatesCommand });
        menu.Items.Add(new MenuItem { Header = "Privacy and safety…", Command = _viewModel.ShowPrivacyCommand });
        menu.IsOpen = true;
    }

    internal static MenuItem CreateThemeMenu(Services.ThemeManager themes, string? settingsPath = null)
    {
        var menu = new MenuItem { Header = Loc.T("Theme") };
        foreach (var (code, label) in new[] { ("system", "Follow system"), ("light", "Light"), ("dark", "Dark") })
        {
            var item = new MenuItem
            {
                Header = Loc.T(label), IsCheckable = true, IsChecked = themes.Preference == code,
                CommandParameter = code,
            };
            item.Click += (_, _) =>
            {
                themes.Apply(code);
                Services.AppSettings.Update(s => s.Theme = code, settingsPath);
                foreach (MenuItem choice in menu.Items) choice.IsChecked = Equals(choice.CommandParameter, code);
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    private void OnHelpButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        var guide = new MenuItem { Header = "User guide", InputGestureText = "F1" };
        guide.Click += async (_, _) => await OpenUserGuideAsync();
        menu.Items.Add(guide);
        var shortcuts = new MenuItem { Header = "Keyboard shortcuts…" };
        shortcuts.Click += (_, _) => new Views.ShortcutsDialog { Owner = this }.ShowDialog();
        menu.Items.Add(shortcuts);
        menu.Items.Add(LinkItem("Common questions (website)", Services.Feedback.WebsiteUrl + "#faq"));
        menu.Items.Add(new MenuItem { Header = "Suggestions and problems…", Command = _viewModel.ShowFeedbackCommand });
        var copyReport = new MenuItem { Header = "Copy info for problem report" };
        copyReport.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(Services.ProblemReport.Build(_viewModel.AppVersion, null, null, App.LogFolder, DateTime.Now));
            }
            catch (Exception)
            {
                new Services.DialogService().ShowInfo(Loc.T("Could not copy. Try again."));
                return;
            }
            new Services.DialogService().ShowInfo(Loc.T("Copied"));
        };
        menu.Items.Add(copyReport);
        var support = new MenuItem { Header = Loc.T("Support the developer…") };
        support.Click += (_, _) =>
        {
            // The Store build opens the website instead of the support window.
            var target = Services.Feedback.SupportTarget(Services.PackageIdentity.IsStoreBuild, Loc.IsThai);
            if (target is null) new Views.SupportDialog { Owner = this }.ShowDialog();
            else Services.Feedback.TryOpen(this, target);
        };
        menu.Items.Add(support);

        var privacy = new MenuItem { Header = Loc.T("Privacy policy") };
        privacy.Click += (_, _) => new Views.PrivacyPolicyDialog { Owner = this }.ShowDialog();
        menu.Items.Add(privacy);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "About YRK PDF…", Command = _viewModel.ShowAboutCommand });
        menu.IsOpen = true;

        MenuItem LinkItem(string header, string url)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => Services.Feedback.TryOpen(this, url);
            return item;
        }
    }

    /// <summary>The user guide (a PDF next to the program, in the program's language), opened in a tab of its own, at a chapter when one is named.</summary>
    public async Task OpenUserGuideAsync(string? chapter = null)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Guide", Loc.IsThai ? "YRK-PDF-Guide-th.pdf" : "YRK-PDF-Guide-en.pdf");
        if (!File.Exists(path))
        {
            Services.Feedback.TryOpen(this, Services.Feedback.WebsiteUrl);
            return;
        }

        await OpenInTabAsync(path);
        if (chapter is null)
            return;

        var tab = _viewModel;
        // Let the queued tab restore and Fit Width layout set the viewport before computing the chapter offset.
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (tab == _viewModel && string.Equals(tab.DocumentPath, path, StringComparison.OrdinalIgnoreCase))
            await tab.GoToNamedDestinationAsync(chapter);
    }

    // Drag a thumbnail to move pages. The data names the dragged page indices.
    private const string PageDragFormat = "YrkPdfStudio.Pages";
    private Point? _thumbnailDragStart;

    private void OnThumbnailMouseDown(object sender, MouseButtonEventArgs e) =>
        _thumbnailDragStart = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null ? null : e.GetPosition(ThumbnailList);

    private void OnThumbnailMouseMove(object sender, MouseEventArgs e)
    {
        if (_thumbnailDragStart is not { } start || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var delta = e.GetPosition(ThumbnailList) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _thumbnailDragStart = null;
        var pages = ThumbnailList.SelectedItems.OfType<PageViewModel>().Select(p => p.Index).Order().ToArray();
        if (pages.Length > 0)
        {
            DragDrop.DoDragDrop(ThumbnailList, new DataObject(PageDragFormat, pages), DragDropEffects.Move);
        }
    }

    private void OnThumbnailDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PageDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnThumbnailDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(PageDragFormat) is not int[] pages)
        {
            return;
        }

        e.Handled = true;

        // Insert before the page under the pointer, or after it when dropped on its lower half.
        var insertAt = _viewModel.Pages.Count;
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { DataContext: PageViewModel target } item)
        {
            insertAt = e.GetPosition(item).Y < item.ActualHeight / 2 ? target.Index : target.Index + 1;
        }

        var destination = insertAt - pages.Count(p => p < insertAt);
        await _viewModel.MovePagesAsync(pages, destination);
    }

    private static T? FindAncestor<T>(DependencyObject? element)
        where T : DependencyObject
    {
        while (element is not null and not T)
        {
            element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return element as T;
    }

    // --- Drag and drop -----------------------------------------------------------------------

    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        if (GetDroppedPdf(e.Data) is not null || GetDroppedPicture(e.Data) is not null)
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            SetHomeDropActive(true);
        }
    }

    private async void OnPreviewDrop(object sender, DragEventArgs e)
    {
        SetHomeDropActive(false);
        if (GetDroppedPicture(e.Data) is { } picture)
        {
            e.Handled = true;
            Activate();
            _viewModel.PlacePictureFile(picture);
            return;
        }

        var paths = GetDroppedFiles(e.Data);
        if (paths.Count > 0)
        {
            e.Handled = true;
            Activate();
            await OpenManyInTabsAsync(paths);
        }
    }

    private static string? GetDroppedPdf(IDataObject data) => GetDroppedFiles(data).FirstOrDefault();

    /// <summary>A picture file dropped on an open document (when there is nothing to open among the files).</summary>
    private string? GetDroppedPicture(IDataObject data) =>
        _viewModel.HasDocument && GetDroppedFiles(data).Count == 0 && data.GetData(DataFormats.FileDrop) is string[] files
            ? files.FirstOrDefault(Imaging.PictureImaging.IsPicture)
            : null;

    private static List<string> GetDroppedFiles(IDataObject data) =>
        data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(file => MainViewModel.CanOpen(file)).ToList()
            : [];
}
