using WindEngine.Fonts;
using WindEngine.Text.Bidi;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Layout;

internal static class ParagraphComposer
{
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
        foreach (var next in TextLineBreaker.Lines(text, width, Measure, dictionaryBreaks, wrap, preserveSpaces: editable, firstIndent: firstIndent,
            pendingContextStart: pendingContextStart).Take(maxLines))
        {
            if (next.Start >= visibleLimit && visibleLimit < text.Length) break;
            var range = next;
            float indent = lines.Count == 0 ? firstIndent : 0;
            float available = Math.Max(0, width - indent);
            bool more = TextLineBreaker.HasMore(text, range);
            if (range.End > visibleLimit) range = range with { End = visibleLimit };
            string value;
            int length = range.End - range.Start;
            var context = paragraph;
            int lineStart = range.Start;
            bool lastLine = lines.Count + 1 == maxLines;
            bool truncated = trimming == TextTrimming.Ellipsis && ((more && lastLine) ||
                float.IsFinite(available) && (wrap ? Measure(range.Start, range.End, range.HyphenAt) > available :
                    TextLineBreaker.FitPrefix(text, range.Start, range.End, end => Measure(range.Start, end, -1) <= available, findBest: false,
                        pendingContextStart) != range.End));
            if (truncated)
            {
                // Keep the paragraph's directional context when measuring the displayed suffix.
                int paragraphStart = range.Start;
                if (paragraph.HasResolvedLevels)
                    while (paragraphStart > 0 && !TextLineBreaker.IsHardBreak(text[paragraphStart - 1])) paragraphStart--;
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
                    while (prefixEnd < limit && !TextLineBreaker.IsHardBreak(text[prefixEnd])) prefixEnd++;
                }
                int fit = TextLineBreaker.FitPrefix(text, range.Start, prefixEnd, FitsEllipsis, findBest: true, pendingContextStart);
                length = Math.Max(0, fit - range.Start);
                value = fitting;
            }
            else value = TextLineBreaker.DisplaySlice(text, range.Start, range.End, range.HyphenAt);
            var gaps = new HashSet<int>();
            if (alignment == TextAlignment.Justify && range.SoftWrap && !truncated && float.IsFinite(width))
            {
                var allowed = dictionaryBreaks.Opportunities(value);
                foreach (int offset in UnicodeBreaks.Starts(value))
                    if (offset > 0 && !TextLineBreaker.IsBreakableSpace(value, offset) && allowed[offset]) gaps.Add(range.Start + offset);
            }
            // Managed glyph runs can stretch retained positions without changing the shaping context.
            var (fragments, advance) = context.PrepareLine(font, lineStart, lineStart + value.Length,
                font is TrueTypeFont ? null : gaps, truncated ? -1 : range.HyphenAt);
            float used = advance;
            float room = float.IsFinite(available) ? Math.Max(0, available - used) : 0;
            float shift = indent + (alignment switch { TextAlignment.Center => room / 2, TextAlignment.Right => room, _ => 0 });
            int[] gapOwners = gaps.Count > 0 && room > 0 ? VisualGapOwners(fragments, gaps) : null;
            int gapCount = gapOwners?.Count(i => i >= 0) ?? 0;
            TextJustification.JustificationGap[][] runGaps = null;
            if (font is TrueTypeFont && gapOwners != null && gaps.Count > 0)
            {
                var remaining = gaps.Order().ToArray();
                runGaps = new TextJustification.JustificationGap[fragments.Length][];
                for (int i = 0; i < fragments.Length; i++)
                {
                    runGaps[i] = TextJustification.JustificationGaps(fragments[i], remaining);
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
                    fragment = fragment with { Prepared = TextJustification.ExpandRun(fragment.Prepared, withinRun, extra) };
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
