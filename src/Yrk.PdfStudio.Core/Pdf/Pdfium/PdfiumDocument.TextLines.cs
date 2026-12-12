using System.Globalization;
using System.Text;

namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

/// <summary>Finding a line of existing text and its formatting, for text editing.</summary>
internal sealed partial class PdfiumDocument
{
    private const int ItalicFlag = 1 << 6;
    private const int ForceBoldFlag = 1 << 18;

    public Task<PdfTextLine?> GetTextLineAtAsync(int pageIndex, NormalizedPoint point, CancellationToken cancellationToken = default)
    {
        ValidatePageIndex(pageIndex);
        return _engine.InvokeAsync(() => ReadTextLine(pageIndex, point), PdfWorkPriority.Interactive, cancellationToken);
    }

    private PdfTextLine? ReadTextLine(int pageIndex, NormalizedPoint point)
    {
        var page = GetPage(pageIndex);
        var text = GetTextPage(pageIndex, page);
        if (text == IntPtr.Zero)
        {
            return null;
        }

        var (deviceWidth, deviceHeight) = GetDeviceSize(pageIndex);
        var hit = CharIndexAt(text, page, deviceWidth, deviceHeight, point);
        if (hit < 0)
        {
            // A click in a table row's padding, a little above or below the letters, still means that line.
            var (x, y) = DeviceToPage(page, deviceWidth, deviceHeight, point.X, point.Y);
            hit = PdfiumNative.FPDFText_GetCharIndexAtPos(text, x, y, 40, 16);
        }

        var (buffer, count, _, actual, removed) = ReadTextContent(page, text);
        if (hit < 0 || count <= 0)
        {
            return null;
        }

        hit = actual?.Sources[hit]?.FirstSource ?? hit;
        static bool IsBreak(ushort c) => c is '\r' or '\n';
        while (hit > 0 && IsBreak(buffer[hit]))
        {
            hit--; // A click just below a line can find the line break PDFium adds after it: the line is the one it ends.
        }

        if (IsBreak(buffer[hit]))
        {
            return null;
        }

        // PDFium separates lines with generated CR LF; the line is the run between them.
        var first = hit;
        while (first > 0 && !IsBreak(buffer[first - 1]))
        {
            first--;
        }

        var last = hit;
        while (last + 1 < count && !IsBreak(buffer[last + 1]))
        {
            last++;
        }

        var fontSize = EffectiveFontSize(text, hit);
        (first, last) = JoinPieces(text, buffer, count, first, last, fontSize, removed);
        (first, last) = CellAround(text, first, last, hit, fontSize, removed);
        double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
        double inkBottom = double.PositiveInfinity, inkTop = double.NegativeInfinity;
        for (var i = first; i <= last; i++)
        {
            if (removed?[i] != true && (actual?.Sources[i]?.Bounds ?? CharBounds(text, i)) is { HasInk: true } bounds)
            {
                left = Math.Min(left, bounds.Left);
                right = Math.Max(right, bounds.Right);
                bottom = Math.Min(bottom, bounds.Bottom);
                top = Math.Max(top, bounds.Top);

                // Even the tight char box can have a fallback size for a space with no outline.
                // Keep that box for editing and hit-testing, and omit it from the ink height.
                var unicode = PdfiumNative.FPDFText_GetUnicode(text, i);
                if (Rune.TryCreate((int)unicode, out var rune) && (Rune.IsWhiteSpace(rune)
                    || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format))
                {
                    continue;
                }

                inkBottom = Math.Min(inkBottom, bounds.Bottom);
                inkTop = Math.Max(inkTop, bounds.Top);
            }
        }

        if (left > right)
        {
            return null;
        }

        // The same Thai repairs as copying (sara am circle, sara aa, mark order), so the editor gets the words as they read.
        var repaired = RepairedTextOf(page, text);
        var lineText = new string((repaired is null
            ? buffer.AsSpan(first, last - first + 1).ToArray().Select(u => (char)u)
            : repaired.Where(e => e.Source >= first && e.Source <= last).Select(e => e.C))
            .Where(c => c is not ('\r' or '\n')).ToArray()).Trim();
        _ = PdfiumNative.FPDFText_GetFillColor(text, hit, out var red, out var green, out var blue, out _);
        var (fontName, flags) = FontInfo(text, hit);
        var weight = PdfiumNative.FPDFText_GetFontWeight(text, hit);

        _ = PdfiumNative.FPDFText_GetCharOrigin(text, first, out var originX, out var originY);
        _ = PdfiumNative.FPDF_PageToDevice(page, 0, 0, deviceWidth, deviceHeight, 0, originX, originY, out var deviceX, out var deviceY);

        return new PdfTextLine(
            pageIndex,
            lineText,
            ToNormalized(page, deviceWidth, deviceHeight, left, top, right, bottom),
            new NormalizedPoint((double)deviceX / deviceWidth, (double)deviceY / deviceHeight),
            fontSize > 0 ? fontSize : 12,
            new PdfColor((byte)red, (byte)green, (byte)blue),
            fontName,
            weight >= 600 || (flags & ForceBoldFlag) != 0 || fontName.Contains("Bold", StringComparison.OrdinalIgnoreCase),
            (flags & ItalicFlag) != 0 || fontName.Contains("Italic", StringComparison.OrdinalIgnoreCase) || fontName.Contains("Oblique", StringComparison.OrdinalIgnoreCase))
        {
            InkHeightPoints = inkTop > inkBottom ? inkTop - inkBottom : null,
        };
    }

