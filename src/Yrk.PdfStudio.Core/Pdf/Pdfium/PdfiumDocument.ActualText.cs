namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

internal sealed partial class PdfiumDocument
{
    private static readonly byte[] ActualTextKey = "ActualText\0"u8.ToArray();

    private (IntPtr Text, TextContent Content)? _textContentCache;

    private TextContent ReadTextContent(IntPtr page, IntPtr text)
    {
        if (_textContentCache is { } cached && cached.Text == text)
        {
            return cached.Content;
        }

        var count = text == IntPtr.Zero ? 0 : Math.Max(0, PdfiumNative.FPDFText_CountChars(text));
        var chars = new ushort[count + 1];
        var written = count > 0 ? PdfiumNative.FPDFText_GetText(text, 0, count, chars) : 0;
        ActualTextPage? actual = null;
        bool[]? removed = null;
        try
        {
            if (count > 0 && !TryReadActualText(page, text, chars, count, written, out actual))
            {
                removed = RepeatedText(text, chars, count);
            }
        }
        catch (EntryPointNotFoundException)
        {
            removed = RepeatedText(text, chars, count);
        }

        var content = new TextContent(chars, count, written, actual, removed ?? actual?.Removed);
        _textContentCache = (text, content);
        return content;
    }

    private static bool TryReadActualText(IntPtr page, IntPtr text, ushort[] chars, int count, int written, out ActualTextPage? actual)
    {
        actual = null;
        var clusters = new Dictionary<IntPtr, ActualTextCluster>();
        var objects = new Dictionary<IntPtr, ActualTextCluster>();
        if (!ReadActualTextObjects(page, Identity, 0, clusters, objects))
        {
            return false;
        }

        if (objects.Count == 0)
        {
            return true;
        }

        // The indices must refer to the same characters in GetText and GetTextObject.
        if (written != count + 1)
        {
            return false;
        }

        var sources = new ActualTextCluster?[count];
        var removed = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var obj = PdfiumNative.FPDFText_GetTextObject(text, i);
            if (obj == IntPtr.Zero && PdfiumNative.FPDFText_IsGenerated(text, i) != 1)
            {
                return false;
            }

            if (!objects.TryGetValue(obj, out var cluster))
            {
                continue;
            }

            sources[i] = cluster;
            if (cluster.FirstSource < 0)
            {
                cluster.FirstSource = i;
                cluster.TextObject = obj;
            }

            if (obj == cluster.TextObject)
            {
                cluster.LastSource = i;
            }
            else
            {
                removed[i] = true;
            }
        }

