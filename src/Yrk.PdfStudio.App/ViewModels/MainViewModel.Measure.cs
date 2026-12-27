using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Measure;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>
/// Measuring distances, perimeters and areas at the drawing's scale. The scale comes from the PDF when it
/// has one (CAD exports and converted drawings), from a preset ratio, or from calibrating on a known length.
/// </summary>
public sealed partial class MainViewModel
{
    private const double PaperMillimetresPerPoint = 25.4 / 72;
    private static readonly int[] PresetRatios = [1, 2, 5, 10, 20, 25, 50, 75, 100, 200, 250, 500, 1000];
    private static readonly PdfColor MeasureColor = new(232, 89, 12);
    private const string CalibratedName = "Calibrated";

    private readonly List<MeasurementViewModel> _measurements = [];
    private PageViewModel? _draftPage;
    private readonly List<NormalizedPoint> _draftPoints = [];
    private MeasureScaleOption? _measureScale; // Null until one is chosen: the first in the list.
    private string _measureUnit = Measurement.Millimetres(SharedSettings.MeasureUnit) is not null ? SharedSettings.MeasureUnit : "mm";
    private string _measureResult = string.Empty;
    private IRelayCommand? _finishMeasurementCommand;
    private IRelayCommand? _clearMeasurementsCommand;
    private IRelayCommand? _copyMeasurementCommand;
    private IAsyncRelayCommand? _addMeasurementsCommand;

    public ObservableCollection<MeasureScaleOption> MeasureScales { get; } = CreateScales();

    public IReadOnlyList<string> MeasureUnits { get; } = Measurement.Units.Select(u => u.Unit).ToList();

    public MeasureScaleOption MeasureScale
    {
        get => _measureScale ?? MeasureScales[0];
        set
        {
            if (SetProperty(ref _measureScale, value)) RefreshReferenceResult();
        }
    }

    /// <summary>The unit for measuring and the rulers; remembered for next time.</summary>
    public string MeasureUnit
    {
        get => _measureUnit;
        set
        {
            if (SetProperty(ref _measureUnit, value) && Measurement.Millimetres(value) is not null)
            {
                SharedSettings.MeasureUnit = value;
                SharedSettings.Save();
                RefreshReferenceResult();
            }
        }
    }

    /// <summary>The latest result, or a hint for the current tool.</summary>
    public string MeasureResult
    {
        get => _measureResult;
        private set => SetProperty(ref _measureResult, Loc.T(value));
    }

    public bool HasMeasurements => _measurements.Count > 0;

    /// <summary>PDF points per screen DIP: keeps overlay lines and labels the same size at any zoom.</summary>
    public double OverlayUnit => 1 / (PointsToDips * _zoom);

    /// <summary>Measurement line thickness in PDF points (1.5 screen DIPs).</summary>
    public double MeasureStroke => 1.5 * OverlayUnit;

    public bool IsMeasuring => IsMeasureTool(CurrentTool);

    public IRelayCommand FinishMeasurementCommand => _finishMeasurementCommand ??= new RelayCommand(FinishMeasurement);

    public IRelayCommand ClearMeasurementsCommand => _clearMeasurementsCommand ??= new RelayCommand(ClearMeasurements);

    public IRelayCommand CopyMeasurementCommand => _copyMeasurementCommand ??= new RelayCommand(() =>
    {
        if (_measurements.Count > 0)
        {
            Clipboard.SetText(_measurements[^1].Result);
            StatusMessage = "Copied " + _measurements[^1].Result;
        }
    });

    public IAsyncRelayCommand AddMeasurementsCommand => _addMeasurementsCommand ??= new AsyncRelayCommand(AddMeasurementsToDocumentAsync);

    private static bool IsMeasureTool(AnnotationTool tool) =>
        tool is AnnotationTool.MeasureDistance or AnnotationTool.MeasurePerimeter or AnnotationTool.MeasureArea or AnnotationTool.Calibrate or AnnotationTool.MeasureOrigin or AnnotationTool.Count;

    // --- Gestures ---------------------------------------------------------------------------

