namespace Yrk.PdfStudio.Core.Pdf.Measure;

internal readonly record struct PdfSnapLine(double X, double Y, double U, double V)
{
    internal double Dx => U - X;
    internal double Dy => V - Y;

    internal bool Near(double x, double y, double radius)
    {
        var t = Math.Clamp(((x - X) * Dx + (y - Y) * Dy) / (Dx * Dx + Dy * Dy), 0, 1);
        var dx = X + t * Dx - x;
        var dy = Y + t * Dy - y;
        return dx * dx + dy * dy <= radius * radius;
    }

    internal bool Crosses(PdfSnapLine other, out double x, out double y)
    {
        x = y = 0;
        var det = Dx * other.Dy - Dy * other.Dx;
        if (Math.Abs(det) <= 1e-13 * Math.Sqrt((Dx * Dx + Dy * Dy) * (other.Dx * other.Dx + other.Dy * other.Dy)))
            return false;

        var dx = other.X - X;
        var dy = other.Y - Y;
        var t = (dx * other.Dy - dy * other.Dx) / det;
        var u = (dx * Dy - dy * Dx) / det;
        if (!(t >= 0 && t <= 1 && u >= 0 && u <= 1)) return false;
        x = X + t * Dx;
        y = Y + t * Dy;
        return true;
    }
}

// Keep the existing point-list contract for callers that only consume ends and middles.
internal sealed class PdfSnapData : List<PdfSnapPoint>
{
    internal Dictionary<int, PdfSnapPoint> EndOverrides { get; } = [];
    internal List<PdfSnapLine>? Lines { get; set; } = [];
}

public sealed partial class PdfSnapIndex
{
    internal const int MaxLines = 400_000;
    private const int Side = 128;
    private const int MaxNearby = 256;
    private const int MaxVisits = 65536;
    // Reserve space for array headers, the extraction buffer (up to 524288 segments),
    // endpoint overrides (up to 400k dictionary entries), transformed doubles and the prefix table, including during construction.
    private const int MaxReferences = (100_000_000 - 4096 - 24_000_000 - (524288 + MaxLines) * 32 - (Side * Side + 1) * sizeof(int)) / sizeof(int);
    private readonly PdfSnapLine[] _lines = [];
    private readonly int[] _offsets = [];
    private readonly int[] _ids = [];
    internal bool HasLines => _lines.Length != 0;

    /// <summary>Nothing to snap to on the page, as in a scan.</summary>
    public bool IsEmpty => Count == 0 && !HasLines;

    internal PdfSnapIndex(IEnumerable<PdfSnapPoint> points, double width, double height, IReadOnlyList<PdfSnapLine>? lines,
        CancellationToken token = default)
    {
        _width = width;
        _height = height;
        if (!(width > 0 && height > 0 && double.IsFinite(width) && double.IsFinite(height))) return;
        var source = points as List<PdfSnapPoint> ?? points.ToList();
        // Bound sparse-page memory without collapsing wide drawings into the last cell.
        var sideLimit = Math.Clamp((int)Math.Sqrt(source.Count * 6.0), 16, 2048);
        _columns = (int)Math.Min(width / 8 + 1, sideLimit);
        _rows = (int)Math.Min(height / 8 + 1, sideLimit);
        _cellWidth = Math.Max(8, width / _columns);
        _cellHeight = Math.Max(8, height / _rows);
        if (source.Count > 0)
        {
            _heads = new int[_columns * _rows];
            _points = new PdfSnapPoint[source.Count];
            _next = new int[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                var point = source[i];
                if (!(point.X >= 0 && point.X <= 1 && point.Y >= 0 && point.Y <= 1)) continue;
                var (col, row) = Cell(point.X * width, point.Y * height);
                int cell = row * _columns + col;
                _points[Count] = point;
                _next[Count] = _heads[cell];
                _heads[cell] = ++Count;
            }
        }

        if (lines is not { Count: > 0 and <= MaxLines }) return;

        // Count references first. A dense page either fits in full or gets point-only snapping.
        var offsets = new int[Side * Side + 1];
        var total = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            if (SingleCell(lines[i], out int single))
            {
                if (++total > MaxReferences) return;
                offsets[single]++;
                continue;
            }
            foreach (int cell in Cells(lines[i]))
            {
                if (++total > MaxReferences) return;
                offsets[cell]++;
            }
        }
        if (total == 0) return;
        for (int i = 1; i < offsets.Length; i++) offsets[i] += offsets[i - 1];

