namespace WindEngine.Text.HitTesting;

internal interface ITextLine
{
    int Start { get; }
    int End { get; }
    TextHitMap HitMap { get; }
}

// Coordinates along the advance axis are local to the row or column.
// Source indices are always relative to the original UTF-16 paragraph.
internal static class TextLineMapping
{
    internal static int Find<T>(IReadOnlyList<T> lines, TextCaret caret) where T : ITextLine
    {
        int low = 0, high = lines.Count - 1;
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (lines[mid].Start <= caret.Offset) low = mid;
            else high = mid - 1;
        }
        if (low > 0 && caret.Affinity == TextAffinity.Upstream && lines[low].Start == caret.Offset &&
            lines[low - 1].End == caret.Offset) return low - 1;
        return low;
    }

    internal static TextCaret Hit(ITextLine line, float advance)
    {
        var caret = line.HitMap.HitTestCaret(advance);
        return caret with { Offset = line.Start + caret.Offset };
    }

    internal static float Position(ITextLine line, TextCaret caret) =>
        line.HitMap.CaretX(caret with { Offset = Math.Clamp(caret.Offset, line.Start, line.End) - line.Start });

    internal static IEnumerable<TextInterval> Select(ITextLine line, int start, int end) =>
        line.HitMap.Selection(start - line.Start, end - line.Start);
}
