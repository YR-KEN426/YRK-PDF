namespace Yrk.PdfStudio.Core.Pdf.Measure;

public enum PdfSnapKind
{
    /// <summary>The end of a line or curve (corners, line ends).</summary>
    End,

    /// <summary>The middle of a straight line.</summary>
    Middle,
    Intersection,
    Perpendicular,
    Parallel,
}

/// <summary>A point to snap to, relative to the page as displayed (0..1).</summary>
public readonly record struct PdfSnapPoint(double X, double Y, PdfSnapKind Kind);

/// <summary>
/// Finds the nearest snap point quickly: points are kept in a grid of square cells (in page points), so
/// a query only looks at the cells around the cursor even on drawings with hundreds of thousands of lines.
/// </summary>
public sealed partial class PdfSnapIndex
{
    private readonly double _cellWidth;
    private readonly double _cellHeight;

    private readonly double _width;
    private readonly double _height;
    private readonly int[] _heads = [];
    private readonly int[] _next = [];
    private readonly PdfSnapPoint[] _points = [];
    private readonly int _columns;
    private readonly int _rows;

    /// <param name="points">Pass the result of GetSnapPointsAsync directly to include straight segments.</param>
    /// <param name="token">Cancellation while building the page grids.</param>
    /// <param name="width">Page width as displayed, in points.</param>
    /// <param name="height">Page height as displayed, in points.</param>
    public PdfSnapIndex(IEnumerable<PdfSnapPoint> points, double width, double height, CancellationToken token = default)
        : this(points, width, height, (points as PdfSnapData)?.Lines, token)
    {
    }

    public int Count { get; }

    /// <summary>Search in displayed points. The optional normalized start enables direction snapping.</summary>
    public PdfSnapPoint? Nearest(double x, double y, double radius, (double X, double Y)? from = null) =>
        Nearest(x, y, radius, from, out _);

    internal PdfSnapPoint? Nearest(double x, double y, double radius, (double X, double Y)? from, out Work work)
    {
        work = default;
        if (!(x >= 0 && x <= 1 && y >= 0 && y <= 1 && radius >= 0 && double.IsFinite(radius))
            || !(_width > 0 && _height > 0)) return null;
        double px = x * _width, py = y * _height;
        var (cx0, cy0) = Cell(Math.Max(0, px - radius), Math.Max(0, py - radius));
        var (cx1, cy1) = Cell(Math.Min(_width, px + radius), Math.Min(_height, py + radius));
        PdfSnapPoint? best = null;
        var bestDistance = double.PositiveInfinity;
        if (_heads.Length != 0 && (cx1 - cx0 + 1.0) * (cy1 - cy0 + 1.0) > MaxVisits)
        {
            for (int i = 0; i < _heads.Length; i++) Check(_heads[i]);
        }
        else if (_heads.Length != 0)
        {
            for (var cx = cx0; cx <= cx1; cx++)
            {
                for (var cy = cy0; cy <= cy1; cy++)
                {
                    Check(_heads[cy * _columns + cx]);
                }
            }
        }

        return best is { Kind: PdfSnapKind.End } ? best : FindLines(px, py, radius, from, best, out work);

        void Check(int head)
        {
            for (int i = head - 1; i >= 0; i = _next[i] - 1)
            {
                var point = _points[i];
                var dx = point.X * _width - px;
                var dy = point.Y * _height - py;
                var distance = dx * dx + dy * dy;
                if (distance > radius * radius) continue;
                if (best is null || point.Kind < best.Value.Kind || (point.Kind == best.Value.Kind &&
                    (distance < bestDistance || (distance == bestDistance && Earlier(point, best.Value)))))
                {
                    best = point;
                    bestDistance = distance;
                }
            }
        }
    }

    private static bool Earlier(PdfSnapPoint a, PdfSnapPoint b) =>
        a.X < b.X || (a.X == b.X && (a.Y < b.Y || (a.Y == b.Y && a.Kind < b.Kind)));

    private (int, int) Cell(double x, double y) =>
        ((int)Math.Min(x / _cellWidth, _columns - 1), (int)Math.Min(y / _cellHeight, _rows - 1));
}