    /// <summary>
    /// PDFium sometimes starts a new line in the middle of one (a raised Thai mark can do it, leaving "ง" of "ติ้ง"
    /// on a line of its own). Pieces on either side that sit on the same line and touch it are joined to it.
    /// </summary>
    private static (int First, int Last) JoinPieces(IntPtr text, ushort[] buffer, int count, int first, int last, double fontSize, bool[]? removed)
    {
        static bool IsBreak(ushort c) => c is '\r' or '\n';
        var gap = Math.Max(fontSize, 1) * 1.5;
        (double Left, double Right, double Bottom, double Top)? Band(int from, int to)
        {
            double left = double.MaxValue, right = double.MinValue, bottom = double.MaxValue, top = double.MinValue;
            for (var i = from; i <= to; i++)
            {
                if (removed?[i] != true && PdfiumNative.FPDFText_GetCharBox(text, i, out var l, out var r, out var b, out var t) != 0 && r > l && t > b)
                {
                    (left, right, bottom, top) = (Math.Min(left, l), Math.Max(right, r), Math.Min(bottom, b), Math.Max(top, t));
                }
            }

            return left > right ? null : (left, right, bottom, top);
        }

        bool SameLine((double Left, double Right, double Bottom, double Top) a, (double Left, double Right, double Bottom, double Top) b, bool after)
        {
            var overlap = Math.Min(a.Top, b.Top) - Math.Max(a.Bottom, b.Bottom);
            var distance = after ? b.Left - a.Right : a.Left - b.Right;
            return distance > -fontSize && distance <= gap && overlap > 0.5 * Math.Min(a.Top - a.Bottom, b.Top - b.Bottom);
        }

        for (var joined = 0; joined < 8; joined++)
        {
            if (Band(first, last) is not { } line)
            {
                break;
            }

            // The piece after.
            var start = last + 1;
            while (start < count && IsBreak(buffer[start]))
            {
                start++;
            }

            var end = start;
            while (end + 1 < count && !IsBreak(buffer[end + 1]))
            {
                end++;
            }

            if (start > last + 1 && start < count && Band(start, end) is { } next && SameLine(line, next, after: true))
            {
                last = end;
                continue;
            }

            // The piece before.
            end = first - 1;
            while (end >= 0 && IsBreak(buffer[end]))
            {
                end--;
            }

            start = end;
            while (start > 0 && !IsBreak(buffer[start - 1]))
            {
                start--;
            }

            if (end < first - 1 && end >= 0 && Band(start, end) is { } previous && SameLine(line, previous, after: false))
            {
                first = start;
                continue;
            }

            break;
        }

        return (first, last);
    }

    /// <summary>
    /// The part of the line around <paramref name="hit"/> that belongs together. PDFium reads a table row as one
    /// line, so a gap wider than about one and a half letters (between columns) ends the part: editing a cell
    /// must not move the other cells of its row.
    /// </summary>
    private static (int First, int Last) CellAround(IntPtr text, int first, int last, int hit, double fontSize, bool[]? removed)
    {
        var gap = Math.Max(fontSize, 1) * 1.5;
        bool Box(int i, out double l, out double r)
        {
            l = r = 0;
            return removed?[i] != true && PdfiumNative.FPDFText_IsGenerated(text, i) != 1
                && PdfiumNative.FPDFText_GetCharBox(text, i, out l, out r, out _, out _) != 0 && r > l;
        }

        // Start from a character that has a box (the click can land on a generated space).
        var start = hit;
        while (start <= last && !Box(start, out _, out _))
        {
            start++;
        }

        if (start > last)
        {
            return (first, last);
        }

        Box(start, out var edgeLeft, out var edgeRight);
        var cellFirst = start;
        for (var i = start - 1; i >= first; i--)
        {
            if (Box(i, out var l, out var r))
            {
                if (edgeLeft - r > gap)
                {
                    break;
                }

                cellFirst = i;
                edgeLeft = Math.Min(edgeLeft, l);
            }
        }

        var cellLast = start;
        for (var i = start + 1; i <= last; i++)
        {
            if (Box(i, out var l, out var r))
            {
                if (l - edgeRight > gap)
                {
                    break;
                }

                cellLast = i;
                edgeRight = Math.Max(edgeRight, r);
            }
        }

        return (cellFirst, cellLast);
    }

    /// <summary>
    /// The font size as it appears on the page: the size set in the content times the text matrix and page
    /// scaling. Many PDFs (browsers, printers, converters) set size 1 and scale with the matrix, or draw at
    /// 0.75 pixels per point, so the content's own size alone can be far too small or too large.
    /// </summary>
    internal static double EffectiveFontSize(IntPtr text, int index)
    {
        var size = PdfiumNative.FPDFText_GetFontSize(text, index);
        if (PdfiumNative.FPDFText_GetMatrix(text, index, out var m) != 0)
        {
            var scale = Math.Sqrt((m.C * (double)m.C) + (m.D * (double)m.D)); // Length of the matrix's vertical axis.
            if (scale > 1e-6 && double.IsFinite(scale))
            {
                size *= scale;
            }
        }

        return size;
    }

    private static (string Name, int Flags) FontInfo(IntPtr text, int index)
    {
        var length = PdfiumNative.FPDFText_GetFontInfo(text, index, null, 0, out var flags);
        if (length == 0)
        {
            return (string.Empty, flags);
        }

        var bytes = new byte[length];
        _ = PdfiumNative.FPDFText_GetFontInfo(text, index, bytes, length, out flags);
        var name = Encoding.UTF8.GetString(bytes).TrimEnd('\0');

        // Subset fonts are named like "ABCDEF+Sarabun-Bold".
        var plus = name.IndexOf('+');
        if (plus == 6 && name[..6].All(char.IsAsciiLetterUpper))
        {
            name = name[(plus + 1)..];
        }

        return (name, flags);
    }
}
