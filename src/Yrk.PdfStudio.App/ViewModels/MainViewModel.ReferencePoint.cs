using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Measure;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>
/// The reference point (0,0) of the Measure tab: the result row shows X, Y and the straight distance from it
/// to the cursor. One per open file, on screen only: it is never saved and does not mark the file as changed.
/// </summary>
public sealed partial class MainViewModel
{
    /// <param name="PageId">Page identity (see ReadingMarkPageOrder), so the point follows its page.</param>
    /// <param name="Position">Where it is on the page before any turn of this session.</param>
    private sealed record ReferencePoint(int PageId, NormalizedPoint Position);

    private ReferencePoint? _reference;
    private PageViewModel? _referencePage;
    private int _referenceEpoch;
    private bool _referenceSelected;
    private bool _pressedReference;
    private bool _draggingReference;
    private ReferencePoint? _referenceBeforeDrag;
    private (PageViewModel Page, NormalizedPoint Point)? _referenceCursor;
    private int _referenceRequest;
    private string _referenceResult = string.Empty;
    private IRelayCommand? _clearReferenceCommand;

    public bool HasReference => _reference is not null;

    /// <summary>X, Y and distance from the reference point to the cursor, or why they cannot be given.</summary>
    public string ReferenceResult
    {
        get => _referenceResult;
        private set => SetProperty(ref _referenceResult, value);
    }

    public IRelayCommand ClearReferenceCommand => _clearReferenceCommand ??= new RelayCommand(() => DeleteReference());

    /// <summary>Puts the point somewhere (or nowhere), as a step that Undo takes back.</summary>
    private void ChangeReference(ReferencePoint? before, ReferencePoint? after)
    {
        PlaceReference(after);
        if (before != after)
        {
            // Page steps can forget the point and keep the history: its older steps must not bring it back.
            var epoch = _referenceEpoch;
            void Place(ReferencePoint? reference)
            {
                if (epoch == _referenceEpoch)
                {
                    PlaceReference(reference);
                    MeasureResult = string.Empty; // "Removed" or "set" is no longer what happened last.
                }
            }

            _undo.Push(() => Place(before), () => Place(after));
        }
    }

    /// <summary>Shows the point on its page, turned as the page is; a point whose page is gone is dropped.</summary>
    private void PlaceReference(ReferencePoint? reference)
    {
        _referencePage?.SetReferencePoint(null, false);
        _referencePage = _document is { } document && reference is not null ? PageForIdentity(document, reference.PageId) : null;
        _reference = _referencePage is null ? null : reference;
        if (_reference is null)
        {
            _referenceSelected = _draggingReference = false;
        }

        _referencePage?.SetReferencePoint(ReferencePosition(_reference!), _referenceSelected);
        OnPropertyChanged(nameof(HasReference));
        RefreshReferenceResult();
    }

    private NormalizedPoint ReferencePosition(ReferencePoint reference) => Turn(reference.Position, PageTurns(reference.PageId));

    private ReferencePoint ReferenceAt(PageViewModel page, NormalizedPoint point)
    {
        var id = PageIdAt(page.Index);
        point = new NormalizedPoint(Math.Clamp(point.X, 0, 1), Math.Clamp(point.Y, 0, 1));
        return new ReferencePoint(id, Turn(point, -PageTurns(id)));
    }

    private static NormalizedPoint Turn(NormalizedPoint point, int quarterTurns)
    {
        var turned = RotateClockwise(new NormalizedRect(point.X, point.Y, 0, 0), quarterTurns);
        return new NormalizedPoint(turned.X, turned.Y);
    }

    /// <summary>After the page list was rebuilt around the same document.</summary>
    private void RemapReference()
    {
        _referenceCursor = null; // It was on a page of the old list.
        if (_reference is not null)
        {
            PlaceReference(_reference);
        }
    }

    /// <summary>Another page list or document: the point does not belong to it.</summary>
    private void ForgetReference()
    {
        _referenceCursor = null;
        _referenceEpoch++;
        PlaceReference(null);
    }

    /// <summary>Page identities start again after a save: the point keeps its place under the new ones.</summary>
    private void RenumberReference()
    {
        if (_reference is not null && _referencePage is { ReferencePoint: { } position } page)
        {
            _reference = new ReferencePoint(page.Index, position);
        }
    }

    /// <summary>Saving reopens the same pages: the point is put back where it was.</summary>
    private (int Page, NormalizedPoint Point)? CaptureReference() =>
        _referencePage is { ReferencePoint: { } point } page ? (page.Index, point) : null;

    private void RestoreReference((int Page, NormalizedPoint Point)? saved)
    {
        if (saved is { } reference && reference.Page < Pages.Count)
        {
            PlaceReference(ReferenceAt(Pages[reference.Page], reference.Point));
        }
    }

    // --- Selecting, dragging and deleting -----------------------------------------------------

    /// <summary>
    /// A press on the point: drags it when it is selected or being set; a click selects it. Tools that draw by
    /// clicking may start a shape at the point instead.
    /// </summary>
    private bool PressReference(PageViewModel page, NormalizedPoint point)
    {
        _pressedReference = _draggingReference = false;
        if (_reference is null || (!_referenceSelected && CurrentTool is AnnotationTool.MeasurePerimeter or AnnotationTool.MeasureArea)
            || page != _referencePage || page.ReferencePoint is not { } position
            || Distance(page, position, point) > HandleHitRadiusDips * OverlayUnit)
        {
            return false;
        }

        _pressedReference = true;
        _draggingReference = _referenceSelected || CurrentTool == AnnotationTool.MeasureOrigin;
        _referenceBeforeDrag = _reference;
        return true;
    }

