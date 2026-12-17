using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Security;

namespace Yrk.PdfStudio.App.ViewModels;

public sealed partial class MainViewModel
{
    internal sealed record SnapshotArea(PageViewModel Page, NormalizedRect Bounds);
    private SnapshotArea? _snapshotSelection;
    internal SnapshotArea? SnapshotSelection
    {
        get => _snapshotSelection;
        private set => SetProperty(ref _snapshotSelection, value);
    }

    internal Action<BitmapSource> WriteSnapshotToClipboard { private get; set; } = PdfSnapshot.Copy;
    internal event EventHandler? SnapshotSaveFinished;

    private int _snapshotDpi = 200;
    private IAsyncRelayCommand? _copySnapshotCommand;
    private IAsyncRelayCommand? _saveSnapshotCommand;

    public static IReadOnlyList<int> SnapshotResolutions { get; } = [150, 200, 300];
    public int SnapshotDpi
    {
        get => _snapshotDpi;
        set
        {
            if (SnapshotResolutions.Contains(value)) SetProperty(ref _snapshotDpi, value);
        }
    }

    public IAsyncRelayCommand CopySnapshotCommand =>
        _copySnapshotCommand ??= new AsyncRelayCommand(() => OutputSnapshotAsync(save: false));
    public IAsyncRelayCommand SaveSnapshotCommand =>
        _saveSnapshotCommand ??= new AsyncRelayCommand(() => OutputSnapshotAsync(save: true));

    private bool BeginSnapshotGesture(PageViewModel page, NormalizedPoint point)
    {
        if (_document is null || IsBusy || !Pages.Contains(page)) return false;
        CancelPageGesture();
        ClearSnapshot();
        ClearTextSelection();
        point = ClipToPage(point);
        _gesture = new Gesture(page, point, [point]);
        return true;
    }

    private static void UpdateSnapshotGesture(Gesture gesture, NormalizedPoint point) =>
        gesture.Page.SetThemedPreview(new RectangleGeometry(ToPoints(gesture.Page, gesture.Start, ClipToPage(point))),
            SelectionFill, "AccentBrush", 1);

    private static NormalizedPoint ClipToPage(NormalizedPoint point) =>
        new(Math.Clamp(point.X, 0, 1), Math.Clamp(point.Y, 0, 1));

    private Task EndSnapshotGesture(Gesture gesture, NormalizedPoint point)
    {
        var bounds = Normalize(gesture.Start, ClipToPage(point));
        if (bounds.Width <= 0 || bounds.Height <= 0 || !Pages.Contains(gesture.Page))
            return Task.CompletedTask;

        SnapshotSelection = new(gesture.Page, bounds);
        return CopySnapshotCommand.ExecuteAsync(null);
    }

    private void ClearSnapshot() => SnapshotSelection = null;

    private async Task OutputSnapshotAsync(bool save)
    {
        if (IsBusy || _document is not { } document || SnapshotSelection is not { } selection
            || !Pages.Contains(selection.Page)) return;

        var dpi = SnapshotDpi;
        var startedInActiveTab = IsActiveTab;
        var saveDialogClosed = false;
        IsBusy = true;
        try
        {
            if (!await EnsureAllowedAsync(PdfPermissions.Copy, "copy part of a page as an image", reopenAsOwner: false))
            {
                StatusMessage = "The document does not allow copying an image.";
                return;
            }

            if (!StillSelected()) return;

            string? path = null;
            var overwrite = false;
            if (save)
            {
                var source = GetSaveSourcePath(document);
                path = _dialogs.PickSaveFile(PdfSnapshot.DefaultFileName(source, selection.Page.Index),
                    Path.GetDirectoryName(source), "Save as PNG…", "PNG image (*.png)|*.png", ".png");
                saveDialogClosed = true;
                if (path is null || !StillSelected()) return;
                path = Path.GetFullPath(path);
                if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(path, Path.GetFullPath(document.FilePath), StringComparison.OrdinalIgnoreCase))
                {
                    StatusMessage = "Choose a file name ending in .png.";
                    return;
                }

                overwrite = File.Exists(path); // The system dialog already prompted for an existing target.
            }

            var page = selection.Page;
            var masks = _redactionMarks.Where(mark => mark.Page == page).Select(mark => mark.Bounds).ToArray();
            var image = await PdfSnapshot.RenderAsync(document, page.Index, selection.Bounds, dpi, masks);
            if (!StillSelected()) return;

            if (path is null)
                WriteSnapshotToClipboard(image);
            else
                await Task.Run(() => PdfSnapshot.SavePng(image, path, overwrite));

            var status = path is null ? Loc.T("Image copied") : Loc.F("Saved {0}", Path.GetFileName(path));
            StatusMessage = HasUnsavedOverlays ? status + " " + Loc.T("Unsaved placements are omitted.") : status;
        }
        catch (PdfSnapshot.AreaTooLargeException)
        {
            StatusMessage = "Snapshot is too large. Select a smaller area or lower the resolution.";
        }
        catch (Exception ex) when (ex is PdfException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or ExternalException or NotSupportedException or OverflowException)
        {
            App.LogMessage("Snapshot failed: " + ex.Message);
            StatusMessage = save ? "Could not save the PNG." : "Could not copy the image.";
        }
        finally
        {
            IsBusy = false;
            // The document area is disabled while Snapshot output is running.
            if (saveDialogClosed) SnapshotSaveFinished?.Invoke(this, EventArgs.Empty);
        }

        bool StillSelected() => ReferenceEquals(_document, document) && SnapshotSelection == selection
            && Pages.Contains(selection.Page) && (!startedInActiveTab || IsActiveTab);
    }
}
