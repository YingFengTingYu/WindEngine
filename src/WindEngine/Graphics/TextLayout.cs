namespace WindEngine;

public enum TextAlignment { Left, Center, Right, Justify }
public enum TextTrimming { None, Ellipsis }

public readonly record struct TextFragment(string Text, float X)
{
    public bool? RightToLeft { get; init; }
    internal int SourceOffset { get; init; }
    internal PreparedTextRun Prepared { get; init; }
}
public sealed record TextLayoutLine(int Start, int Length, string Text, float Width, float Top, float Baseline, IReadOnlyList<TextFragment> Fragments)
{
    /// <summary>Positions are relative to the layout origin. Offsets are relative to this line's Start.</summary>
    public TextHitMap HitMap { get; internal init; } = EmptyMap;
    private static readonly TextHitMap EmptyMap = new([]);
    internal bool RightToLeft { get; init; }
}

public sealed record TextLayout(IReadOnlyList<TextLayoutLine> Lines, float Width, float Height)
{
    internal float LineHeight => Lines.Count == 0 ? 0 : Height - Lines[^1].Top;

    /// <summary>Hit-test a point relative to the top-left layout origin and return an original UTF-16 offset.</summary>
    public TextCaret HitTestCaret(float x, float y)
    {
        if (Lines.Count == 0) return default;
        int low = 0, high = Lines.Count - 1;
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (y >= Lines[mid].Top) low = mid;
            else high = mid - 1;
        }
        var line = Lines[low];
        var caret = line.HitMap.HitTestCaret(x);
        return caret with { Offset = line.Start + caret.Offset };
    }

    /// <summary>Return the top of the caret, retaining its affinity at a soft wrap.</summary>
    public Vector2 GetCaretPosition(TextCaret caret)
    {
        if (Lines.Count == 0) return default;
        var line = Lines[GetLineIndex(caret)];
        return new(line.HitMap.CaretX(caret with { Offset = Math.Clamp(caret.Offset - line.Start, 0, line.Length) }), line.Top);
    }

    internal int GetLineIndex(TextCaret caret)
    {
        int low = 0, high = Lines.Count - 1;
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (Lines[mid].Start <= caret.Offset) low = mid;
            else high = mid - 1;
        }
        if (low > 0 && caret.Affinity == TextAffinity.Upstream && Lines[low].Start == caret.Offset &&
            Lines[low - 1].Start + Lines[low - 1].Length == caret.Offset) return low - 1;
        return low;
    }

    /// <summary>Visual rectangles for a logical UTF-16 selection, in layout coordinates.</summary>
    public IEnumerable<FRect> Selection(int start, int end)
    {
        foreach (var line in Lines)
            foreach (var interval in line.HitMap.Selection(start - line.Start, end - line.Start))
                yield return new(interval.Left, line.Top, interval.Right - interval.Left, LineHeight);
    }
}

internal readonly record struct TextLineRange(int Start, int End, int Next, bool SoftWrap, int HyphenAt);

