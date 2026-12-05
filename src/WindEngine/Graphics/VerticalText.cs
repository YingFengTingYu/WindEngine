namespace WindEngine;

public enum VerticalColumnOrder { RightToLeft, LeftToRight }
internal sealed record VerticalGlyphLayout(StbGlyphPosition[] Glyphs, float Width, float Height, int Columns);

internal sealed partial class StbFontRun
{
    private sealed record VerticalUnit(float Advance, bool Sideways, StbGlyphPosition[] Glyphs, float CenterX, float OriginY);
    private readonly Dictionary<(string, float, int, int, VerticalColumnOrder, TextTrimming), VerticalGlyphLayout> verticalLayouts = [];

    internal VerticalGlyphLayout Vertical(string text, float maxHeight, int columnSpacing, int maxColumns,
        VerticalColumnOrder order, TextTrimming trimming, bool cache)
    {
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            var key = (text, maxHeight, columnSpacing, maxColumns, order, trimming);
            cache &= text.Length <= 4096;
            if (cache && verticalLayouts.TryGetValue(key, out var cached)) return cached;
            int[] elements = [.. UnicodeBreaks.Starts(text), text.Length];
            var units = new VerticalUnit[elements.Length - 1];
            for (int i = 0; i < units.Length; i++)
                if (!TextLineBreaker.IsHardBreak(text[elements[i]]))
                    units[i] = MakeUnit(text[elements[i]..elements[i + 1]]);

            VerticalUnit hyphen = null;
            float LayoutRange(int first, int stop, int hyphenAt, Action<VerticalUnit, float> emit = null)
            {
                float pen = 0;
                VerticalUnit UnitAt(int i) => elements[i] == hyphenAt ? hyphen ??= MakeUnit("-") : units[i];
                for (int i = first; i < stop;)
                {
                    int start = elements[i];
                    var unit = UnitAt(i++);
                    if (text[start] == '\t')
                        pen += Font.TabAdvance(pen, TabInterval);
                    else
                    {
                        if (unit.Sideways)
                        {
                            while (i < stop && UnitAt(i).Sideways) i++;
                            unit = SidewaysUnit(TextLineBreaker.DisplaySlice(text, start, elements[i], hyphenAt));
                        }
                        emit?.Invoke(unit, pen);
                        pen += unit.Advance;
                    }
                }
                return pen;
            }
            float Measure(int start, int end, int hyphenAt) =>
                LayoutRange(Array.BinarySearch(elements, start), Array.BinarySearch(elements, end), hyphenAt);
            var columns = TextLineBreaker.Lines(text, maxHeight, Measure).Take(maxColumns == int.MaxValue ? maxColumns : maxColumns + 1).ToList();
            int count = Math.Min(columns.Count, maxColumns);
            var output = new List<StbGlyphPosition>();
            float height = 0;
            for (int col = 0; col < count; col++)
            {
                var range = columns[col];
                float center = LineHeight / 2 + (order == VerticalColumnOrder.LeftToRight ? col : count - col - 1) * (LineHeight + columnSpacing);
                int first = Array.BinarySearch(elements, range.Start), stop = Array.BinarySearch(elements, range.End);
                int hyphenAt = range.HyphenAt;
                bool trim = trimming == TextTrimming.Ellipsis && (col + 1 == maxColumns && columns.Count > maxColumns ||
                    LayoutRange(first, stop, hyphenAt) > maxHeight);
                var suffix = trim ? MakeUnit("…") : null;
                if (trim)
                {
                    if (suffix.Advance > maxHeight) continue;
                    hyphenAt = -1;
                    int low = first, high = stop + 1;
                    while (low + 1 < high)
                    {
                        int mid = low + (high - low) / 2;
                        if (LayoutRange(first, mid, hyphenAt) + suffix.Advance <= maxHeight) low = mid;
                        else high = mid;
                    }
                    stop = low;
                }
                float used = LayoutRange(first, stop, hyphenAt, Emit);
                if (trim)
                {
                    Emit(suffix, used);
                    used += suffix.Advance;
                }
                height = Math.Max(height, used);

                void Emit(VerticalUnit unit, float pen)
                {
                    foreach (var g in unit.Glyphs)
                        output.Add(unit.Sideways
                            ? g with { X = center - unit.OriginY - g.Y, Y = pen + g.X, Clockwise = true }
                            : g with { X = center - unit.CenterX + g.X, Y = pen + unit.OriginY + g.Y });
                }
            }
            var layout = new VerticalGlyphLayout(output.ToArray(), count == 0 ? 0 : LineHeight + (count - 1) * (LineHeight + columnSpacing), height, count);
            if (cache)
            {
                if (verticalLayouts.Count >= 128) verticalLayouts.Clear();
                verticalLayouts[key] = layout;
            }
            return layout;
        }
    }

    private VerticalUnit MakeUnit(string cluster)
    {
        if (cluster == "\t") return new(TabInterval, false, [], 0, 0);
        int scalar = Font.DecodeRune(cluster, out _).Value;
        int orientation = UnicodeTextData.VerticalOrientation(scalar);
        if (orientation == 0) return SidewaysUnit(cluster);
        var positions = new List<StbGlyphPosition>();
        float width = ShapeLine(cluster, 0, 0, positions, [], true);
        if (positions.Count == 0) return new(0, false, [], 0, 0);
        var metric = data.GetMetrics(positions[0].GlyphIndex);
        if (orientation == 2 && metric.GlyphId == metric.Face.FindGlyph(scalar))
            return new(width, true, positions.ToArray(), 0, Ascent - LineHeight / 2);
        float scale = metric.Scale / StbFontData.Resolution;
        return new(metric.Face.Tables.Advance(metric.GlyphId, true) * scale, false, positions.ToArray(),
            width / 2, metric.Face.VerticalOrigin(metric.GlyphId) * scale);
    }

    private VerticalUnit SidewaysUnit(string text)
    {
        var layout = Shape(text, 0, true);
        return new(layout.Width, true, layout.Glyphs, 0, Ascent - LineHeight / 2);
    }
}
