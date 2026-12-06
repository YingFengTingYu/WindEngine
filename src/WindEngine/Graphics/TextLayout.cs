namespace WindEngine;

public enum TextAlignment { Left, Center, Right, Justify }
public enum TextTrimming { None, Ellipsis }
/// <summary>Base direction of a horizontal paragraph. Auto uses its first strong character.</summary>
public enum TextParagraphDirection { Auto, LeftToRight, RightToLeft }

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
    internal static readonly TextHitMap EmptyMap = new([]);
    internal bool RightToLeft { get; init; }
}

public sealed record TextLayout(IReadOnlyList<TextLayoutLine> Lines, float Width, float Height)
{
    internal static readonly TextLayout Empty = new([], 0, 0);
    internal float LineHeight => Lines.Count == 0 ? 0 : Height - Lines[^1].Top;
    internal int PaintLayerCount
    {
        get
        {
            int layers = 1;
            for (int i = 0; i < Lines.Count; i++)
            {
                var fragments = Lines[i].Fragments;
                for (int j = 0; j < fragments.Count; j++)
                    layers = Math.Max(layers, fragments[j].Prepared?.PaintLayerCount ?? 1);
            }
            return layers;
        }
    }

    /// <summary>Hit-test a point relative to the top-left layout origin and return an original UTF-16 offset.</summary>
    public TextCaret HitTestCaret(float x, float y)
    {
        if (Lines.Count == 0) return default;
        var line = Lines[GetLineAtY(y)];
        var caret = line.HitMap.HitTestCaret(x);
        return caret with { Offset = line.Start + caret.Offset };
    }