    /// <summary>Drag preview for distance and calibration.</summary>
    private async void UpdateMeasureDrag(Gesture gesture, NormalizedPoint point)
    {
        point = Pick(gesture.Page, gesture.Start, point);
        ShowReferenceResult(gesture.Page, point);
        gesture.Page.SetPreview(Polyline(gesture.Page, [gesture.Start, point]), null, MeasureBrush, 1.5 * OverlayUnit);
        if (CurrentTool == AnnotationTool.MeasureDistance)
        {
            MeasureResult = await DescribeAsync(gesture.Page, MeasureKind.Distance, [gesture.Start, point]);
        }
    }

    private async Task EndMeasureGestureAsync(PageViewModel page, NormalizedPoint start, NormalizedPoint end, bool isClick)
    {
        var pressed = _pressedMeasurement;
        _pressedMeasurement = null;
        if (isClick && pressed is not null)
        {
            SelectMeasurement(pressed);
            return;
        }

        SelectMeasurement(null);
        switch (CurrentTool)
        {
            case AnnotationTool.MeasureDistance when !isClick:
                end = Pick(page, start, end);
                ClearSnapMarker();
                await AddMeasurementAsync(page, MeasureKind.Distance, [start, end]);
                break;

            case AnnotationTool.Calibrate when !isClick:
                end = Pick(page, start, end);
                ClearSnapMarker();
                Calibrate(page, start, end);
                break;

            case AnnotationTool.MeasurePerimeter or AnnotationTool.MeasureArea when isClick:
                if (_draftPage != page)
                {
                    _draftPage?.ClearPreview();
                    _draftPoints.Clear();
                    _draftPage = page;
                }

                end = _draftPoints.Count > 0 ? Pick(page, _draftPoints[^1], end) : Snap(page, end);
                _draftPoints.Add(end);
                await UpdateDraftAsync(end);
                break;
        }
    }

    /// <summary>Called by the view as the mouse moves over a page without a button pressed.</summary>
    public async void HoverPage(PageViewModel page, NormalizedPoint point)
    {
        if (!IsMeasuring || IsCounting)
        {
            if (IsCounting) ShowReferenceResult(page, point);
            return;
        }

        var drafting = _draftPage == page && _draftPoints.Count > 0 && CurrentTool is AnnotationTool.MeasurePerimeter or AnnotationTool.MeasureArea;
        point = drafting ? Pick(page, _draftPoints[^1], point) : Snap(page, point); // Shows the snap marker too.
        ShowSnapHint(page);
        ShowReferenceResult(page, point);
        if (drafting)
        {
            await UpdateDraftAsync(point);
        }
    }

    // --- Snapping ---------------------------------------------------------------------------

    private const double SnapRadiusDips = 10;
    private readonly Dictionary<PageViewModel, Task<PdfSnapIndex?>> _snapIndexes = [];
    private PageViewModel? _snapMarkerPage;
    private CancellationTokenSource? _snapCancellation;
    private bool _snapEnabled = true;

    /// <summary>Enable point and direction snapping near the cursor.</summary>
    public bool SnapEnabled
    {
        get => _snapEnabled;
        set
        {
            if (SetProperty(ref _snapEnabled, value) && !value)
            {
                ClearSnapMarker();
                ShowSnapHint(null);
            }
        }
    }

