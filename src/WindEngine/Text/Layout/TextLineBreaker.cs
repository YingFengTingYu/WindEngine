using System.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Layout;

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

        bool[] opportunities = wrapping ? dictionaryBreaks.Opportunities(text) : null;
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
            ? BclCompat.Concat(text.AsSpan(start, hyphenAt - start), "-", text.AsSpan(hyphenAt + 1, end - hyphenAt - 1))
            : text[start..end];

    internal static bool HasMore(string text, TextLineRange range) => range.Next < text.Length ||
        (range.Next > range.Start && IsHardBreak(text[range.Next - 1]));

    internal static bool IsHardBreak(char c) => c is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029' or '\v' or '\f';

    internal static int FitPrefix(string text, int start, int end, Func<int, bool> fits, bool findBest,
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
        var next = UnicodeTextData.Joining(UnicodeScalar.DecodeRune(text.AsSpan(offset), out _).Value);
        if (next is not (JoiningType.R or JoiningType.D or JoiningType.C)) return false;
        while (offset > 0)
        {
            Rune.DecodeLastFromUtf16(text.AsSpan(0, offset), out var rune, out int length);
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
}