    private void DragReference(PageViewModel page, NormalizedPoint point)
    {
        point = Snap(page, point);
        PlaceReference(ReferenceAt(page, point));
        ShowReferenceResult(page, point);
    }

    /// <summary>Ends a press on the point; returns false when the press was not on it (or measured from it).</summary>
    private bool EndReferenceGesture(PageViewModel page, NormalizedPoint point, bool isClick)
    {
        var (pressed, dragging) = (_pressedReference, _draggingReference);
        _pressedReference = _draggingReference = false;
        if (!pressed || (!dragging && !isClick))
        {
            return false;
        }

        if (isClick)
        {
            PlaceReference(_referenceBeforeDrag); // A click is not a tiny move.
            SelectMeasurement(null);
            SelectReference(true);
        }
        else
        {
            ChangeReference(_referenceBeforeDrag, ReferenceAt(page, Snap(page, point)));
        }

        ClearSnapMarker();
        return true;
    }

    private void CancelReferenceDrag()
    {
        if (_draggingReference)
        {
            _draggingReference = false;
            PlaceReference(_referenceBeforeDrag);
        }

        _pressedReference = false;
    }

    private void SetReference(PageViewModel page, NormalizedPoint point)
    {
        ChangeReference(_reference, ReferenceAt(page, Snap(page, point)));
        ClearSnapMarker();
        CurrentTool = AnnotationTool.MeasureDistance;
        MeasureResult = "Reference point set. X is positive to the right, Y is positive upwards.";
    }

    private void SelectReference(bool selected)
    {
        if (_referenceSelected == selected || _reference is null)
        {
            return;
        }

        _referenceSelected = selected;
        _referencePage?.SetReferencePoint(_referencePage.ReferencePoint, selected);
        if (selected)
        {
            SelectedComment = null; // Delete is for the point now.
            SelectItem(null);
            MeasureResult = "Reference point selected: drag to move it, Delete removes it.";
        }
    }

    private void DeleteReference()
    {
        CancelReferenceDrag();
        if (_reference is { } reference)
        {
            ChangeReference(reference, null);
            MeasureResult = "Reference point removed.";
        }
    }

    // --- The result -----------------------------------------------------------------------------

    private void RefreshReferenceResult()
    {
        if (_referenceCursor is { } cursor)
        {
            ShowReferenceResult(cursor.Page, cursor.Point);
        }
        else
        {
            _referenceRequest++;
            ReferenceResult = string.Empty;
        }
    }

    private async void ShowReferenceResult(PageViewModel page, NormalizedPoint point)
    {
        _referenceCursor = (page, point);
        var request = ++_referenceRequest;
        var text = _reference is null ? string.Empty : await DescribeReferenceAsync(page, point);
        if (request == _referenceRequest)
        {
            ReferenceResult = text; // Not when the cursor, page, scale or file has moved on since.
        }
    }

    private async Task<string> DescribeReferenceAsync(PageViewModel page, NormalizedPoint point)
    {
        if (page != _referencePage || page.ReferencePoint is not { } origin)
        {
            return Loc.T("The reference point is on another page.");
        }

        if (await SharedScaleAsync(page, origin, point) is not { } scale)
        {
            return Loc.T("Cannot compare: the reference point and the cursor are not in areas with the same scale.");
        }

        var factor = scale.Unit is null ? scale.PerPoint / Measurement.Millimetres(_measureUnit)!.Value : scale.PerPoint;
        var x = (point.X - origin.X) * page.WidthPoints * factor;
        var y = (origin.Y - point.Y) * page.HeightPoints * factor;
        string Text(double value) => Measurement.Format(Math.Abs(value) < 0.0005 ? 0 : value, scale.Unit ?? _measureUnit); // Never "-0".
        return Loc.F("From reference: X {0} · Y {1} · distance {2} ({3})", Text(x), Text(y), Text(Math.Sqrt((x * x) + (y * y))), Loc.T(scale.Name));
    }

    /// <summary>The scale that holds at both points, or null when the drawing scales them differently.</summary>
    private async Task<(double PerPoint, string? Unit, string Name)?> SharedScaleAsync(PageViewModel page, NormalizedPoint origin, NormalizedPoint point)
    {
        if (_measureScale.MillimetresPerPoint is null)
        {
            var scales = await PageScalesAsync(page);
            var (a, b) = (PdfPageScale.At(scales, origin), PdfPageScale.At(scales, point));
            if (!ReferenceEquals(a, b) || (a is null && scales.Count > 0))
            {
                // Two areas compare only when both give a real unit and the same real size.
                if (a is null || b is null || Measurement.Millimetres(a.Unit) is not { } mmA || Measurement.Millimetres(b.Unit) is not { } mmB
                    || Math.Abs((a.UnitsPerPoint * mmA) - (b.UnitsPerPoint * mmB)) > 1e-5 * Math.Abs(a.UnitsPerPoint * mmA))
                {
                    return null;
                }
            }
        }

        return await ScaleAtAsync(page, origin);
    }
}
