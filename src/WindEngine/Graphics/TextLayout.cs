namespace WindEngine;

public enum TextAlignment { Left, Center, Right, Justify }
public enum TextTrimming { None, Ellipsis }

public readonly record struct TextFragment(string Text, float X)
{
    public bool? RightToLeft { get; init; }
}
public sealed record TextLayoutLine(int Start, int Length, string Text, float Width, float Top, float Baseline, IReadOnlyList<TextFragment> Fragments);
public sealed record TextLayout(IReadOnlyList<TextLayoutLine> Lines, float Width, float Height);

internal readonly record struct TextLineRange(int Start, int End, int Next, bool SoftWrap);

internal static class TextLineBreaker
{
    // Input and output offsets always refer to the original UTF-16 text, including CRLF.
    internal static IEnumerable<TextLineRange> Lines(string text, float width, Func<int, int, float> measure,
        bool wrap = true, bool preserveSpaces = false, float firstIndent = 0)
    {
        bool[] opportunities = DictionaryLineBreaks.Opportunities(text);
        int[] boundaries = [.. UnicodeBreaks.Starts(text), text.Length];
        int paragraph = 0;
        while (true)
        {
            int limit = paragraph;
            while (limit + 1 < boundaries.Length && !IsHardBreak(text[boundaries[limit]])) limit++;
            int start = paragraph;
            do
            {
                int end = limit;
                if (wrap && start < limit)
                {
                    // Exponential probing avoids measuring the entire remaining paragraph on every line.
                    int fit = start, step = 1;
                    float available = Math.Max(0, width - firstIndent);
                    int probe;
                    while ((probe = start + Math.Min(step, limit - start)) <= limit &&
                        measure(boundaries[start], boundaries[probe]) <= available)
                    {
                        fit = probe;
                        if (fit == limit) break;
                        step = (int)Math.Min((long)step * 2, limit - start);
                    }
                    int high = probe;
                    while (fit + 1 < high)
                    {
                        int mid = fit + (high - fit) / 2;
                        if (measure(boundaries[start], boundaries[mid]) <= available) fit = mid;
                        else high = mid;
                    }
                    end = Math.Max(start + 1, fit);
                    if (end < limit)
                    {
                        int candidate = end;
                        while (candidate > start && !opportunities[boundaries[candidate]]) candidate--;
                        if (candidate > start) end = candidate;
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
                yield return new(boundaries[start], boundaries[end], boundaries[next == limit && limit + 1 < boundaries.Length ? limit + 1 : next], soft);
                firstIndent = 0;
                start = next;
            } while (start < limit);
            if (limit + 1 == boundaries.Length) yield break;
            paragraph = limit + 1;
        }
    }

    internal static bool IsBreakableSpace(string text, int index) => char.IsWhiteSpace(text, index) && text[index] is not ('\u00a0' or '\u202f');

    internal static bool IsHardBreak(char c) => c is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029' or '\v' or '\f';

    internal static TextLayout Layout(Font font, string text, float width, bool wrap, int maxLines,
        TextAlignment alignment, TextTrimming trimming, float lineSpacing)
    {
        text ??= string.Empty;
        width = Math.Max(0, width);
        var paragraph = new BidiText(text);
        float Measure(int start, int end) => paragraph.Measure(font, start, end);
        var lines = new List<TextLayoutLine>();
        float widest = 0;
        using var ranges = Lines(text, width, Measure, wrap).GetEnumerator();
        bool more = ranges.MoveNext();
        while (more && lines.Count < maxLines)
        {
            var range = ranges.Current;
            more = ranges.MoveNext();
            string value = text[range.Start..range.End];
            float used = Measure(range.Start, range.End);
            int length = value.Length;
            bool truncated = trimming == TextTrimming.Ellipsis && (used > width || (more && lines.Count + 1 == maxLines));
            if (truncated)
            {
                int[] elements = [.. UnicodeBreaks.Starts(value), value.Length];
                int low = 0, high = elements.Length;
                while (low + 1 < high)
                {
                    int mid = low + (high - low) / 2;
                    if (font.StringWidth(value[..elements[mid]] + "…") <= width) low = mid;
                    else high = mid;
                }
                length = elements[low];
                value = font.StringWidth("…") <= width ? value[..length] + "…" : string.Empty;
            }
            var gaps = new HashSet<int>();
            if (alignment == TextAlignment.Justify && range.SoftWrap && !truncated && float.IsFinite(width))
            {
                var allowed = DictionaryLineBreaks.Opportunities(value);
                foreach (int offset in UnicodeBreaks.Starts(value))
                    if (offset > 0 && !IsBreakableSpace(value, offset) && allowed[offset]) gaps.Add(range.Start + offset);
            }
            var context = truncated ? new BidiText(text[..range.Start] + value) : paragraph;
            var fragments = new List<TextFragment>();
            var runs = context.Line(range.Start, range.Start + value.Length, gaps);
            float advance = 0;
            foreach (var run in runs)
            {
                string slice = value[(run.Start - range.Start)..(run.End - range.Start)];
                if (fragments.Count > 0) advance += font.RunSpacing;
                fragments.Add(new(slice, advance) { RightToLeft = run.RightToLeft });
                advance += font.MeasureVisualRun(slice, run.RightToLeft, advance);
            }
            used = advance;
            float room = float.IsFinite(width) ? Math.Max(0, width - used) : 0;
            float shift = alignment switch { TextAlignment.Center => room / 2, TextAlignment.Right => room, _ => 0 };
            for (int i = 0; i < runs.Length; i++)
            {
                fragments[i] = fragments[i] with { X = fragments[i].X + shift };
                if (gaps.Contains(runs[i].RightToLeft == true ? runs[i].Start : runs[i].End))
                    shift += room / gaps.Count;
            }
            if (gaps.Count > 0) used += room;
            if (fragments.Count == 0) fragments.Add(new(string.Empty, shift));
            float top = lines.Count * lineSpacing;
            lines.Add(new(range.Start, length, value, used, top, top + font.GetAscent(), fragments));
            widest = Math.Max(widest, used);
        }
        return new(lines, widest, lines.Count == 0 ? 0 : lines[^1].Top + font.GetHeight());
    }
}