internal static class TextLineBreaker
{
    // Input and output offsets always refer to the original UTF-16 text, including CRLF.
    internal static IEnumerable<TextLineRange> Lines(string text, float width, Func<int, int, int, float> measure,
        DictionaryLineBreaks dictionaryBreaks, bool wrap = true, bool preserveSpaces = false, float firstIndent = 0,
        int[] graphemeBoundaries = null)
    {
        bool[] opportunities = (dictionaryBreaks ?? DictionaryLineBreaks.Standalone).Opportunities(text);
        int[] boundaries = graphemeBoundaries ?? [.. UnicodeBreaks.Starts(text), text.Length];
        int paragraph = 0;
        while (true)
        {
            int limit = paragraph;
            while (limit + 1 < boundaries.Length && !IsHardBreak(text[boundaries[limit]])) limit++;
            int start = paragraph;
            do
            {
                int end = limit;
                int hyphenAt = -1;
                if (wrap && float.IsFinite(width) && start < limit)
                {
                    // Exponential probing avoids measuring the entire remaining paragraph on every line.
                    int fit = start, step = 1;
                    float available = Math.Max(0, width - firstIndent);
                    int probe;
                    while ((probe = start + Math.Min(step, limit - start)) <= limit &&
                        measure(boundaries[start], boundaries[probe], -1) <= available)
                    {
                        fit = probe;
                        if (fit == limit) break;
                        step = (int)Math.Min((long)step * 2, limit - start);
                    }
                    int high = probe;
                    while (fit + 1 < high)
                    {
                        int mid = fit + (high - fit) / 2;
                        if (measure(boundaries[start], boundaries[mid], -1) <= available) fit = mid;
                        else high = mid;
                    }
                    end = Math.Max(start + 1, fit);
                    if (end < limit)
                    {
                        int candidate = end;
                        while (candidate > start)
                        {
                            int to = boundaries[candidate];
                            if (opportunities[to])
                            {
                                if (text[to - 1] != '\u00ad') { end = candidate; break; }
                                if (to - 1 > boundaries[start] && measure(boundaries[start], to, to - 1) <= available)
                                {
                                    hyphenAt = to - 1;
                                    end = candidate;
                                    break;
                                }
                                // Leave the last letter with its hyphen on the next line if possible.
                                if (candidate == end && end > start + 2) end -= 2;
                            }
                            candidate--;
                        }
                    }
                }
                bool soft = end < limit;
                int next = end;
                if (soft && !preserveSpaces)
                {
                    while (end > start && IsBreakableSpace(text, boundaries[end - 1])) end--;
                    while (next < limit && IsBreakableSpace(text, boundaries[next])) next++;
                    soft = next < limit;
                }
                yield return new(boundaries[start], boundaries[end], boundaries[next == limit && limit + 1 < boundaries.Length ? limit + 1 : next], soft, soft ? hyphenAt : -1);
                firstIndent = 0;
                start = next;
            } while (start < limit);
            if (limit + 1 == boundaries.Length) yield break;
            paragraph = limit + 1;
        }
    }

    internal static bool IsBreakableSpace(string text, int index) => char.IsWhiteSpace(text, index) && text[index] is not ('\u00a0' or '\u202f');

    internal static string DisplaySlice(string text, int start, int end, int hyphenAt) =>
        hyphenAt >= start && hyphenAt < end
            ? string.Concat(text.AsSpan(start, hyphenAt - start), "-", text.AsSpan(hyphenAt + 1, end - hyphenAt - 1))
            : text[start..end];

    internal static bool HasMore(string text, TextLineRange range) => range.Next < text.Length ||
        (range.Next > range.Start && IsHardBreak(text[range.Next - 1]));

    internal static bool IsHardBreak(char c) => c is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029' or '\v' or '\f';

