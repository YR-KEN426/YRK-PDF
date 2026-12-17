using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Yrk.PdfStudio.App.ViewModels;

namespace Yrk.PdfStudio.App;

public partial class MainWindow
{
    private void OnSnapshotSaveFinished(object? sender, EventArgs e)
    {
        if (_viewModel is not { ShowsDocument: true, CurrentTool: AnnotationTool.Snapshot }) return;
        FocusManager.SetFocusedElement(this, PageScroller);
        PageScroller.Focus();
    }

    private void OnSnapshotToolChanged(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null) return;
        if (((ToggleButton)sender).IsChecked == true)
        {
            HandToggle.IsChecked = false;
            _viewModel.CurrentTool = AnnotationTool.Snapshot;
        }
        else if (_viewModel.CurrentTool == AnnotationTool.Snapshot)
        {
            _viewModel.CurrentTool = AnnotationTool.Select;
        }
    }

    // Preview routing also works over interactive page children such as links and form controls.
    private void OnSnapshotPageMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.CurrentTool != AnnotationTool.Snapshot || e.ChangedButton != MouseButton.Left
            || sender is not FrameworkElement { DataContext: PageViewModel model } page
            || page.ActualWidth <= 0 || page.ActualHeight <= 0)
            return;

        e.Handled = true;
        if (!_viewModel.BeginPageGesture(model, Relative(page, e))) return;
        PageScroller.Focus();
        _gesturePage = page;
        if (!page.CaptureMouse())
        {
            _gesturePage = null;
            _viewModel.CancelPageGesture();
        }
    }

    private void OnSnapshotOverlayLayoutUpdated(object? sender, EventArgs e)
    {
        if (_viewModel is not { ShowsDocument: true, SnapshotSelection: { } selection }
            || PageItems.ItemContainerGenerator.ContainerFromItem(selection.Page) is not FrameworkElement container
            || FindAncestor<ScrollContentPresenter>(container) is not { } viewport)
        {
            SetSnapshotOverlayVisible(false);
            return;
        }

        var page = selection.Page;
        var bounds = selection.Bounds;
        var area = new Rect(container.TranslatePoint(new Point(bounds.X * page.DisplayWidth, bounds.Y * page.DisplayHeight), SnapshotOverlay),
            new Size(bounds.Width * page.DisplayWidth, bounds.Height * page.DisplayHeight));
        var visible = new Rect(viewport.TranslatePoint(new Point(), SnapshotOverlay), viewport.RenderSize);
        area.Intersect(visible);
        if (area.IsEmpty || area.Width == 0 || area.Height == 0)
        {
            SetSnapshotOverlayVisible(false);
            return;
        }

        SetSnapshotOverlayVisible(true);
        SnapshotOutline.Width = area.Width;
        SnapshotOutline.Height = area.Height;
        Canvas.SetLeft(SnapshotOutline, area.X);
        Canvas.SetTop(SnapshotOutline, area.Y);
        SnapshotActions.MaxWidth = visible.Width;

        const double gap = 6;
        var barSize = SnapshotActions.RenderSize;
        var below = area.Bottom + gap;
        var bar = new Rect(new Point(area.Left, below + barSize.Height <= visible.Bottom ? below : area.Top - gap - barSize.Height), barSize);
        bar.Offset(ClampItemActionsOffset(bar, visible));
        Canvas.SetLeft(SnapshotActions, bar.X);
        Canvas.SetTop(SnapshotActions, bar.Y);
    }

    private void SetSnapshotOverlayVisible(bool visible) =>
        SnapshotOutline.Visibility = SnapshotActions.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
}
