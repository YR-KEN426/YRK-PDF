using Yrk.PdfStudio.Core.Pdf.Measure;

namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

/// <summary>Snap points for measuring, read from the page's path objects.</summary>
internal sealed partial class PdfiumDocument
{
    private const int MaxSnapPoints = 400_000;
    private const int MaxFormDepth = 8;

    public Task<IReadOnlyList<PdfSnapPoint>> GetSnapPointsAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(pageIndex);
        return _engine.InvokeAsync(() => (IReadOnlyList<PdfSnapPoint>)ReadSnapPoints(pageIndex, cancellationToken), PdfWorkPriority.Background, cancellationToken);
    }

    private PdfSnapData ReadSnapPoints(int pageIndex, CancellationToken token)
    {
        var page = GetPage(pageIndex);
        var (ax, ay, bx, by, cx, cy) = DisplayTransform(page);

        var seen = new Dictionary<(long, long), int>();
        var points = new PdfSnapData();
        int lineCount = 0;
        void Line((double X, double Y) a, (double X, double Y) b)
        {
            if (points.Lines is not { } lines || a == b || !double.IsFinite(a.X) || !double.IsFinite(a.Y)
                || !double.IsFinite(b.X) || !double.IsFinite(b.Y)) return;
            if (++lineCount > PdfSnapIndex.MaxLines)
            {
                points.Lines = null;
                return;
            }

            lines.Add(new PdfSnapLine(cx + a.X * ax + a.Y * bx, cy + a.X * ay + a.Y * by,
                cx + b.X * ax + b.Y * bx, cy + b.X * ay + b.Y * by));
        }

        void Add(double x, double y, PdfSnapKind kind)
        {
            var u = cx + (x * ax) + (y * bx);
            var v = cy + (x * ay) + (y * by);
            if (!(u >= 0 && u <= 1 && v >= 0 && v <= 1) || points.Count >= MaxSnapPoints)
            {
                return;
            }

            // Preserve the legacy list for fallback. Promote a coincident middle only
            // when the entire line index fits, without changing the original point cap.
            var key = ((long)Math.Round(u * 1e5), (long)Math.Round(v * 1e5));
            if (seen.TryAdd(key, points.Count))
            {
                points.Add(new PdfSnapPoint(u, v, kind));
            }
            else if (kind == PdfSnapKind.End && points.Lines != null)
            {
                int index = seen[key];
                if (points[index].Kind == PdfSnapKind.Middle)
                    points.EndOverrides.TryAdd(index, new PdfSnapPoint(u, v, kind));
            }
        }

        var count = PdfiumNative.FPDFPage_CountObjects(page);
        for (var i = 0; i < count && (points.Count < MaxSnapPoints || points.Lines != null); i++)
        {
            token.ThrowIfCancellationRequested();
            Collect(PdfiumNative.FPDFPage_GetObject(page, i), Identity, 0, Add, Line, token);
        }

        return points;
    }

    private static readonly double[] Identity = [1, 0, 0, 1, 0, 0];

    /// <summary>Adds the snap points of one object; <paramref name="parent"/> maps its space to page space.</summary>
    private static void Collect(IntPtr pageObject, double[] parent, int depth, Action<double, double, PdfSnapKind> add,
        Action<(double X, double Y), (double X, double Y)> line, CancellationToken token)
    {
        if (pageObject == IntPtr.Zero || depth > MaxFormDepth)
        {
            return;
        }

        var type = PdfiumNative.FPDFPageObj_GetType(pageObject);
        if (type is not (PdfiumNative.FPDF_PAGEOBJ_PATH or PdfiumNative.FPDF_PAGEOBJ_FORM))
        {
            return;
        }

        var own = PdfiumNative.FPDFPageObj_GetMatrix(pageObject, out var m) != 0
            ? new double[] { m.A, m.B, m.C, m.D, m.E, m.F }
            : Identity;
        var matrix = Multiply(own, parent);

        if (type == PdfiumNative.FPDF_PAGEOBJ_FORM)
        {
            var children = PdfiumNative.FPDFFormObj_CountObjects(pageObject);
            for (var i = 0; i < children; i++)
            {
                token.ThrowIfCancellationRequested();
                Collect(PdfiumNative.FPDFFormObj_GetObject(pageObject, (uint)i), matrix, depth + 1, add, line, token);
            }

            return;
        }

        (double X, double Y) Map(float x, float y) => ((x * matrix[0]) + (y * matrix[2]) + matrix[4], (x * matrix[1]) + (y * matrix[3]) + matrix[5]);

        var segments = PdfiumNative.FPDFPath_CountSegments(pageObject);
        (double X, double Y) current = default, start = default;
        var bezier = 0;
        for (var i = 0; i < segments; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            var segment = PdfiumNative.FPDFPath_GetPathSegment(pageObject, i);
            if (segment == IntPtr.Zero || PdfiumNative.FPDFPathSegment_GetPoint(segment, out var sx, out var sy) == 0)
            {
                continue;
            }

            var point = Map(sx, sy);
            switch (PdfiumNative.FPDFPathSegment_GetType(segment))
            {
                case PdfiumNative.FPDF_SEGMENT_MOVETO:
                    start = point;
                    bezier = 0;
                    add(point.X, point.Y, PdfSnapKind.End);
                    break;
                case PdfiumNative.FPDF_SEGMENT_LINETO:
                    bezier = 0;
                    add(point.X, point.Y, PdfSnapKind.End);
                    line(current, point);
                    add((current.X + point.X) / 2, (current.Y + point.Y) / 2, PdfSnapKind.Middle);
                    break;
                case PdfiumNative.FPDF_SEGMENT_BEZIERTO:
                    // Two control points, then the end point: only the end lies on the curve.
                    if (++bezier % 3 == 0)
                    {
                        add(point.X, point.Y, PdfSnapKind.End);
                    }

                    break;
            }

            current = point;
            if (PdfiumNative.FPDFPathSegment_GetClose(segment) != 0 && current != start)
            {
                line(current, start);
                add((current.X + start.X) / 2, (current.Y + start.Y) / 2, PdfSnapKind.Middle);
                current = start;
            }
        }
    }

    /// <summary>PDF matrices act on row vectors: applying <paramref name="first"/> then <paramref name="then"/>.</summary>
    private static double[] Multiply(double[] first, double[] then) =>
    [
        (first[0] * then[0]) + (first[1] * then[2]),
        (first[0] * then[1]) + (first[1] * then[3]),
        (first[2] * then[0]) + (first[3] * then[2]),
        (first[2] * then[1]) + (first[3] * then[3]),
        (first[4] * then[0]) + (first[5] * then[2]) + then[4],
        (first[4] * then[1]) + (first[5] * then[3]) + then[5],
    ];
}
