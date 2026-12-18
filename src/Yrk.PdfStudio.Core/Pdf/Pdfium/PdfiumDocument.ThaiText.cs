namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

/// <summary>
/// The page text as it should read, for copying and searching: the same Thai repairs as exporting
/// (see <see cref="ReadTextSpans"/>), but kept in PDFium's character order so each character still knows where
/// it is on the page.
/// </summary>
internal sealed partial class PdfiumDocument
{
    /// <summary>A character of the repaired text and the PDFium character it comes from.</summary>
    private readonly record struct ReadChar(char C, int Source);

    /// <summary>Keep contiguous Thai combining marks and their consonant together at a selection endpoint.</summary>
    private static (int First, int Last) ThaiSelectionCluster(IntPtr text, TextContent content, int index)
    {
        bool Plain(int i) => content.Actual?.Sources[i] is null && content.Removed?[i] != true;
        bool Mark(int i)
        {
            if (i < 0 || i >= content.Count || !Plain(i))
            {
                return false;
            }

            var unicode = PdfiumNative.FPDFText_GetUnicode(text, i);
            return unicode is >= 0x0E00 and <= 0x0E7F && IsCombiningMark((char)unicode);
        }

        var first = index;
        while (Mark(first))
        {
            first--;
        }

        if (first < 0 || !Plain(first) || PdfiumNative.FPDFText_GetUnicode(text, first) is < 0x0E01 or > 0x0E2E
            || !Mark(first + 1)
            || PdfiumNative.FPDFText_GetCharBox(text, first, out var left, out var right, out var bottom, out var top) == 0
            || right <= left)
        {
            return (index, index);
        }

        // PDFium can hit a raised mark even when the pointer is in the margin. Check that
        // the consecutive marks really sit on this letter, so unrelated text stays selectable.
        var last = first;
        while (Mark(last + 1)
            && PdfiumNative.FPDFText_GetCharBox(text, last + 1, out var ml, out var mr, out var mb, out var mt) != 0
            && (ml + mr) / 2 >= left - 1 && (ml + mr) / 2 <= right + 1
            && MarkOnSameLine((char)PdfiumNative.FPDFText_GetUnicode(text, last + 1), mb, mt, bottom, top))
        {
            last++;
        }

        return index <= last ? (first, last) : (index, index);
    }

    /// <summary>
    /// The page's characters with repeated /ActualText left out, "า" stored as "ำ" (and the reverse) put right,
    /// a sara am's circle (stored as a raised space) joined to its letter, and Thai marks in the order Thai is
    /// written. Null when nothing needs repairing, so PDFium's own text and search can be used.
    /// </summary>
    private static List<ReadChar>? RepairedText(IntPtr text, TextContent content)
    {
        var (chars, count, _, actual, repeated) = content;
        var page = chars.AsSpan(0, count);
        var hasThai = page.ContainsAnyInRange((ushort)0x0E00, (ushort)0x0E7F);
        if (repeated is null && !hasThai)
        {
            return null;
        }

        var brokenSaraAa = hasThai ? BrokenSaraAa(text, chars, count) : _ => false;
        var result = new List<ReadChar>(count);
        var changed = repeated is not null;
        for (var i = 0; i < count; i++)
        {
            if (repeated?[i] == true)
            {
                continue;
            }

            var c = (char)chars[i];
            if (actual?.Sources[i] is not null || actual?.KeptSpaces.Contains(i) == true)
            {
                result.Add(new ReadChar(c, i));
                continue;
            }

            if (c == ' ' && hasThai && IsCircleOfSaraAm(text, chars, count, i, brokenSaraAa))
            {
                // The letter after it reads "ำ" (below); the circle itself is no character.
                changed = true;
                continue;
            }

            if (c == ' ' && hasThai && i > 0 && i + 1 < count && IsThaiLetter(chars[i - 1]) && Export.TextLayout.FollowsLetter((char)chars[i + 1]))
            {
                // "ประจ ำปี": a vowel that follows its letter never starts a word, but PDFium sometimes puts a space
                // before it (as in exporting, see ReadTextSpans).
                changed = true;
                continue;
            }

            if (c is '\r' or '\n' && hasThai && BreakInsideThaiWord(text, chars, count, i, actual))
            {
                // "ติ้\r\nง": PDFium can start a new line in the middle of a word on one line (after a raised mark).
                changed = true;
                continue;
            }

            if (c == 'ำ' && brokenSaraAa(i) && !CircleNear(text, chars, count, i))
            {
                c = 'า';
                changed = true;
            }
            else if (c == 'า' && !brokenSaraAa(i) && CircleNear(text, chars, count, i))
            {
                c = 'ำ';
                changed = true;
            }

            result.Add(new ReadChar(c, i));
        }

        if (hasThai)
        {
            changed |= MoveMarksToTheirLetters(text, result, actual);
        }

        changed |= OrderMarks(result, actual);
        return changed ? result : null;
    }

