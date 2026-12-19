using System.Globalization;
using System.Runtime.InteropServices;

namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

/// <summary>Text selection and annotations (highlight, notes, ink, shapes).</summary>
internal sealed partial class PdfiumDocument
{
    private const double NoteSize = 20;      // points
    private const double ArrowHeadAngle = 25; // degrees

    /// <summary>Marks an annotation deleted in this session (the value is its old /F flags) until it is purged on save.</summary>
    private const string DeletedKey = "YRK_Deleted";
    private const string InkKindKey = "YRK_InkKind";

    // The text page of the page being selected on, kept while the user drags.
    private (int Index, IntPtr Page, IntPtr Text)? _textPageCache;

    public Task<PdfTextSelection?> GetTextSelectionAsync(int pageIndex, NormalizedPoint start, NormalizedPoint endPoint, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(pageIndex);
        return _engine.InvokeAsync(() => SelectText(pageIndex, start, endPoint), PdfWorkPriority.Interactive, cancellationToken);
    }

    public Task<IReadOnlyList<PdfAnnotation>> GetAnnotationsAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(pageIndex);
        return _engine.InvokeAsync(() => (IReadOnlyList<PdfAnnotation>)ReadAnnotations(pageIndex), PdfWorkPriority.Background, cancellationToken);
    }

    public Task<string> AddAnnotationAsync(int pageIndex, PdfAnnotationSpec spec, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(pageIndex);
        ArgumentNullException.ThrowIfNull(spec);
        return _engine.InvokeAsync(
            () =>
            {
                _revision++;
                return AddAnnotation(pageIndex, spec);
            },
            PdfWorkPriority.Interactive,
            cancellationToken);
    }

    public Task SetAnnotationContentsAsync(PdfAnnotationRef annotation, string contents, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(annotation.PageIndex);
        return _engine.InvokeAsync(
            () =>
            {
                _revision++;
                WithAnnotation(annotation, (_, annot, _) =>
                {
                    _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", contents ?? string.Empty);
                    // A viewer can prefer the rich-text comment over /Contents. The old rich text
                    // must not survive a change to the comment's plain text.
                    if (ReadString(annot, "RC").Length > 0)
                    {
                        var escaped = System.Security.SecurityElement.Escape(contents ?? string.Empty);
                        _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "RC",
                            $"<body xmlns=\"http://www.w3.org/1999/xhtml\"><p>{escaped}</p></body>");
                    }
                    _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "M", PdfDate(DateTimeOffset.Now));
                });
                return true;
            },
            PdfWorkPriority.Interactive,
            cancellationToken);
    }

    public Task RemoveAnnotationAsync(PdfAnnotationRef annotation, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(annotation.PageIndex);
        return _engine.InvokeAsync(
            () =>
            {
                _revision++;
                var page = GetPage(annotation.PageIndex);
                var index = FindAnnotationIndex(page, annotation);
                if (index < 0 || PdfiumNative.FPDFPage_RemoveAnnot(page, index) == 0)
                {
                    throw new PdfException("The annotation could not be removed.");
                }
                return true;
            },
            PdfWorkPriority.Interactive,
            cancellationToken);
    }

    public Task SetDrawingStyleAsync(PdfAnnotationRef annotation, PdfDrawingStyle style, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(style.Width) || style.Width <= 0 || style.Width > float.MaxValue)
        {
            throw new ArgumentException("A drawing needs a positive stroke width.", nameof(style));
        }

        return ChangeAnnotationAsync(annotation, (page, annot, index) =>
        {
            var kind = (PdfAnnotationKind)PdfiumNative.FPDFAnnot_GetSubtype(annot);
            if (!IsEditableDrawing(annot, kind, annotation.Id)
                || PdfiumNative.FPDFAnnot_GetBorder(annot, out var horizontal, out var vertical, out _) == 0)
            {
                throw new PdfException("The drawing style could not be changed.");
            }

            // Setting the border removes the old appearance, allowing the colour to be updated as well.
            _ = PdfiumNative.FPDFAnnot_SetBorder(annot, horizontal, vertical, (float)style.Width);
            var color = style.Color;
            _ = PdfiumNative.FPDFAnnot_SetColor(annot, PdfiumNative.FPDFANNOT_COLORTYPE_Color, color.R, color.G, color.B, color.A);
            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "M", PdfDate(DateTimeOffset.Now));
            RegenerateDrawingAppearance(page, annot, kind, (float)style.Width);
        }, cancellationToken);
    }

    public Task DeleteAnnotationAsync(PdfAnnotationRef annotation, CancellationToken cancellationToken = default) =>
        ChangeAnnotationAsync(annotation, (page, annot, index) =>
        {
            // The old flags are kept in the marker, for restoring.
            var flags = PdfiumNative.FPDFAnnot_GetFlags(annot);
            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, DeletedKey, flags.ToString(CultureInfo.InvariantCulture));
            _ = PdfiumNative.FPDFAnnot_SetFlags(annot, (flags | PdfiumNative.FPDF_ANNOT_FLAG_HIDDEN) & ~PdfiumNative.FPDF_ANNOT_FLAG_PRINT);
        }, cancellationToken);

    public Task RestoreAnnotationAsync(PdfAnnotationRef annotation, CancellationToken cancellationToken = default) =>
        ChangeAnnotationAsync(annotation, (page, annot, index) =>
        {
            if (DeletedFlags(annot) is { } flags)
            {
                _ = PdfiumNative.FPDFAnnot_SetFlags(annot, flags);
                _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, DeletedKey, string.Empty);
            }
        }, cancellationToken);

    public Task<IReadOnlyList<PdfAnnotationRef>> PurgeDeletedAnnotationsAsync(CancellationToken cancellationToken = default) =>
        _engine.InvokeAsync(
            () =>
            {
                var removed = new List<PdfAnnotationRef>();
                for (var pageIndex = 0; pageIndex < PageCount; pageIndex++)
                {
                    var page = GetPage(pageIndex);
                    for (var i = PdfiumNative.FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--)
                    {
                        var annot = PdfiumNative.FPDFPage_GetAnnot(page, i);
                        var deleted = annot != IntPtr.Zero && DeletedFlags(annot) is not null;
                        if (deleted)
                        {
                            // PDFium may still write the unlinked object when saving: leave no text in it.
                            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", string.Empty);
                            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "RC", string.Empty);
                            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "T", string.Empty);
                        }

                        PdfiumNative.FPDFPage_CloseAnnot(annot);
                        if (deleted && PdfiumNative.FPDFPage_RemoveAnnot(page, i) != 0)
                        {
                            removed.Add(new PdfAnnotationRef(pageIndex, i, string.Empty));
                        }
                    }
                }

                if (removed.Count > 0)
                {
                    _revision++;
                }

                return (IReadOnlyList<PdfAnnotationRef>)removed;
            },
            PdfWorkPriority.Interactive,
            cancellationToken);

    public Task MoveAnnotationAsync(PdfAnnotationRef annotation, NormalizedRect bounds, CancellationToken cancellationToken = default) =>
        ChangeAnnotationAsync(annotation, (page, annot, _) =>
        {
            if (PdfiumNative.FPDFAnnot_GetRect(annot, out var old) == 0)
            {
                throw new PdfException("The annotation has no position.");
            }

            var (deviceWidth, deviceHeight) = GetDeviceSize(annotation.PageIndex);
            var a = DeviceToPage(page, deviceWidth, deviceHeight, bounds.X, bounds.Y);
            var b = DeviceToPage(page, deviceWidth, deviceHeight, bounds.X + bounds.Width, bounds.Y + bounds.Height);
            var rect = new PdfiumNative.FS_RECTF
            {
                Left = (float)Math.Min(a.X, b.X),
                Right = (float)Math.Max(a.X, b.X),
                Bottom = (float)Math.Min(a.Y, b.Y),
                Top = (float)Math.Max(a.Y, b.Y),
            };

            // Map ink geometry to the new box. Rebuild app drawings so the appearance uses a fixed
            // width in page points instead of having the old appearance stretched to the new box.
            double oldLeft = Math.Min(old.Left, old.Right), oldBottom = Math.Min(old.Bottom, old.Top);
            var scaleX = Math.Abs(old.Right - old.Left) > 0.01 ? (rect.Right - rect.Left) / Math.Abs(old.Right - old.Left) : 1;
            var scaleY = Math.Abs(old.Top - old.Bottom) > 0.01 ? (rect.Top - rect.Bottom) / Math.Abs(old.Top - old.Bottom) : 1;
            var strokes = new List<PdfiumNative.FS_POINTF[]>();
            var count = PdfiumNative.FPDFAnnot_GetInkListCount(annot);
            for (uint i = 0; i < count; i++)
            {
                var length = checked((int)PdfiumNative.FPDFAnnot_GetInkListPath(annot, i, null, 0));
                var points = new PdfiumNative.FS_POINTF[length];
                int written = checked((int)PdfiumNative.FPDFAnnot_GetInkListPath(annot, i, points, (uint)length));
                _ = written;
                strokes.Add(points.Select(p => new PdfiumNative.FS_POINTF
                {
                    X = (float)(rect.Left + ((p.X - oldLeft) * scaleX)),
                    Y = (float)(rect.Bottom + ((p.Y - oldBottom) * scaleY)),
                }).ToArray());
            }

            if (strokes.Count > 0 && PdfiumNative.FPDFAnnot_RemoveInkList(annot) != 0)
            {
                foreach (var stroke in strokes.Where(s => s.Length > 0))
                {
                    _ = PdfiumNative.FPDFAnnot_AddInkStroke(annot, stroke, (nuint)stroke.Length);
                }
            }

            _ = PdfiumNative.FPDFAnnot_SetRect(annot, ref rect);
            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "M", PdfDate(DateTimeOffset.Now));
            var kind = (PdfAnnotationKind)PdfiumNative.FPDFAnnot_GetSubtype(annot);
            if (IsEditableDrawing(annot, kind, annotation.Id)
                && PdfiumNative.FPDFAnnot_GetBorder(annot, out var horizontal, out var vertical, out var width) != 0)
            {
                _ = PdfiumNative.FPDFAnnot_SetBorder(annot, horizontal, vertical, width);
                RegenerateDrawingAppearance(page, annot, kind, width);
            }
        }, cancellationToken);

    private Task<bool> ChangeAnnotationAsync(PdfAnnotationRef annotation, Action<IntPtr, IntPtr, int> change, CancellationToken cancellationToken)
    {
        ValidatePageIndex(annotation.PageIndex);
        return _engine.InvokeAsync(
            () =>
            {
                _revision++;
                WithAnnotation(annotation, change);
                return true;
            },
            PdfWorkPriority.Interactive,
            cancellationToken);
    }

    /// <summary>The flags an annotation had before it was deleted, or null when it is not deleted.</summary>
    private static int? DeletedFlags(IntPtr annot) =>
        int.TryParse(ReadString(annot, DeletedKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags) ? flags : null;

    public Task<string> GetTextInAreaAsync(int pageIndex, NormalizedRect area, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(pageIndex);
        return _engine.InvokeAsync(() => ReadTextInArea(pageIndex, area), PdfWorkPriority.Interactive, cancellationToken);
    }

    // --- Text selection --------------------------------------------------------------------

    private PdfTextSelection? SelectText(int pageIndex, NormalizedPoint start, NormalizedPoint end)
    {
        if (PlacedLines(pageIndex) is { } placed)
        {
            return SelectByPosition(pageIndex, placed, start, end);
        }

        var page = GetPage(pageIndex);
        var text = GetTextPage(pageIndex, page);
        if (text == IntPtr.Zero)
        {
            return null;
        }

        var (deviceWidth, deviceHeight) = GetDeviceSize(pageIndex);
        var first = CharIndexAt(text, page, deviceWidth, deviceHeight, start);
        var last = CharIndexAt(text, page, deviceWidth, deviceHeight, end);
        if (first < 0 && last < 0)
        {
            return null;
        }

        if (first < 0)
        {
            first = last;
        }
        else if (last < 0)
        {
            last = first;
        }

        var content = ReadTextContent(page, text);
        var actual = content.Actual;
        if (actual is not null)
        {
            first = actual.Sources[first]?.FirstSource ?? first;
            last = actual.Sources[last]?.FirstSource ?? last;
        }

        if (first > last)
        {
            (first, last) = (last, first);
        }

        first = ThaiSelectionCluster(text, content, first).First;
        last = actual?.Sources[last]?.LastSource ?? ThaiSelectionCluster(text, content, last).Last;
        var count = last - first + 1;
        var rects = TextRects(page, deviceWidth, deviceHeight, text, first, count);

        string selected;
        if (RepairedTextOf(page, text) is { } repaired)
        {
            // Copied text reads as it does on the page (Thai vowels and marks put right).
            selected = string.Concat(repaired.Where(e => e.Source >= first && e.Source <= last).Select(e => e.C));
        }
        else
        {
            var buffer = new ushort[count + 1];
            var written = PdfiumNative.FPDFText_GetText(text, first, count, buffer);
            selected = new string(MemoryMarshal.Cast<ushort, char>(buffer.AsSpan(0, Math.Max(0, written - 1))));
        }

        if (TableSelectionLines(pageIndex) is { } table
            && SelectByPosition(pageIndex, table, start, end, requireColumns: true) is { } tableSelection)
        {
            selected = tableSelection.Text;
        }

        return new PdfTextSelection(pageIndex, first, count, rects, selected);
    }

    /// <summary>The character at a point; a wider search catches clicks in the margin next to a line.</summary>
    private static int CharIndexAt(IntPtr text, IntPtr page, int deviceWidth, int deviceHeight, NormalizedPoint point)
    {
        var (x, y) = DeviceToPage(page, deviceWidth, deviceHeight, point.X, point.Y);
        var index = PdfiumNative.FPDFText_GetCharIndexAtPos(text, x, y, 4, 4);
        if (index < 0)
        {
            index = PdfiumNative.FPDFText_GetCharIndexAtPos(text, x, y, 40, 8);
        }

        return index >= 0 ? index : -1;
    }

    private string ReadTextInArea(int pageIndex, NormalizedRect area)
    {
        if (PlacedLines(pageIndex) is { } placed)
        {
            return TextInAreaByPosition(PageSizes[pageIndex], placed, area);
        }

        var page = GetPage(pageIndex);
        var text = GetTextPage(pageIndex, page);
        if (text == IntPtr.Zero)
        {
            return string.Empty;
        }

        var (deviceWidth, deviceHeight) = GetDeviceSize(pageIndex);
        var a = DeviceToPage(page, deviceWidth, deviceHeight, area.X, area.Y);
        var b = DeviceToPage(page, deviceWidth, deviceHeight, area.X + area.Width, area.Y + area.Height);
        double left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X), bottom = Math.Min(a.Y, b.Y), top = Math.Max(a.Y, b.Y);
        var length = PdfiumNative.FPDFText_GetBoundedText(text, left, top, right, bottom, null, 0);
        if (length <= 0)
        {
            return string.Empty;
        }

        var buffer = new ushort[length + 1];
        var written = PdfiumNative.FPDFText_GetBoundedText(text, left, top, right, bottom, buffer, buffer.Length);
        return new string(buffer.Take(Math.Max(0, written)).Select(u => (char)u).ToArray()).TrimEnd('\0');
    }

    private IntPtr GetTextPage(int pageIndex, IntPtr page)
    {
        if (_textPageCache is { } cached && cached.Index == pageIndex && cached.Page == page)
        {
            return cached.Text;
        }

        CloseTextPageCache();
        var text = PdfiumNative.FPDFText_LoadPage(page);
        if (text != IntPtr.Zero)
        {
            _textPageCache = (pageIndex, page, text);
        }

        return text;
    }

    /// <summary>Closes the cached text page; must run before its page is closed.</summary>
    private void CloseTextPageCache()
    {
        if (_textPageCache is { } cached)
        {
            PdfiumNative.FPDFText_ClosePage(cached.Text);
            _textPageCache = null;
        }

        _repairedTextCache = null;
        _textContentCache = null;
    }

    // The repaired text of the cached text page, worked out once while the user drags a selection.
    private (IntPtr Text, List<ReadChar>? Chars)? _repairedTextCache;

    private List<ReadChar>? RepairedTextOf(IntPtr page, IntPtr text)
    {
        if (_repairedTextCache is { } cached && cached.Text == text)
        {
            return cached.Chars;
        }

        var repaired = RepairedText(text, ReadTextContent(page, text));
        _repairedTextCache = (text, repaired);
        return repaired;
    }

    // --- Reading ---------------------------------------------------------------------------

    private List<PdfAnnotation> ReadAnnotations(int pageIndex)
    {
        var page = GetPage(pageIndex);
        var (deviceWidth, deviceHeight) = GetDeviceSize(pageIndex);
        var result = new List<PdfAnnotation>();
        var count = PdfiumNative.FPDFPage_GetAnnotCount(page);
        for (var i = 0; i < count; i++)
        {
            var annot = PdfiumNative.FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                if (PdfiumNative.FPDFAnnot_GetRect(annot, out var rect) == 0)
                {
                    continue;
                }

                if (DeletedFlags(annot) is not null)
                {
                    continue; // Deleted in this session, kept only for Undo.
                }

                var kind = (PdfAnnotationKind)PdfiumNative.FPDFAnnot_GetSubtype(annot);
                var id = ReadString(annot, "NM");
                var color = ReadAnnotationColor(annot);
                result.Add(new PdfAnnotation(
                    pageIndex,
                    i,
                    id,
                    Enum.IsDefined(kind) ? kind : PdfAnnotationKind.Unknown,
                    ToNormalized(page, deviceWidth, deviceHeight, rect.Left, rect.Top, rect.Right, rect.Bottom),
                    color,
                    ReadString(annot, "Contents"),
                    ReadString(annot, "T"),
                    ReadString(annot, "M"))
                {
                    InkKind = kind == PdfAnnotationKind.Ink ? ReadInkKind(annot, id) : PdfInkKind.Pen,
                    DrawingStyle = IsEditableDrawing(annot, kind, id) && color is { } actualColor
                        && PdfiumNative.FPDFAnnot_GetBorder(annot, out _, out _, out var width) != 0 && width > 0
                        ? new PdfDrawingStyle(actualColor, width)
                        : null,
                });
            }
            finally
            {
                PdfiumNative.FPDFPage_CloseAnnot(annot);
            }
        }

        return result;
    }

    private static bool IsEditableDrawing(IntPtr annot, PdfAnnotationKind kind, string id) =>
        kind is PdfAnnotationKind.Square or PdfAnnotationKind.Circle or PdfAnnotationKind.Ink
        && Guid.TryParseExact(id, "N", out _)
        && (kind != PdfAnnotationKind.Ink || PdfiumNative.FPDFAnnot_GetInkListCount(annot) > 0);

    private static void RegenerateDrawingAppearance(IntPtr page, IntPtr annot, PdfAnnotationKind kind, float width)
    {
        if (kind == PdfAnnotationKind.Ink && PdfiumNative.FPDFAnnot_GetRect(annot, out var rect) != 0)
        {
            // PDFium inflates /Rect by half the stroke width when generating ink appearances.
            // Compensate first to preserve the requested bounds and keep repeated undo/redo from growing them.
            var insetX = Math.Min(width, rect.Right - rect.Left) / 2;
            var insetY = Math.Min(width, rect.Top - rect.Bottom) / 2;
            rect.Left += insetX;
            rect.Right -= insetX;
            rect.Bottom += insetY;
            rect.Top -= insetY;
            _ = PdfiumNative.FPDFAnnot_SetRect(annot, ref rect);
        }

        GenerateAppearances(page);
    }

    private static PdfColor? ReadAnnotationColor(IntPtr annot)
    {
        if (PdfiumNative.FPDFAnnot_GetColor(annot, PdfiumNative.FPDFANNOT_COLORTYPE_Color, out var r, out var g, out var b, out var a) != 0)
        {
            return new PdfColor((byte)r, (byte)g, (byte)b, (byte)a);
        }

        // With an appearance stream, the rendered path takes precedence over the dictionary colour.
        var count = PdfiumNative.FPDFAnnot_GetObjectCount(annot);
        for (var i = 0; i < count; i++)
        {
            var path = PdfiumNative.FPDFAnnot_GetObject(annot, i);
            if (PdfiumNative.FPDFPageObj_GetType(path) != PdfiumNative.FPDF_PAGEOBJ_PATH
                || PdfiumNative.FPDFPath_GetDrawMode(path, out var fill, out var stroke) == 0)
            {
                continue;
            }

            if ((stroke != 0 && PdfiumNative.FPDFPageObj_GetStrokeColor(path, out r, out g, out b, out a) != 0)
                || (fill != 0 && PdfiumNative.FPDFPageObj_GetFillColor(path, out r, out g, out b, out a) != 0))
            {
                return new PdfColor((byte)r, (byte)g, (byte)b, (byte)a);
            }
        }

        return null;
    }

    private static PdfInkKind ReadInkKind(IntPtr annot, string id)
    {
        var marker = ReadString(annot, InkKindKey);
        if (marker == "Line") return PdfInkKind.Line;
        if (marker == "Arrow") return PdfInkKind.Arrow;
        if (marker == "Pen" || !Guid.TryParseExact(id, "N", out _)) return PdfInkKind.Pen;

        // Older versions wrote both as ink: a two-point shaft and, for an arrow, a V sharing its tip.
        var count = PdfiumNative.FPDFAnnot_GetInkListCount(annot);
        if (PdfiumNative.FPDFAnnot_GetInkListPath(annot, 0, null, 0) != 2) return PdfInkKind.Pen;
        if (count == 1) return PdfInkKind.Line;
        if (count != 2 || PdfiumNative.FPDFAnnot_GetInkListPath(annot, 1, null, 0) != 3) return PdfInkKind.Pen;

        var shaft = new PdfiumNative.FS_POINTF[2];
        var head = new PdfiumNative.FS_POINTF[3];
        return PdfiumNative.FPDFAnnot_GetInkListPath(annot, 0, shaft, 2) == 2
            && PdfiumNative.FPDFAnnot_GetInkListPath(annot, 1, head, 3) == 3
            && shaft[1].X == head[1].X && shaft[1].Y == head[1].Y
            ? PdfInkKind.Arrow : PdfInkKind.Pen;
    }

    private static string ReadString(IntPtr annot, string key) =>
        ReadUtf16((buffer, length) => PdfiumNative.FPDFAnnot_GetStringValue(annot, key, buffer, length)).Trim('\0');

    /// <summary>Runs <paramref name="action"/> with the referenced annotation open (index -1 when it is gone).</summary>
    private void WithAnnotation(PdfAnnotationRef reference, Action<IntPtr, IntPtr, int> action)
    {
        var page = GetPage(reference.PageIndex);
        var index = FindAnnotationIndex(page, reference);
        if (index < 0)
        {
            throw new PdfException("The annotation no longer exists.");
        }

        var annot = PdfiumNative.FPDFPage_GetAnnot(page, index);
        try
        {
            action(page, annot, index);
        }
        finally
        {
            PdfiumNative.FPDFPage_CloseAnnot(annot);
        }
    }

    private static int FindAnnotationIndex(IntPtr page, PdfAnnotationRef reference)
    {
        var count = PdfiumNative.FPDFPage_GetAnnotCount(page);
        if (string.IsNullOrEmpty(reference.Id))
        {
            return reference.Index >= 0 && reference.Index < count ? reference.Index : -1;
        }

        for (var i = 0; i < count; i++)
        {
            var annot = PdfiumNative.FPDFPage_GetAnnot(page, i);
            try
            {
                if (ReadString(annot, "NM") == reference.Id)
                {
                    return i;
                }
            }
            finally
            {
                PdfiumNative.FPDFPage_CloseAnnot(annot);
            }
        }

        return -1;
    }

    // --- Creating --------------------------------------------------------------------------

    private string AddAnnotation(int pageIndex, PdfAnnotationSpec spec)
    {
        var page = GetPage(pageIndex);
        var (deviceWidth, deviceHeight) = GetDeviceSize(pageIndex);
        (double X, double Y) ToPage(NormalizedPoint p) => DeviceToPage(page, deviceWidth, deviceHeight, p.X, p.Y);

        var subtype = spec switch
        {
            PdfTextMarkupSpec { Kind: PdfAnnotationKind.Highlight or PdfAnnotationKind.Underline or PdfAnnotationKind.Squiggly or PdfAnnotationKind.StrikeOut } m => (int)m.Kind,
            PdfNoteSpec => PdfiumNative.FPDF_ANNOT_TEXT,
            PdfInkSpec or PdfArrowSpec => PdfiumNative.FPDF_ANNOT_INK,
            PdfShapeSpec { Kind: PdfAnnotationKind.Square or PdfAnnotationKind.Circle } s => (int)s.Kind,
            _ => throw new ArgumentException("Unsupported annotation.", nameof(spec)),
        };

        var annot = PdfiumNative.FPDFPage_CreateAnnot(page, subtype);
        if (annot == IntPtr.Zero)
        {
            throw new PdfException("The annotation could not be created.");
        }

        var id = Guid.NewGuid().ToString("N");
        try
        {
            var bounds = new Bounds();
            var padding = 0.0;
            switch (spec)
            {
                case PdfTextMarkupSpec markup:
                    foreach (var r in markup.Rects)
                    {
                        // Acrobat's order: upper-left, upper-right, lower-left, lower-right (as displayed).
                        var ul = ToPage(new NormalizedPoint(r.X, r.Y));
                        var ur = ToPage(new NormalizedPoint(r.X + r.Width, r.Y));
                        var ll = ToPage(new NormalizedPoint(r.X, r.Y + r.Height));
                        var lr = ToPage(new NormalizedPoint(r.X + r.Width, r.Y + r.Height));
                        var quad = new PdfiumNative.FS_QUADPOINTSF
                        {
                            X1 = (float)ul.X, Y1 = (float)ul.Y, X2 = (float)ur.X, Y2 = (float)ur.Y,
                            X3 = (float)ll.X, Y3 = (float)ll.Y, X4 = (float)lr.X, Y4 = (float)lr.Y,
                        };
                        _ = PdfiumNative.FPDFAnnot_AppendAttachmentPoints(annot, ref quad);
                        bounds.Add(ul, ur, ll, lr);
                    }

                    break;

                case PdfNoteSpec note:
                    var corner = ToPage(note.Position);
                    bounds.Add(corner, (corner.X + NoteSize, corner.Y - NoteSize));
                    break;

                case PdfInkSpec ink:
                    _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, InkKindKey, "Pen");
                    foreach (var stroke in ink.Strokes.Where(s => s.Count > 0))
                    {
                        AddStroke(annot, stroke.Select(ToPage).ToList(), bounds);
                    }

                    padding = ink.Width + 1;
                    _ = PdfiumNative.FPDFAnnot_SetBorder(annot, 0, 0, (float)ink.Width);
                    break;

                case PdfArrowSpec arrow:
                    _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, InkKindKey, arrow.Head ? "Arrow" : "Line");
                    var start = ToPage(arrow.Start);
                    var end = ToPage(arrow.End);
                    AddStroke(annot, [start, end], bounds);
                    if (arrow.Head)
                    {
                        AddStroke(annot, ArrowHead(start, end, arrow.Width), bounds);
                    }

                    padding = arrow.Width + 1;
                    _ = PdfiumNative.FPDFAnnot_SetBorder(annot, 0, 0, (float)arrow.Width);
                    break;

                case PdfShapeSpec shape:
                    var b = shape.Bounds;
                    bounds.Add(ToPage(new NormalizedPoint(b.X, b.Y)), ToPage(new NormalizedPoint(b.X + b.Width, b.Y + b.Height)));
                    _ = PdfiumNative.FPDFAnnot_SetBorder(annot, 0, 0, (float)shape.Width);
                    break;
            }

            if (bounds.IsEmpty)
            {
                throw new ArgumentException("The annotation has no area.", nameof(spec));
            }

            var rect = bounds.ToRect(padding);
            _ = PdfiumNative.FPDFAnnot_SetRect(annot, ref rect);
            _ = PdfiumNative.FPDFAnnot_SetColor(annot, _ = PdfiumNative.FPDFANNOT_COLORTYPE_Color, spec.Color.R, spec.Color.G, spec.Color.B, spec.Color.A);
            _ = PdfiumNative.FPDFAnnot_SetFlags(annot, _ = PdfiumNative.FPDF_ANNOT_FLAG_PRINT);
            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "NM", id);
            _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "M", PdfDate(DateTimeOffset.Now));
            if (!string.IsNullOrEmpty(spec.Author))
            {
                _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "T", spec.Author);
            }

            if (!string.IsNullOrEmpty(spec.Contents))
            {
                _ = PdfiumNative.FPDFAnnot_SetStringValue(annot, "Contents", spec.Contents);
            }
        }
        catch
        {
            PdfiumNative.FPDFPage_CloseAnnot(annot);
            var index = FindAnnotationIndex(page, new PdfAnnotationRef(pageIndex, -1, id));
            if (index >= 0)
            {
                _ = PdfiumNative.FPDFPage_RemoveAnnot(page, index);
            }

            throw;
        }

        PdfiumNative.FPDFPage_CloseAnnot(annot);
        GenerateAppearances(page);
        return id;
    }

    private static void AddStroke(IntPtr annot, IReadOnlyList<(double X, double Y)> points, Bounds bounds)
    {
        var native = points.Select(p => new PdfiumNative.FS_POINTF { X = (float)p.X, Y = (float)p.Y }).ToArray();
        _ = PdfiumNative.FPDFAnnot_AddInkStroke(annot, native, (nuint)native.Length);
        bounds.Add([.. points]);
    }

    /// <summary>A "V" at the end of the arrow, opening back towards the start.</summary>
    private static List<(double X, double Y)> ArrowHead((double X, double Y) start, (double X, double Y) end, double width)
    {
        var dx = start.X - end.X;
        var dy = start.Y - end.Y;
        var length = Math.Max(Math.Sqrt((dx * dx) + (dy * dy)), 0.001);
        var headLength = Math.Max(8, width * 4);
        (dx, dy) = (dx / length * headLength, dy / length * headLength);
        var angle = ArrowHeadAngle * Math.PI / 180;
        (double X, double Y) Rotate(double a) => (end.X + (dx * Math.Cos(a)) - (dy * Math.Sin(a)), end.Y + (dx * Math.Sin(a)) + (dy * Math.Cos(a)));
        return [Rotate(angle), end, Rotate(-angle)];
    }

    /// <summary>
    /// PDFium writes an appearance stream for annotations that lack one when it lists a page's
    /// annotations for drawing. Drawing a 1×1 bitmap does that now, so the annotation looks right in
    /// every viewer even if the file is saved before the page is shown again.
    /// </summary>
    private static void GenerateAppearances(IntPtr page)
    {
        var bitmap = PdfiumNative.FPDFBitmap_Create(1, 1, 0);
        if (bitmap == IntPtr.Zero)
        {
            return;
        }

        PdfiumNative.FPDF_RenderPageBitmap(bitmap, page, 0, 0, 1, 1, 0, PdfiumNative.FPDF_ANNOT);
        PdfiumNative.FPDFBitmap_Destroy(bitmap);
    }

    /// <summary>PDF date string, e.g. D:20261017213000+07'00'.</summary>
    private static string PdfDate(DateTimeOffset time)
    {
        var offset = time.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        return string.Create(CultureInfo.InvariantCulture, $"D:{time:yyyyMMddHHmmss}{sign}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'");
    }

    /// <summary>Bounding box in PDF page coordinates (y up).</summary>
    private sealed class Bounds
    {
        private double _left = double.MaxValue, _bottom = double.MaxValue, _right = double.MinValue, _top = double.MinValue;

        public bool IsEmpty => _right < _left || _top < _bottom;

        public void Add(params (double X, double Y)[] points)
        {
            foreach (var (x, y) in points)
            {
                _left = Math.Min(_left, x);
                _right = Math.Max(_right, x);
                _bottom = Math.Min(_bottom, y);
                _top = Math.Max(_top, y);
            }
        }

        public PdfiumNative.FS_RECTF ToRect(double padding) => new()
        {
            Left = (float)(_left - padding),
            Bottom = (float)(_bottom - padding),
            Right = (float)(_right + padding),
            Top = (float)(_top + padding),
        };
    }
}