    /// <summary>The next point of a line from <paramref name="from"/>: Shift keeps 45° steps, otherwise it snaps.</summary>
    private NormalizedPoint Pick(PageViewModel page, NormalizedPoint from, NormalizedPoint point)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            ClearSnapMarker();
            return Constrain(page, from, point);
        }

        return Snap(page, point, CurrentTool == AnnotationTool.MeasureDistance ? from : null);
    }

    /// <summary>The nearest snap point within a few screen pixels, or the point itself (the index loads in the background).</summary>
    internal NormalizedPoint Snap(PageViewModel page, NormalizedPoint point, NormalizedPoint? from = null)
    {
        if (!_snapEnabled || (Keyboard.Modifiers & ModifierKeys.Shift) != 0 || _document is not { } document)
        {
            ClearSnapMarker();
            return point;
        }

        if (!_snapIndexes.TryGetValue(page, out var loading))
        {
            _snapIndexes[page] = loading = LoadSnapIndexAsync(document, page, (_snapCancellation ??= new()).Token);
        }

        var radius = SnapRadiusDips / (PointsToDips * _zoom);
        if (loading is not { IsCompletedSuccessfully: true, Result: { } index } || index.Nearest(point.X, point.Y, radius, from is { } start ? (start.X, start.Y) : null) is not { } hit)
        {
            ClearSnapMarker();
            return point;
        }

        ShowSnapMarker(page, hit);
        return new NormalizedPoint(hit.X, hit.Y);
    }

    private string? _snapHint;

    /// <summary>Says when Snap is on but the page, such as a scan, has nothing to snap to. A result or another hint stays.</summary>
    private void ShowSnapHint(PageViewModel? page)
    {
        var empty = page is not null && _snapEnabled && _snapIndexes.TryGetValue(page, out var loading)
            && loading is { IsCompletedSuccessfully: true, Result.IsEmpty: true };
        if (empty && _measureResult.Length == 0)
        {
            MeasureResult = "This page has no lines to snap to.";
            _snapHint = _measureResult;
        }
        else if (!empty && _snapHint is not null && _measureResult == _snapHint)
        {
            MeasureResult = string.Empty;
        }
    }

    private static async Task<PdfSnapIndex?> LoadSnapIndexAsync(IPdfDocument document, PageViewModel page, CancellationToken token)
    {
        try
        {
            var points = await document.GetSnapPointsAsync(page.Index, token);
            return await Task.Run(() => new PdfSnapIndex(points, page.WidthPoints, page.HeightPoints, token), token);
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException or OperationCanceledException)
        {
            return null;
        }
    }

    private void ShowSnapMarker(PageViewModel page, PdfSnapPoint hit)
    {
        if (_snapMarkerPage is { } previous && previous != page)
        {
            previous.SetSnapMarker(null, 0);
        }

        var size = 5 * OverlayUnit;
        var center = new Point(hit.X * page.WidthPoints, hit.Y * page.HeightPoints);
        Point At(double x, double y) => new(center.X + x * size, center.Y + y * size);
        static PathFigure Stroke(Point a, Point b) => new(a, [new LineSegment(b, true)], false);
        Geometry marker = hit.Kind switch
        {
            PdfSnapKind.End => new RectangleGeometry(new Rect(At(-1, -1), At(1, 1))),
            PdfSnapKind.Intersection => new PathGeometry([Stroke(At(-1, -1), At(1, 1)), Stroke(At(-1, 1), At(1, -1))]),
            PdfSnapKind.Perpendicular => new PathGeometry([Stroke(At(0, -1), At(0, 1)), Stroke(At(-1, 1), At(1, 1))]),
            PdfSnapKind.Parallel => new PathGeometry([Stroke(At(-1, 1), At(0, -1)), Stroke(At(0, 1), At(1, -1))]),
            _ => new PathGeometry([new PathFigure(At(0, -1), [new PolyLineSegment([At(1, 1), At(-1, 1)], true)], true)]),
        };
        page.SetSnapMarker(marker, 1.5 * OverlayUnit);
        _snapMarkerPage = page;
    }

    private void ClearSnapMarker()
    {
        _snapMarkerPage?.SetSnapMarker(null, 0);
        _snapMarkerPage = null;
    }

    /// <summary>Snap points belong to one version of the pages: forget them when the document changes.</summary>
    private void ClearSnapIndexes()
    {
        ClearSnapMarker();
        _snapCancellation?.Cancel();
        _snapCancellation?.Dispose();
        _snapCancellation = null;
        _snapIndexes.Clear();
    }

    private async Task UpdateDraftAsync(NormalizedPoint cursor)
    {
        if (_draftPage is not { } page)
        {
            return;
        }

        var points = _draftPoints.Append(cursor).ToList();
        var area = CurrentTool == AnnotationTool.MeasureArea;
        page.SetPreview(Polyline(page, area ? [.. points, points[0]] : points), area ? MeasureFill : null, MeasureBrush, 1.5 * OverlayUnit);
        MeasureResult = await DescribeAsync(page, area ? MeasureKind.Area : MeasureKind.Perimeter, points) + Loc.T("  ·  double-click or Enter to finish");
    }

    private async void FinishMeasurement()
    {
        if (_draftPage is not { } page || _draftPoints.Count < 2)
        {
            return;
        }

        var kind = CurrentTool == AnnotationTool.MeasureArea ? MeasureKind.Area : MeasureKind.Perimeter;
        var points = _draftPoints.ToList();
        CancelMeasurementDraft();
        if (kind == MeasureKind.Area && points.Count < 3)
        {
            return;
        }

        await AddMeasurementAsync(page, kind, points);
    }

    private void CancelMeasurementDraft()
    {
        ClearSnapMarker();
        CancelDraftOnly();
        SelectMeasurement(null);
    }

    private void CancelDraftOnly()
    {
        _draftPage?.ClearPreview();
        _draftPage = null;
        _draftPoints.Clear();
    }

    /// <summary>With Shift held, the line from the previous point snaps to multiples of 45°.</summary>
    private static NormalizedPoint Constrain(PageViewModel page, NormalizedPoint from, NormalizedPoint to)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            return to;
        }

        var dx = (to.X - from.X) * page.WidthPoints;
        var dy = (to.Y - from.Y) * page.HeightPoints;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        var angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
        return new NormalizedPoint(from.X + (Math.Cos(angle) * length / page.WidthPoints), from.Y + (Math.Sin(angle) * length / page.HeightPoints));
    }

    // --- Results ----------------------------------------------------------------------------

    private async Task AddMeasurementAsync(PageViewModel page, MeasureKind kind, IReadOnlyList<NormalizedPoint> points)
    {
        page.ClearPreview();
        var result = await DescribeAsync(page, kind, points);
        var measurement = new MeasurementViewModel(page, kind, points, result);
        AttachMeasurement(measurement);
        _undo.Push(() => DetachMeasurement(measurement), () => AttachMeasurement(measurement));
        MeasureResult = result;
    }

    // --- Selecting, correcting and deleting ---------------------------------------------------

    /// <summary>How near (screen DIPs) a press must be to a corner handle to drag it.</summary>
    private const double HandleHitRadiusDips = 8;

    private MeasurementViewModel? _selectedMeasurement;
    private MeasurementViewModel? _pressedMeasurement;
    private MeasureEdit? _measureEdit;

    /// <summary>
    /// A press with a measure tool: on a corner of the selected measurement it starts dragging that corner,
    /// on a result label it may select that measurement (if the press turns out to be a click).
    /// </summary>
    private void BeginMeasureGesture(PageViewModel page, NormalizedPoint point)
    {
        _measureEdit = null;
        _pressedMeasurement = null;
        _pressedReference = _draggingReference = false;
        if (_draftPoints.Count > 0)
        {
            return; // Clicks add points to the shape being drawn.
        }

        // A new reference point may go exactly on a corner.
        if (CurrentTool != AnnotationTool.MeasureOrigin && _selectedMeasurement is { } selected && selected.Page == page && HandleAt(selected, point) is { } index)
        {
            _measureEdit = new MeasureEdit(selected, index, selected.Points, selected.Result);
            return;
        }

        if (PressReference(page, point))
        {
            return;
        }

        _pressedMeasurement = MeasurementAt(page, point);
    }

    private async void UpdateMeasureEdit(MeasureEdit edit, NormalizedPoint point)
    {
        var measurement = edit.Measurement;
        var page = measurement.Page;
        var neighbour = edit.Index > 0 ? measurement.Points[edit.Index - 1] : measurement.Points[1];
        point = Pick(page, neighbour, point);
        ShowReferenceResult(page, point);
        var points = measurement.Points.ToList();
        points[edit.Index] = point;
        measurement.Points = points;
        var result = await DescribeAsync(page, measurement.Kind, points);
        if (ReferenceEquals(measurement.Points, points))
        {
            measurement.Result = result; // Not when a later move has already replaced the points.
            MeasureResult = result;
        }
    }

    private async Task EndMeasureEditAsync(MeasureEdit edit)
    {
        ClearSnapMarker();
        var measurement = edit.Measurement;
        var after = measurement.Points;
        if (after.SequenceEqual(edit.Points))
        {
            return;
        }

        var result = await DescribeAsync(measurement.Page, measurement.Kind, after);
        measurement.Result = result;
        MeasureResult = result;
        _undo.Push(
            () => SetMeasurement(measurement, edit.Points, edit.Result),
            () => SetMeasurement(measurement, after, result));
    }

    private void CancelMeasureEdit()
    {
        if (_measureEdit is { } edit)
        {
            _measureEdit = null;
            SetMeasurement(edit.Measurement, edit.Points, edit.Result);
        }
    }

    private static void SetMeasurement(MeasurementViewModel measurement, IReadOnlyList<NormalizedPoint> points, string result)
    {
        measurement.Points = points;
        measurement.Result = result;
    }

    private void SelectMeasurement(MeasurementViewModel? measurement)
    {
        SelectReference(false);
        if (_selectedMeasurement == measurement)
        {
            return;
        }

        if (_selectedMeasurement is { } previous)
        {
            previous.IsSelected = false;
        }

        _selectedMeasurement = measurement;
        if (measurement is not null)
        {
            measurement.IsSelected = true;
            MeasureResult = measurement.Result + Loc.T("  ·  drag a corner to correct it, Delete removes it");
        }
    }

    /// <summary>The corner of <paramref name="measurement"/> under the point, if any.</summary>
    private int? HandleAt(MeasurementViewModel measurement, NormalizedPoint point)
    {
        var page = measurement.Page;
        var radius = HandleHitRadiusDips * OverlayUnit;
        int? best = null;
        var bestDistance = radius;
        for (var i = 0; i < measurement.Points.Count; i++)
        {
            var corner = measurement.Points[i];
            var distance = Math.Sqrt(Math.Pow((corner.X - point.X) * page.WidthPoints, 2) + Math.Pow((corner.Y - point.Y) * page.HeightPoints, 2));
            if (distance <= bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>The measurement whose result label is under the point (labels are drawn at a fixed size on screen).</summary>
    private MeasurementViewModel? MeasurementAt(PageViewModel page, NormalizedPoint point)
    {
        var x = point.X * page.WidthPoints;
        var y = point.Y * page.HeightPoints;
        return page.Measurements.LastOrDefault(m =>
        {
            // Until it is drawn: about 6.5 DIPs per character at 12 px, plus the label's margins.
            var width = (m.LabelSize.Width > 0 ? m.LabelSize.Width : (m.Result.Length * 6.5) + 14) * OverlayUnit;
            var height = (m.LabelSize.Height > 0 ? m.LabelSize.Height : 20) * OverlayUnit;
            var left = Converters.InsidePageConverter.Place(m.LabelLeft, width, page.WidthPoints);
            var top = Converters.InsidePageConverter.Place(m.LabelTop, height, page.HeightPoints);
            return x >= left && x <= left + width && y >= top && y <= top + height;
        });
    }

    /// <summary>Removes the selected measurement (Delete key); returns false when none is selected.</summary>
    private bool DeleteSelectedMeasurement()
    {
        if (_selectedMeasurement is not { } measurement)
        {
            return false;
        }

        DeleteMeasurement(measurement);
        return true;
    }

    private void DeleteMeasurement(MeasurementViewModel measurement)
    {
        DetachMeasurement(measurement);
        _undo.Push(() => AttachMeasurement(measurement), () => DetachMeasurement(measurement));
        MeasureResult = "Measurement removed. Undo (Ctrl+Z) brings it back.";
    }

    private void AttachMeasurement(MeasurementViewModel measurement)
    {
        // A step from before the pages changed refers to pages that are no longer shown.
        if (_measurements.Contains(measurement) || !Pages.Contains(measurement.Page))
        {
            return;
        }

        _measurements.Add(measurement);
        measurement.Page.Measurements.Add(measurement);
        OnPropertyChanged(nameof(HasMeasurements));
    }

    private void DetachMeasurement(MeasurementViewModel measurement)
    {
        if (_selectedMeasurement == measurement)
        {
            SelectMeasurement(null);
        }

        _measurements.Remove(measurement);
        measurement.Page.Measurements.Remove(measurement);
        OnPropertyChanged(nameof(HasMeasurements));
    }

    /// <summary>The measurement or count mark under the point, for the right-click menu.</summary>
    public object? MeasureItemAt(PageViewModel page, NormalizedPoint point) =>
        IsMeasuring ? (object?)MeasurementAt(page, point) ?? CountMarkAt(page, point) : null;

    /// <summary>Removes a measurement or count mark chosen from the right-click menu.</summary>
    public void DeleteMeasureItem(object item)
    {
        switch (item)
        {
            case MeasurementViewModel measurement:
                DeleteMeasurement(measurement);
                break;
            case CountMarkViewModel mark:
                RemoveCountMark(mark);
                break;
        }
    }

    /// <summary>A corner being dragged, with the measurement as it was before.</summary>
    private sealed record MeasureEdit(MeasurementViewModel Measurement, int Index, IReadOnlyList<NormalizedPoint> Points, string Result);

    /// <summary>"Distance 1,234.5 mm (1:25)", using the chosen scale and unit.</summary>
    private async Task<string> DescribeAsync(PageViewModel page, MeasureKind kind, IReadOnlyList<NormalizedPoint> points)
    {
        var inPoints = points.Select(p => (p.X * page.WidthPoints, p.Y * page.HeightPoints)).ToList();
        var (millimetresPerPoint, unit, ratio) = await ScaleAtAsync(page, points[0]);
        var factor = unit is null ? millimetresPerPoint / Measurement.Millimetres(_measureUnit)!.Value : millimetresPerPoint;
        var unitName = unit ?? _measureUnit;
        var label = kind switch
        {
            MeasureKind.Distance => Loc.F("Distance {0}", Measurement.Format(Measurement.Length(inPoints) * factor, unitName)),
            MeasureKind.Perimeter => Loc.F("Length {0}", Measurement.Format(Measurement.Length(inPoints) * factor, unitName)),
            _ => Loc.F(
                "Area {0} · perimeter {1}",
                Measurement.Format(Measurement.Area(inPoints) * factor * factor, unitName, squared: true),
                Measurement.Format(Measurement.Length(inPoints, closed: true) * factor, unitName)),
        };

        return $"{label} ({Loc.T(ratio)})";
    }

    /// <summary>
    /// The scale at a point: real millimetres per point, or units per point in a unit we cannot convert
    /// (returned in <c>Unit</c>), and its name.
    /// </summary>
    private async Task<(double PerPoint, string? Unit, string Name)> ScaleAtAsync(PageViewModel page, NormalizedPoint point)
    {
        if (MeasureScale.MillimetresPerPoint is { } fixedScale)
        {
            return (fixedScale, null, MeasureScale.ToString());
        }

        if (PdfPageScale.At(await PageScalesAsync(page), point) is { } scale)
        {
            var name = scale.Ratio.Length > 0 ? scale.Ratio : "drawing scale";
            if (scale.Unit.Length == 0)
            {
                // No unit in the file: the numbers are drawing units, which we read in the chosen unit.
                return (scale.UnitsPerPoint * Measurement.Millimetres(_measureUnit)!.Value, null, name);
            }

            return Measurement.Millimetres(scale.Unit) is { } mm
                ? (scale.UnitsPerPoint * mm, null, name)
                : (scale.UnitsPerPoint, scale.Unit, name);
        }

        return (PaperMillimetresPerPoint, null, "1:1 on paper");
    }

    private async Task<IReadOnlyList<PdfPageScale>> PageScalesAsync(PageViewModel page)
    {
        try
        {
            return _document is { } document ? await document.GetPageScalesAsync(page.Index) : [];
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException)
        {
            return [];
        }
    }

    private void Calibrate(PageViewModel page, NormalizedPoint start, NormalizedPoint end)
    {
        page.ClearPreview();
        var points = Measurement.Length([(start.X * page.WidthPoints, start.Y * page.HeightPoints), (end.X * page.WidthPoints, end.Y * page.HeightPoints)]);
        if (points < 1 || _dialogs.AskLength(_measureUnit) is not { } real)
        {
            return;
        }

        var millimetres = real.Value * Measurement.Millimetres(real.Unit)!.Value;
        var option = new MeasureScaleOption(CalibratedName, millimetres / points, Measurement.Format(real.Value, real.Unit));
        foreach (var old in MeasureScales.Where(s => s.Name == CalibratedName).ToList())
        {
            MeasureScales.Remove(old);
        }

        MeasureScales.Insert(1, option);
        MeasureScale = option;
        MeasureUnit = real.Unit;
        CurrentTool = AnnotationTool.MeasureDistance;
        MeasureResult = Loc.F("Scale set: 1 pt on the page = {0} mm", (millimetres / points).ToString("0.###", CultureInfo.CurrentCulture));
    }

    private void ClearMeasurements()
    {
        CancelMeasurementDraft();
        RemoveAllMeasurements();
        MeasureResult = string.Empty;
    }

    /// <summary>Takes every measurement off the pages, as one step that Undo brings back.</summary>
    private List<MeasurementViewModel> RemoveAllMeasurements()
    {
        var removed = _measurements.ToList();
        removed.ForEach(DetachMeasurement);
        if (removed.Count > 0)
        {
            _undo.Push(() => removed.ForEach(AttachMeasurement), () => removed.ForEach(DetachMeasurement));
        }

        return removed;
    }

    /// <summary>Keeps the measurements in the file as comments (ink lines with the result as their text).</summary>
    private async Task AddMeasurementsToDocumentAsync()
    {
        if (_document is null || _measurements.Count == 0)
        {
            return;
        }

        // Removed first, so undoing goes back through the comments to the measurements on screen.
        CancelMeasurementDraft();
        foreach (var measurement in RemoveAllMeasurements())
        {
            var stroke = measurement.Kind == MeasureKind.Area ? [.. measurement.Points, measurement.Points[0]] : measurement.Points.ToList();
            await AddAnnotationAsync(measurement.Page, new PdfInkSpec([stroke], 1, MeasureColor, measurement.Result, Author));
        }

        MeasureResult = string.Empty;
        StatusMessage = "Measurements added as comments";
    }

    private void ClearMeasurementsOnPagesChange()
    {
        ClearSnapIndexes();
        ClearCountsOnPagesChange();
        ClearMeasurementsOnly();
    }

    private void ClearMeasurementsOnly()
    {
        CancelMeasurementDraft();
        _measureEdit = null;
        _pressedMeasurement = null;
        _measurements.Clear();
        OnPropertyChanged(nameof(HasMeasurements));
    }

    private static ObservableCollection<MeasureScaleOption> CreateScales()
    {
        var scales = new ObservableCollection<MeasureScaleOption> { new("From the drawing", null) };
        foreach (var ratio in PresetRatios)
        {
            scales.Add(new MeasureScaleOption($"1:{ratio}", PaperMillimetresPerPoint * ratio));
        }

        return scales;
    }

    private static readonly Brush MeasureBrush = Frozen(new SolidColorBrush(Color.FromRgb(MeasureColor.R, MeasureColor.G, MeasureColor.B)));
    private static readonly Brush MeasureFill = Frozen(new SolidColorBrush(Color.FromArgb(0x30, MeasureColor.R, MeasureColor.G, MeasureColor.B)));
    private const string FieldPreviewFill = "FieldPreviewFillBrush";
    private const string FieldPreviewStroke = "FieldPreviewStrokeBrush";
}