    internal static TextLayout Layout(Font font, string text, float width, bool wrap, int maxLines,
        TextAlignment alignment, TextTrimming trimming, float lineSpacing, bool editable = false, DictionaryLineBreaks dictionaryBreaks = null,
        int firstIndent = 0, int visibleLimit = int.MaxValue)
    {
        text ??= string.Empty;
        width = Math.Max(0, width);
        dictionaryBreaks = font.DictionaryBreaks ?? dictionaryBreaks ?? DictionaryLineBreaks.Standalone;
        var paragraph = new BidiText(text);
        float Measure(int start, int end, int hyphenAt) => paragraph.Measure(font, start, end, hyphenAt);
        var lines = new List<TextLayoutLine>();
        float widest = 0;
        foreach (var next in Lines(text, width, Measure, dictionaryBreaks, wrap, firstIndent: firstIndent).Take(maxLines))
        {
            if (next.Start >= visibleLimit && next.Start < text.Length) break;
            var range = next with { End = Math.Min(next.End, visibleLimit) };
            float indent = lines.Count == 0 ? firstIndent : 0;
            bool more = HasMore(text, range);
            if (editable)
            {
                // Editors retain the hit targets for whitespace consumed by a soft wrap.
                int end = range.Next;
                while (end > range.End && IsHardBreak(text[end - 1])) end--;
                range = range with { End = end };
            }
            string value = DisplaySlice(text, range.Start, range.End, range.HyphenAt);
            float used;
            int length = value.Length;
            var context = paragraph;
            int lineStart = range.Start;
            bool truncated = trimming == TextTrimming.Ellipsis && ((more && lines.Count + 1 == maxLines) || Measure(range.Start, range.End, range.HyphenAt) > width);
            if (truncated)
            {
                if (range.HyphenAt >= 0) value = text[range.Start..range.HyphenAt];
                int[] elements = [.. UnicodeBreaks.Starts(value), value.Length];
                // Keep the paragraph's directional context when measuring the displayed suffix.
                int paragraphStart = range.Start;
                if (paragraph.HasResolvedLevels)
                    while (paragraphStart > 0 && !IsHardBreak(text[paragraphStart - 1])) paragraphStart--;
                string prefix = text[paragraphStart..range.Start];
                lineStart = prefix.Length;
                int low = -1, high = elements.Length;
                string fitting = string.Empty;
                while (low + 1 < high)
                {
                    int mid = low + (high - low) / 2;
                    string candidate = value[..elements[mid]] + "…";
                    var candidateContext = new BidiText(prefix + candidate);
                    if (candidateContext.Measure(font, lineStart, lineStart + candidate.Length) <= width)
                    {
                        low = mid;
                        fitting = candidate;
                        context = candidateContext;
                    }
                    else high = mid;
                }
                length = low < 0 ? 0 : elements[low];
                value = fitting;
            }
            var gaps = new HashSet<int>();
            if (alignment == TextAlignment.Justify && range.SoftWrap && !truncated && float.IsFinite(width))
            {
                var allowed = dictionaryBreaks.Opportunities(value);
                foreach (int offset in UnicodeBreaks.Starts(value))
                    if (offset > 0 && !IsBreakableSpace(value, offset) && allowed[offset]) gaps.Add(range.Start + offset);
            }
            var (fragments, advance) = context.PrepareLine(font, lineStart, lineStart + value.Length, gaps, truncated ? -1 : range.HyphenAt);
            used = advance;
            float room = float.IsFinite(width) ? Math.Max(0, width - indent - used) : 0;
            float shift = indent + (alignment switch { TextAlignment.Center => room / 2, TextAlignment.Right => room, _ => 0 });
            int[] gapOwners = gaps.Count > 0 && room > 0 ? VisualGapOwners(fragments, gaps) : null;
            int gapCount = gapOwners?.Count(i => i >= 0) ?? 0;
            float extra = gapCount > 0 ? room / gapCount : 0;
            var cells = new List<TextCell>();
            for (int i = 0; i < fragments.Length; i++)
            {
                if (gapOwners?[i] >= 0) shift += extra;
                fragments[i] = fragments[i] with { X = fragments[i].X + shift };
                var fragment = fragments[i];
                int offset = fragment.SourceOffset - lineStart;
                var fragmentCells = fragment.Prepared.HitMap.Cells;
                for (int j = 0; j < fragmentCells.Count; j++)
                {
                    var cell = fragmentCells[j];
                    cells.Add(cell with { Start = Math.Min(length, offset + cell.Start), End = Math.Min(length, offset + cell.End),
                        Left = fragment.X + cell.Left - (j == 0 && gapOwners?[i] == i ? extra : 0),
                        Right = fragment.X + cell.Right + (j == fragmentCells.Count - 1 && gapOwners?[i + 1] == i ? extra : 0) });
                }
            }
            if (gapCount > 0) used += room;
            used += indent;
            if (fragments.Length == 0) fragments = [new(string.Empty, shift)];
            float top = lines.Count * lineSpacing;
            lines.Add(new(range.Start, length, value, used, top, top + font.LayoutAscent, fragments)
            {
                HitMap = new(cells, shift), RightToLeft = paragraph.IsRightToLeft(range.Start)
            });
            widest = Math.Max(widest, used);
        }
        return new(lines, widest, lines.Count == 0 ? 0 : lines[^1].Top + font.LayoutHeight);
    }

    private static int[] VisualGapOwners(TextFragment[] fragments, HashSet<int> gaps)
    {
        // A logical boundary can have two visual positions at a direction change.
        // Give the gap to the preceding logical fragment, typically ending in a space.
        int[] owners = new int[fragments.Length + 1];
        Array.Fill(owners, -1);
        for (int i = 0; i < fragments.Length; i++)
        {
            var fragment = fragments[i];
            int edge = fragment.RightToLeft == true ? i : i + 1;
            if (edge > 0 && edge < fragments.Length && gaps.Remove(fragment.SourceOffset + fragment.Text.Length))
                owners[edge] = i;
        }
        // If the preceding fragment's logical end is an outer edge, use the next
        // logical fragment's start when it faces another visual fragment.
        for (int i = 0; i < fragments.Length && gaps.Count > 0; i++)
        {
            var fragment = fragments[i];
            int edge = fragment.RightToLeft == true ? i + 1 : i;
            if (edge > 0 && edge < fragments.Length && owners[edge] < 0 && gaps.Contains(fragment.SourceOffset))
                owners[edge] = i;
        }
        return owners;
    }
}