        var keptSpaces = RemoveGeneratedSpaces(text, chars, sources, removed);
        actual = new ActualTextPage(sources, removed, keptSpaces);
        return true;
    }

    private static bool ReadActualTextObjects(IntPtr container, double[] matrix, int depth,
        Dictionary<IntPtr, ActualTextCluster> clusters, Dictionary<IntPtr, ActualTextCluster> objects)
    {
        if (depth > MaxFormDepth)
        {
            return false;
        }

        var count = depth == 0 ? PdfiumNative.FPDFPage_CountObjects(container) : PdfiumNative.FPDFFormObj_CountObjects(container);
        for (var i = 0; i < count; i++)
        {
            var obj = depth == 0 ? PdfiumNative.FPDFPage_GetObject(container, i) : PdfiumNative.FPDFFormObj_GetObject(container, (uint)i);
            if (obj == IntPtr.Zero)
            {
                return false;
            }

            var type = PdfiumNative.FPDFPageObj_GetType(obj);
            if (type == PdfiumNative.FPDF_PAGEOBJ_FORM)
            {
                if (PdfiumNative.FPDFPageObj_GetMatrix(obj, out var m) == 0
                    || !ReadActualTextObjects(obj, Multiply([m.A, m.B, m.C, m.D, m.E, m.F], matrix), depth + 1, clusters, objects))
                {
                    return false;
                }
            }
            else if (type == PdfiumNative.FPDF_PAGEOBJ_TEXT)
            {
                if (!ReadActualTextObject(obj, matrix, clusters, objects))
                {
                    return false;
                }
            }
        }

        return count >= 0;
    }

    private static bool ReadActualTextObject(IntPtr obj, double[] matrix,
        Dictionary<IntPtr, ActualTextCluster> clusters, Dictionary<IntPtr, ActualTextCluster> objects)
    {
        var count = PdfiumNative.FPDFPageObj_CountMarks(obj);
        for (var i = count - 1; i >= 0; i--)
        {
            var mark = PdfiumNative.FPDFPageObj_GetMark(obj, (uint)i);
            if (mark == IntPtr.Zero)
            {
                return false;
            }

            if (!clusters.TryGetValue(mark, out var cluster))
            {
                if (PdfiumNative.FPDFPageObjMark_GetParamStringValue(mark, ActualTextKey, null, 0, out var bytes) == 0
                    || bytes <= sizeof(char)) // UTF-16LE byte count includes the terminating NUL.
                {
                    continue;
                }

                // Text objects within one BDC share the same mark handle.
                clusters.Add(mark, cluster = new ActualTextCluster());
            }

            if (PdfiumNative.FPDFPageObj_GetBounds(obj, out var l, out var b, out var r, out var t) == 0)
            {
                return false;
            }

            // Include objects that PDFium drew but did not give any characters.
            var bounds = new TextBounds(l, b, r, t).Transform(matrix);
            cluster.Bounds = cluster.Bounds is { } previous ? previous.Union(bounds) : bounds;
            if (bounds.HasInk)
            {
                cluster.Ink.Add(bounds);
            }

            return objects.TryAdd(obj, cluster);
        }

        return count >= 0;
    }

    private static HashSet<int> RemoveGeneratedSpaces(IntPtr text, ushort[] chars, ActualTextCluster?[] sources, bool[] removed)
    {
        var before = -1;
        var repeat = false;
        var repeatsPrevious = false;
        var spaces = new List<int>();
        var keptSpaces = new HashSet<int>();
        for (var i = 0; i <= sources.Length; i++)
        {
            if (i < sources.Length)
            {
                if (removed[i])
                {
                    repeat = true;
                    repeatsPrevious |= before >= 0 && sources[before] == sources[i];
                    continue;
                }

                if (chars[i] == ' ' && PdfiumNative.FPDFText_IsGenerated(text, i) == 1)
                {
                    spaces.Add(i);
                    continue;
                }
            }

            var after = i < sources.Length && chars[i] is not ('\r' or '\n') ? i : -1;
            if (spaces.Count > 0 && (repeat || before >= 0 && sources[before] is not null || after >= 0 && sources[after] is not null))
            {
                // A copy can leave spaces on either side. Keep one when the drawn letters have a word gap.
                var keep = before >= 0 && after >= 0 && !char.IsWhiteSpace((char)chars[before]) && !char.IsWhiteSpace((char)chars[after])
                    && HasWordGap(text, sources, before, after, repeat && !repeatsPrevious, spaces);
                if (keep)
                {
                    keptSpaces.Add(spaces[0]);
                }

                for (var j = keep ? 1 : 0; j < spaces.Count; j++)
                {
                    removed[spaces[j]] = true;
                }
            }

            spaces.Clear();
            repeat = false;
            repeatsPrevious = false;
            before = after;
        }

        return keptSpaces;
    }

    private static bool HasWordGap(IntPtr text, ActualTextCluster?[] sources, int before, int after, bool displaced, List<int> spaces)
    {
        var first = sources[before]?.Bounds ?? CharBounds(text, before);
        var second = sources[after]?.Bounds ?? CharBounds(text, after);
        if (first is null || second is null || PdfiumNative.FPDFText_GetMatrix(text, before, out var matrix) == 0)
        {
            return true;
        }

        var axis = Math.Sqrt((matrix.A * (double)matrix.A) + (matrix.B * (double)matrix.B));
        var size = EffectiveFontSize(text, before);
        if (axis <= 0 || size <= 0)
        {
            return true;
        }

        var em = size * axis;
        var normalX = -matrix.B;
        var normalY = matrix.A;
        if (first.Value.EndAlong(normalX, normalY) < second.Value.StartAlong(normalX, normalY)
            || second.Value.EndAlong(normalX, normalY) < first.Value.StartAlong(normalX, normalY))
        {
            return true; // PDFium can separate lines with a space inside a form.
        }

        var end = first.Value.EndAlong(matrix.A, matrix.B);
        var gap = second.Value.StartAlong(matrix.A, matrix.B) - end;
        if (gap < 0.2 * em)
        {
            return false;
        }

        // A space anchored to an earlier cluster's copy can land after an intervening letter in the text.
        // Keep visible column gaps even when PDFium put their space at the wrong position.
        return !displaced || gap >= 1.5 * em || spaces.Exists(i =>
            CharBounds(text, i) is not { } bounds || bounds.EndAlong(matrix.A, matrix.B) >= end - (0.2 * em));
    }

    private static TextBounds? CharBounds(IntPtr text, int index) =>
        PdfiumNative.FPDFText_GetCharBox(text, index, out var l, out var r, out var b, out var t) != 0 ? new TextBounds(l, b, r, t) : null;

    private static List<NormalizedRect> ActualTextRects(
        IntPtr page, int width, int height, IntPtr text, ReadOnlySpan<ReadChar> hit, ActualTextPage actual)
    {
        var rects = new List<NormalizedRect>();
        var seen = new HashSet<ActualTextCluster>();
        void Add(TextBounds box) => rects.Add(ToNormalized(page, width, height, box.Left, box.Top, box.Right, box.Bottom));

        foreach (var ch in hit)
        {
            // Use only the matched characters and the objects that drew their clusters.
            if (actual.Sources[ch.Source] is { } cluster)
            {
                if (seen.Add(cluster))
                {
                    cluster.Ink.ForEach(Add);
                }
            }
            else if (!char.IsWhiteSpace(ch.C) && CharBounds(text, ch.Source) is { HasInk: true } box)
            {
                Add(box);
            }
        }

        return rects;
    }

    private sealed record TextContent(ushort[] Chars, int Count, int Written, ActualTextPage? Actual, bool[]? Removed);

    private sealed record ActualTextPage(ActualTextCluster?[] Sources, bool[] Removed, HashSet<int> KeptSpaces);

    private sealed class ActualTextCluster
    {
        public IntPtr TextObject { get; set; }
        public int FirstSource { get; set; } = -1;
        public int LastSource { get; set; }
        public TextBounds? Bounds { get; set; }
        public List<TextBounds> Ink { get; } = [];
    }

    private readonly record struct TextBounds(double Left, double Bottom, double Right, double Top)
    {
        public bool HasInk => Right > Left && Top > Bottom;

        public TextBounds Union(TextBounds other) =>
            new(Math.Min(Left, other.Left), Math.Min(Bottom, other.Bottom), Math.Max(Right, other.Right), Math.Max(Top, other.Top));

        public double StartAlong(double x, double y) => (Math.Min(Left * x, Right * x) + Math.Min(Bottom * y, Top * y));

        public double EndAlong(double x, double y) => (Math.Max(Left * x, Right * x) + Math.Max(Bottom * y, Top * y));

        public TextBounds Transform(double[] matrix) => new(
            StartAlong(matrix[0], matrix[2]) + matrix[4], StartAlong(matrix[1], matrix[3]) + matrix[5],
            EndAlong(matrix[0], matrix[2]) + matrix[4], EndAlong(matrix[1], matrix[3]) + matrix[5]);
    }
}