    internal int GetLineAtY(float y)
    {
        int low = 0, high = Lines.Count - 1;
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (y >= Lines[mid].Top) low = mid;
            else high = mid - 1;
        }
        return low;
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

internal readonly record struct TextLineRange(int Start, int End, int Next, bool SoftWrap, int HyphenAt)
{
    // A hard break has source offsets and a selection marker, but no layout advance or glyph.
    internal TextCell? BreakMarker(string text, float edge, float lineHeight, bool rtl = false)
    {
        if (SoftWrap || Next <= End || !TextLineBreaker.IsHardBreak(text[Next - 1])) return null;
        int start = Next - 1;
        if (text[start] == '\n' && start > Start && text[start - 1] == '\r') start--;
        float size = Math.Max(1, lineHeight * .25f);
        return new(start - Start, Next - Start, rtl ? edge - size : edge, rtl ? edge : edge + size, rtl);
    }
}

internal static class TextLineBreaker
{
    // Input and output offsets always refer to the original UTF-16 text, including CRLF.
    internal static IEnumerable<TextLineRange> Lines(string text, float width, Func<int, int, int, float> measure,
        DictionaryLineBreaks dictionaryBreaks, bool wrap = true, bool preserveSpaces = false, float firstIndent = 0,
        int[] graphemeBoundaries = null, Func<int, int, int> pendingContextStart = null)
    {
        bool wrapping = wrap && float.IsFinite(width);
        if (!wrapping && graphemeBoundaries == null)
        {
            foreach (var line in HardLines(text)) yield return line;
            yield break;
        }

        bool[] opportunities = wrapping ? (dictionaryBreaks ?? DictionaryLineBreaks.Standalone).Opportunities(text) : null;
        int[] boundaries = graphemeBoundaries ?? [.. UnicodeBreaks.Starts(text), text.Length];
        int paragraph = 0;
        while (true)
        {
            int limit = paragraph;
            while (limit + 1 < boundaries.Length && !IsHardBreak(text[boundaries[limit]])) limit++;
            int start = paragraph;
            int DisplayEnd(int end)
            {
                if (!preserveSpaces)
                    while (end > start && IsBreakableSpace(text, boundaries[end - 1])) end--;
                return end;
            }

            do
            {
                int end = limit;
                int hyphenAt = -1;
                if (wrapping && start < limit)
                {
                    float available = Math.Max(0, width - firstIndent);
                    bool Fits(int i) => measure(boundaries[start], boundaries[i], -1) <= available;
                    int fit = FitBoundaries(text, start, limit, i => boundaries[i], Fits, pendingContextStart: pendingContextStart);
                    end = Math.Max(start + 1, fit);
                    if (end < limit)
                    {
                        int candidate = end;
                        while (candidate > start)
                        {
                            int to = boundaries[candidate];
                            if (opportunities[to])
                            {
                                if (text[to - 1] != '\u00ad')
                                {
                                    int display = DisplayEnd(candidate);
                                    if (display == fit || Fits(display)) { end = candidate; break; }
                                }
                                else
                                {
                                    if (to - 1 > boundaries[start] && measure(boundaries[start], to, to - 1) <= available)
                                    {
                                        hyphenAt = to - 1;
                                        end = candidate;
                                        break;
                                    }
                                    // Leave the last letter with its hyphen on the next line if possible.
                                    if (candidate == end && end > start + 2) end -= 2;
                                }
                            }
                            candidate--;
                        }

                        // A shorter line or a removed trailing space can change an earlier glyph.
                        // If no legal break fits, keep the last fitting emergency break.
                        int displayEnd = DisplayEnd(end);
                        if (candidate == start && end > start + 1 && displayEnd != fit && !Fits(displayEnd))
                            end = Math.Max(start + 1, FitBoundaries(text, start, end - 1, i => boundaries[i],
                                i => Fits(DisplayEnd(i)), pendingContextStart: pendingContextStart));
                    }
                }
                bool soft = end < limit;
                int next = end;
                if (soft && !preserveSpaces)
                {
                    end = DisplayEnd(end);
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

    private static int FitPrefix(string text, int start, int end, Func<int, bool> fits, bool findBest,
        Func<int, int, int> pendingContextStart)
    {
        bool emptyFits = fits(start);
        // The ellipsis can become narrower when the font shapes it with a prefix.
        if (!emptyFits && pendingContextStart == null) return -1;
        var boundaries = new List<int> { start };
        int Boundary(int index)
        {
            while (index >= boundaries.Count && boundaries[^1] < end)
            {
                int at = boundaries[^1];
                boundaries.Add(at + UnicodeBreaks.GraphemeLength(text.AsSpan(at, end - at)));
            }
            return boundaries[Math.Min(index, boundaries.Count - 1)];
        }

        int best = FitBoundaries(text, 0, end - start, Boundary, i => fits(Boundary(i)), findBest, end, pendingContextStart);
        return best == 0 && !emptyFits ? -1 : Boundary(best);
    }

    // An isolated prefix can be wider than the same text with its full shaping context.
    internal static int FitBoundaries(string text, int first, int last, Func<int, int> boundary,
        Func<int, bool> fits, bool findBest = true, int endOffset = -1, Func<int, int, int> pendingContextStart = null)
    {
        if (first >= last) return first;
        if (endOffset < 0) endOffset = boundary(last);
        int Probe(int index, int stop)
        {
            if (fits(index)) return index;
            int overflow = boundary(index), offset = overflow;
            while (index < stop && offset < endOffset)
            {
                // Follow partial rules that can still change the original overflowing prefix.
                bool continues = JoinsAcross(text, offset) || pendingContextStart?.Invoke(boundary(first), offset) < overflow;
                if (fits(++index)) return index;
                if (!continues) break;
                offset = boundary(index);
            }
            return -1;
        }

        int best = first, step = 1, high;
        while (true)
        {
            high = first + Math.Min(step, last - first);
            int found = Probe(high, last);
            if (found < 0) break;
            best = found;
            if (boundary(best) == endOffset) return best;
            step = (int)Math.Min(2L * (best - first), last - first);
        }
        while (findBest && best + 1 < high)
        {
            int mid = best + (high - best) / 2;
            int found = Probe(mid, high - 1);
            if (found >= 0) best = found;
            else high = mid;
        }
        return best;
    }

    private static bool JoinsAcross(string text, int offset)
    {
        var next = UnicodeTextData.Joining(Font.DecodeRune(text.AsSpan(offset), out _).Value);
        if (next is not (JoiningType.R or JoiningType.D or JoiningType.C)) return false;
        while (offset > 0)
        {
            System.Text.Rune.DecodeLastFromUtf16(text.AsSpan(0, offset), out var rune, out int length);
            offset -= length;
            var previous = UnicodeTextData.Joining(rune.Value);
            if (previous != JoiningType.T) return previous is JoiningType.L or JoiningType.D or JoiningType.C;
        }
        return false;
    }

    internal static IEnumerable<TextLineRange> HardLines(string text)
    {
        int start = 0;
        for (int end = 0; end < text.Length; end++)
        {
            if (!IsHardBreak(text[end])) continue;
            int next = text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
            yield return new(start, end, next, false, -1);
            start = next;
            end = next - 1;
        }
        yield return new(start, text.Length, text.Length, false, -1);
    }

    internal static TextLayout Layout(Font font, string text, float width, bool wrap, int maxLines,
        TextAlignment alignment, TextTrimming trimming, float lineSpacing, bool editable = false, DictionaryLineBreaks dictionaryBreaks = null,
        int firstIndent = 0, int visibleLimit = int.MaxValue, TextParagraphDirection? direction = null, TextFeatureSlice features = default)
    {
        text ??= string.Empty;
        if (maxLines <= 0 || (text.Length == 0 && !editable)) return TextLayout.Empty;
        width = Math.Max(0, width);
        dictionaryBreaks = font.DictionaryBreaks ?? dictionaryBreaks ?? DictionaryLineBreaks.Standalone;
        var paragraph = new BidiText(text, paragraphDirection: direction ?? font.ParagraphDirection, features: features);
        float Measure(int start, int end, int hyphenAt) => paragraph.Measure(font, start, end, hyphenAt);
        Func<int, int, int> pendingContextStart = font is TrueTypeFont shaped
            ? (start, end) => paragraph.PendingContextStart(shaped, start, end) : null;
        var lines = new List<TextLayoutLine>();
        float widest = 0;
        foreach (var next in Lines(text, width, Measure, dictionaryBreaks, wrap, preserveSpaces: editable, firstIndent: firstIndent,
            pendingContextStart: pendingContextStart).Take(maxLines))
        {
            if (next.Start >= visibleLimit && visibleLimit < text.Length) break;
            var range = next;
            float indent = lines.Count == 0 ? firstIndent : 0;
            float available = Math.Max(0, width - indent);
            bool more = HasMore(text, range);
            if (range.End > visibleLimit) range = range with { End = visibleLimit };
            string value;
            int length = range.End - range.Start;
            var context = paragraph;
            int lineStart = range.Start;
            bool lastLine = lines.Count + 1 == maxLines;
            bool truncated = trimming == TextTrimming.Ellipsis && ((more && lastLine) ||
                float.IsFinite(available) && (wrap ? Measure(range.Start, range.End, range.HyphenAt) > available :
                    FitPrefix(text, range.Start, range.End, end => Measure(range.Start, end, -1) <= available, findBest: false,
                        pendingContextStart) != range.End));
            if (truncated)
            {
                // Keep the paragraph's directional context when measuring the displayed suffix.
                int paragraphStart = range.Start;
                if (paragraph.HasResolvedLevels)
                    while (paragraphStart > 0 && !IsHardBreak(text[paragraphStart - 1])) paragraphStart--;
                string prefix = text[paragraphStart..range.Start];
                lineStart = prefix.Length;
                string fitting = string.Empty;
                bool FitsEllipsis(int end)
                {
                    string candidate = string.Concat(text.AsSpan(range.Start, end - range.Start), "…");
                    var candidateContext = new BidiText(prefix + candidate,
                        paragraphDirection: paragraph.IsRightToLeft(range.Start) ? TextParagraphDirection.RightToLeft : TextParagraphDirection.LeftToRight,
                        features: features.Window(paragraphStart, end - paragraphStart));
                    if (!(candidateContext.Measure(font, lineStart, lineStart + candidate.Length) <= available)) return false;
                    fitting = candidate;
                    context = candidateContext;
                    return true;
                }
                int prefixEnd = range.HyphenAt >= 0 ? Math.Min(range.HyphenAt, range.End) : range.End;
                if (lastLine && range.SoftWrap)
                {
                    // The suffix can change the fitting prefix that produced this ordinary wrap.
                    int limit = Math.Min(visibleLimit, text.Length);
                    while (prefixEnd < limit && !IsHardBreak(text[prefixEnd])) prefixEnd++;
                }
                int fit = FitPrefix(text, range.Start, prefixEnd, FitsEllipsis, findBest: true, pendingContextStart);
                length = Math.Max(0, fit - range.Start);
                value = fitting;
            }
            else value = DisplaySlice(text, range.Start, range.End, range.HyphenAt);
            var gaps = new HashSet<int>();
            if (alignment == TextAlignment.Justify && range.SoftWrap && !truncated && float.IsFinite(width))
            {
                var allowed = dictionaryBreaks.Opportunities(value);
                foreach (int offset in UnicodeBreaks.Starts(value))
                    if (offset > 0 && !IsBreakableSpace(value, offset) && allowed[offset]) gaps.Add(range.Start + offset);
            }
            // Managed glyph runs can stretch retained positions without changing the shaping context.
            var (fragments, advance) = context.PrepareLine(font, lineStart, lineStart + value.Length,
                font is TrueTypeFont ? null : gaps, truncated ? -1 : range.HyphenAt);
            float used = advance;
            float room = float.IsFinite(available) ? Math.Max(0, available - used) : 0;
            float shift = indent + (alignment switch { TextAlignment.Center => room / 2, TextAlignment.Right => room, _ => 0 });
            int[] gapOwners = gaps.Count > 0 && room > 0 ? VisualGapOwners(fragments, gaps) : null;
            int gapCount = gapOwners?.Count(i => i >= 0) ?? 0;
            TrueTypeFont.JustificationGap[][] runGaps = null;
            if (font is TrueTypeFont && gapOwners != null && gaps.Count > 0)
            {
                var remaining = gaps.Order().ToArray();
                runGaps = new TrueTypeFont.JustificationGap[fragments.Length][];
                for (int i = 0; i < fragments.Length; i++)
                {
                    runGaps[i] = TrueTypeFont.JustificationGaps(fragments[i], remaining);
                    gapCount += runGaps[i].Length;
                }
            }
            float extra = gapCount > 0 ? room / gapCount : 0;
            var cells = new List<TextCell>();
            List<TextCell> controls = null;
            for (int i = 0; i < fragments.Length; i++)
            {
                if (gapOwners?[i] >= 0) shift += extra;
                var fragment = fragments[i] with { X = fragments[i].X + shift };
                if (runGaps?[i] is { Length: > 0 } withinRun)
                {
                    fragment = fragment with { Prepared = TrueTypeFont.ExpandRun(fragment.Prepared, withinRun, extra) };
                    shift += withinRun.Length * extra;
                }
                fragments[i] = fragment;
                int offset = fragment.SourceOffset - lineStart;
                var fragmentCells = fragment.Prepared.HitMap.Cells;
                float leadingExpansion = gapOwners?[i] == i ? extra : 0;
                float trailingExpansion = gapOwners?[i + 1] == i ? extra : 0;
                var invisible = fragment.Prepared.HitMap.InvisibleCells;
                if (invisible == null && font is not TrueTypeFont)
                    invisible = TextHitMap.FindInvisibleCells(fragment.Text, fragmentCells, fragment.RightToLeft == true);
                if (invisible != null)
                    foreach (var cell in invisible)
                    {
                        if (offset + cell.Start >= length) continue;
                        float x = fragment.X;
                        // A zero-width control at an expanded edge stays attached to the same visible boundary.
                        if (fragmentCells.Count > 0 && cell.Left == cell.Right)
                        {
                            if (cell.Left == fragmentCells[0].Left) x -= leadingExpansion;
                            if (cell.Right == fragmentCells[^1].Right) x += trailingExpansion;
                        }
                        (controls ??= []).Add(cell with { Start = offset + cell.Start, End = Math.Min(length, offset + cell.End),
                            Left = x + cell.Left, Right = x + cell.Right });
                    }
                for (int j = 0; j < fragmentCells.Count; j++)
                {
                    var cell = fragmentCells[j];
                    cells.Add(cell with { Start = Math.Min(length, offset + cell.Start), End = Math.Min(length, offset + cell.End),
                        Left = fragment.X + cell.Left - (j == 0 ? leadingExpansion : 0),
                        Right = fragment.X + cell.Right + (j == fragmentCells.Count - 1 ? trailingExpansion : 0) });
                }
            }
            if (gapCount > 0) used += room;
            used += indent;
            if (fragments.Length == 0) fragments = [new(string.Empty, shift)];
            float top = lines.Count * lineSpacing;
            bool rtl = paragraph.IsRightToLeft(range.Start);
            var marker = !truncated && range.Next <= visibleLimit
                ? range.BreakMarker(text, rtl ? fragments[0].X : fragments[0].X + advance, font.LayoutHeight, rtl) : null;
            lines.Add(new(range.Start, length, value, used, top, top + font.LayoutAscent, Array.AsReadOnly(fragments))
            {
                HitMap = new(cells, shift, controls, marker), RightToLeft = rtl
            });
            widest = Math.Max(widest, used);
        }
        return new(lines.AsReadOnly(), widest, lines.Count == 0 ? 0 : lines[^1].Top + font.LayoutHeight);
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
            if (edge > 0 && edge < fragments.Length && owners[edge] < 0 && gaps.Remove(fragment.SourceOffset))
                owners[edge] = i;
        }
        return owners;
    }
}