    /// <summary>
    /// Thai marks stored after a later letter (Excel: "เจ้าหนShopee mallี้" for "เจ้าหนี้Shopee mall") are moved back
    /// to the letter they are drawn on, found by position within the same line. True when one moved.
    /// </summary>
    private static bool MoveMarksToTheirLetters(IntPtr text, List<ReadChar> letters, ActualTextPage? actual)
    {
        static bool IsMark(char c) => IsThai(c) && IsCombiningMark(c);
        bool Box(int index, out double left, out double right, out double bottom, out double top) =>
            PdfiumNative.FPDFText_GetCharBox(text, letters[index].Source, out left, out right, out bottom, out top) != 0 && right > left;

        var moved = false;
        for (var k = 0; k < letters.Count; k++)
        {
            if (!IsMark(letters[k].C) || actual?.Sources[letters[k].Source] is not null
                || !Box(k, out var markLeft, out var markRight, out var markBottom, out var markTop))
            {
                continue;
            }

            var previous = k - 1;
            while (previous >= 0 && IsMark(letters[previous].C))
            {
                previous--;
            }

            var middle = (markLeft + markRight) / 2;
            if (previous < 0 || (Box(previous, out var pl, out var pr, out _, out _) && middle >= pl - 1 && middle <= pr + 1))
            {
                continue; // Already on its letter.
            }

            for (int j = previous - 1, seen = 0; j >= 0 && seen < MarkSearchLetters; j--)
            {
                var c = letters[j].C;
                if (c is '\r' or '\n')
                {
                    break; // Another line.
                }

                if (IsMark(c) || c == ' ')
                {
                    continue;
                }

                seen++;
                if (IsThaiLetter(c) && actual?.Sources[letters[j].Source] is null
                    && Box(j, out var left, out var right, out var bottom, out var top)
                    && middle >= left - 1 && middle <= right + 1 && MarkOnSameLine(letters[k].C, markBottom, markTop, bottom, top))
                {
                    var mark = letters[k];
                    letters.RemoveAt(k);
                    var at = j + 1;
                    while (at < letters.Count && IsMark(letters[at].C))
                    {
                        at++;
                    }

                    letters.Insert(at, mark);
                    moved = true;
                    break;
                }
            }
        }

        return moved;
    }

    // A below mark hangs within one letter height of the baseline. An upper mark can sit up
    // to one letter height above the letter's top (room for a tone mark stacked on an upper vowel).
    private static bool MarkOnSameLine(char mark, double markBottom, double markTop, double bottom, double top)
    {
        var height = top - bottom;
        if (height <= 0) return false;
        return mark is >= 'ุ' and <= 'ฺ'
            ? markTop <= top && markTop >= bottom - height
            : markBottom >= bottom && markBottom <= top + height;
    }

    /// <summary>A space at <paramref name="i"/> that is drawn as the circle of the sara am next to it.</summary>
    private static bool IsCircleOfSaraAm(IntPtr text, ushort[] chars, int count, int i, Func<int, bool> brokenSaraAa)
    {
        var next = NextLetterIndex(chars, count, i);
        if (next < 0)
        {
            return false;
        }

        // Before the letter: "ค" + circle + "า" (or "ำ" in a font that maps "า" to "ำ"). After it: the circle
        // follows its "ำ" or "า".
        var previous = PreviousLetterIndex(chars, i);
        var before = (chars[next] == 'า' && !brokenSaraAa(next)) || (chars[next] == 'ำ' && brokenSaraAa(next));
        var after = previous >= 0 && (char)chars[previous] is 'า' or 'ำ' && NextLetterIndex(chars, count, previous) == next;
        return (before || after) && RaisedOverThaiLetter(text, chars, i);
    }