        if (points is PdfSnapData data)
        {
            foreach (var (index, end) in data.EndOverrides) _points[index] = end;
        }
        _offsets = offsets;
        _ids = new int[total];
        _lines = new PdfSnapLine[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            var line = lines[i];
            _lines[i] = new(line.X * width, line.Y * height, line.U * width, line.V * height);
            if (SingleCell(line, out int single))
            {
                _ids[--offsets[single]] = i;
                continue;
            }
            foreach (int cell in Cells(line)) _ids[--offsets[cell]] = i;
        }
    }

    private static int Bin(double value) => (int)Math.Clamp(value * Side, 0, Side - 1);

    private static bool SingleCell(PdfSnapLine line, out int cell)
    {
        int col = Bin(line.X), row = Bin(line.Y);
        cell = row * Side + col;
        return line.X >= 0 && line.X <= 1 && line.Y >= 0 && line.Y <= 1 &&
            line.U >= 0 && line.U <= 1 && line.V >= 0 && line.V <= 1 &&
            (line.X != line.U || line.Y != line.V) && col == Bin(line.U) && row == Bin(line.V);
    }

    // Intersect the segment with each page row before indexing its horizontal span.
    private static IEnumerable<int> Cells(PdfSnapLine line)
    {
        if (!double.IsFinite(line.Dx) || !double.IsFinite(line.Dy) || (line.Dx == 0 && line.Dy == 0)
            || Math.Max(line.X, line.U) < 0 || Math.Min(line.X, line.U) > 1
            || Math.Max(line.Y, line.V) < 0 || Math.Min(line.Y, line.V) > 1) yield break;
        int last = Bin(Math.Max(line.Y, line.V));
        for (int row = Bin(Math.Min(line.Y, line.V)); row <= last; row++)
        {
            double a = line.X, b = line.U;
            if (line.Dy != 0)
            {
                a = line.X + line.Dx * Math.Clamp(((double)row / Side - line.Y) / line.Dy, 0, 1);
                b = line.X + line.Dx * Math.Clamp(((double)(row + 1) / Side - line.Y) / line.Dy, 0, 1);
            }
            if (Math.Max(a,b) < 0 || Math.Min(a,b) > 1) continue;
            int right = Bin(Math.Max(a,b));
            for (int col = Bin(Math.Min(a,b)); col <= right; col++) yield return row * Side + col;
        }
    }

    internal readonly record struct Work(int Cells, int Visits, int Pairs);

    private PdfSnapPoint? FindLines(double px, double py, double radius, (double X, double Y)? from,
        PdfSnapPoint? middle, out Work work)
    {
        int cells = 0, visits = 0, pairs = 0;
        work = default;
        if (!HasLines) return middle;
        Span<int> nearby = stackalloc int[MaxNearby];
        int count = 0;
        int right = Bin((px + radius) / _width), bottom = Bin((py + radius) / _height);
        for (int row = Bin((py - radius) / _height); row <= bottom; row++)
        {
            for (int col = Bin((px - radius) / _width); col <= right; col++)
            {
                int cell = row * Side + col;
                cells++;
                var ids = _ids.AsSpan(_offsets[cell], _offsets[cell + 1] - _offsets[cell]);
                if (visits + ids.Length > MaxVisits)
                {
                    work = new(cells, visits, 0);
                    return middle;
                }
                visits += ids.Length;
                foreach (var id in ids)
                {
                    if (!_lines[id].Near(px, py, radius) || nearby[..count].Contains(id)) continue;
                    // Never rank a partial set: overflow must be independent of PDF order.
                    if (count == MaxNearby)
                    {
                        work = new(cells, visits, 0);
                        return middle;
                    }
                    nearby[count++] = id;
                }
            }
        }

        PdfSnapPoint? best = middle;
        double bestDistance = double.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var line = _lines[nearby[i]];
            for (int j = 0; j < i; j++)
            {
                pairs++;
                var other = _lines[nearby[j]];
                // Use a canonical operand order so rounding stays the same after a shuffle.
                bool first = line.X < other.X || (line.X == other.X && (line.Y < other.Y ||
                    (line.Y == other.Y && (line.U < other.U || (line.U == other.U && line.V < other.V)))));
                if ((first ? line : other).Crosses(first ? other : line, out var x, out var y))
                    Consider(x, y, PdfSnapKind.Intersection);
            }
        }
        work = new(cells, visits, pairs);
        if (best != null || from is not { } origin) return best;

        double ox = origin.X * _width, oy = origin.Y * _height;
        double dx = px - ox, dy = py - oy;
        double limit = (dx * dx + dy * dy) * Math.Pow(Math.Sin(Math.PI / 60), 2);
        if (!(limit > 0)) return null;
        for (int i = 0; i < count; i++)
        {
            var line = _lines[nearby[i]];
            Project(line.Dx, line.Dy, PdfSnapKind.Parallel);
            Project(-line.Dy, line.Dx, PdfSnapKind.Perpendicular);
        }
        return best;

        void Project(double vx, double vy, PdfSnapKind kind)
        {
            var lengthSquared = vx * vx + vy * vy;
            var cross = dx * vy - dy * vx;
            if (cross * cross > limit * lengthSquared) return;
            var t = (dx * vx + dy * vy) / lengthSquared;
            Consider(ox + t * vx, oy + t * vy, kind);
        }

        void Consider(double x, double y, PdfSnapKind kind)
        {
            if (!(x >= 0 && x <= _width && y >= 0 && y <= _height)) return;
            double distance = (x - px) * (x - px) + (y - py) * (y - py);
            if (distance > radius * radius) return;
            var candidate = new PdfSnapPoint(x / _width, y / _height, kind);
            if (best is null || best.Value.Kind == PdfSnapKind.Middle || distance < bestDistance ||
                (distance == bestDistance && Earlier(candidate, best.Value)))
            {
                best = candidate;
                bestDistance = distance;
            }
        }
    }
}