    /// <summary>Whether the sara aa (or am) at <paramref name="i"/> has its circle as a raised space just before or after it.</summary>
    private static bool CircleNear(IntPtr text, ushort[] chars, int count, int i)
    {
        for (var j = i - 1; j >= Math.Max(0, i - 2); j--)
        {
            if (chars[j] == ' ')
            {
                return RaisedOverThaiLetter(text, chars, j);
            }

            if (chars[j] is not ('\r' or '\n' or 0))
            {
                break;
            }
        }

        for (var j = i + 1; j < Math.Min(count, i + 3); j++)
        {
            if (chars[j] == ' ')
            {
                return RaisedOverThaiLetter(text, chars, j);
            }

            if (chars[j] is not ('\r' or '\n' or 0))
            {
                break;
            }
        }

        return false;
    }

    /// <summary>A "space" with a box raised above the line, over one of the Thai consonants just before it.</summary>
    private static bool RaisedOverThaiLetter(IntPtr text, ushort[] chars, int i)
    {
        if (PdfiumNative.FPDFText_GetCharBox(text, i, out var l, out var r, out var b, out _) == 0 || r <= l)
        {
            return false;
        }

        for (var j = i - 1; j >= Math.Max(0, i - 3); j--)
        {
            if (chars[j] is >= 0x0E01 and <= 0x0E2E)
            {
                var middle = (l + r) / 2;
                return PdfiumNative.FPDFText_GetCharBox(text, j, out var ll, out var lr, out var lb, out _) != 0
                    && middle >= ll - 0.5 && middle <= lr + 0.5 && b >= lb + (EffectiveFontSize(text, j) * 0.3);
            }
        }

        return false;
    }

    private static bool IsThaiLetter(ushort c) => c is >= 0x0E01 and <= 0x0E2E;

    /// <summary>A line break PDFium added between two Thai characters that sit on one line, side by side.</summary>
    private static bool BreakInsideThaiWord(IntPtr text, ushort[] chars, int count, int i, ActualTextPage? actual)
    {
        var before = i - 1;
        while (before >= 0 && chars[before] is '\r' or '\n')
        {
            before--;
        }

        var after = i + 1;
        while (after < count && chars[after] is '\r' or '\n')
        {
            after++;
        }

        if (before < 0 || after >= count || chars[before] is < 0x0E01 or > 0x0E5B || !IsThaiLetter(chars[after])
            || actual?.Sources[before] is not null || actual?.Sources[after] is not null
            || PdfiumNative.FPDFText_GetCharBox(text, before, out var l1, out var r1, out var b1, out var t1) == 0
            || PdfiumNative.FPDFText_GetCharBox(text, after, out var l2, out _, out var b2, out var t2) == 0)
        {
            return false;
        }

        // The letter after starts where the one before ends, at the same height (the mark before sits higher).
        var size = Math.Max(EffectiveFontSize(text, after), 1);
        return Math.Abs(l2 - r1) < size && b2 < t1 && t2 > b1 - (size * 0.5) && Math.Abs(b2 - Math.Min(b1, b2)) < size;
    }

    private static int NextLetterIndex(ushort[] chars, int count, int i)
    {
        for (var j = i + 1; j < count; j++)
        {
            if (!char.IsWhiteSpace((char)chars[j]) && chars[j] != 0)
            {
                return j;
            }
        }

        return -1;
    }

    private static int PreviousLetterIndex(ushort[] chars, int i)
    {
        for (var j = i - 1; j >= 0; j--)
        {
            if (!char.IsWhiteSpace((char)chars[j]) && chars[j] != 0)
            {
                return j;
            }
        }

        return -1;
    }

    /// <summary>Puts each run of Thai marks in written order (see <see cref="OrderThaiMarks"/>); true when one moved.</summary>
    private static bool OrderMarks(List<ReadChar> letters, ActualTextPage? actual)
    {
        // The sorter works on positioned letters: each one carries its source index as its "left".
        var positioned = letters.Select(e => new SpanChar(e.C, e.Source, 0, Mark: false, KeepOrder: actual?.Sources[e.Source] is not null)).ToList();
        OrderThaiMarks(positioned);
        var moved = false;
        for (var k = 0; k < letters.Count; k++)
        {
            var source = (int)positioned[k].Left;
            moved |= source != letters[k].Source;
            letters[k] = new ReadChar(positioned[k].C, source);
        }

        return moved;
    }
}
