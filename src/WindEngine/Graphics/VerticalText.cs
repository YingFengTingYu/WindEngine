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
            var elements = UnicodeBreaks.Starts(text);
            var units = new Dictionary<int, VerticalUnit>();
            var prefix = new Dictionary<int, float> { [0] = 0 };
            float total = 0;
            for (int i = 0; i < elements.Length; i++)
            {
                int start = elements[i], end = i + 1 < elements.Length ? elements[i + 1] : text.Length;
                if (!TextLineBreaker.IsHardBreak(text[start]))
                {
                    var unit = MakeUnit(text[start..end]);
                    units.Add(start, unit);
                    total += unit.Advance;
                }
                prefix[end] = total;
            }
            VerticalUnit hyphen = null;
            float Measure(int start, int end, int hyphenAt = -1)
            {
                float pen = 0;
                for (int tab = text.IndexOf('\t', start, end - start); tab >= 0; tab = text.IndexOf('\t', start, end - start))
                {
                    pen += prefix[tab] - prefix[start];
                    pen += Font.TabAdvance(pen, TabInterval);
                    start = tab + 1;
                }
                return pen + (prefix[end] - prefix[start]) + (hyphenAt < 0 ? 0 : (hyphen ??= MakeUnit("-")).Advance);
            }
            var columns = TextLineBreaker.Lines(text, maxHeight, Measure).Take(maxColumns == int.MaxValue ? maxColumns : maxColumns + 1).ToList();
            int count = Math.Min(columns.Count, maxColumns);
            var output = new List<StbGlyphPosition>();
            float height = 0;
            for (int col = 0; col < count; col++)
            {
                var range = columns[col];
                float center = LineHeight / 2 + (order == VerticalColumnOrder.LeftToRight ? col : count - col - 1) * (LineHeight + columnSpacing);
                float pen = 0;
                bool ellipsis = trimming == TextTrimming.Ellipsis && (col + 1 == maxColumns && columns.Count > maxColumns ||
                    Measure(range.Start, range.End) > maxHeight);
                var suffix = ellipsis ? MakeUnit("…") : null;
                for (int at = range.Start; at < range.End;)
                {
                    var unit = at == range.HyphenAt && !ellipsis ? hyphen : units[at];
                    if (text[at] == '\t') unit = unit with { Advance = Font.TabAdvance(pen, TabInterval) };
                    if (suffix != null && pen + unit.Advance + suffix.Advance > maxHeight) break;
                    int end = at + UnicodeBreaks.GraphemeLength(text.AsSpan(at));
                    if (unit.Sideways)
                    {
                        // Shape contiguous sideways text together to retain ligatures and kerning.
                        while (end < range.End && units[end].Sideways)
                        {
                            int next = end + UnicodeBreaks.GraphemeLength(text.AsSpan(end));
                            if (suffix != null && pen + Measure(at, next) + suffix.Advance > maxHeight) break;
                            end = next;
                        }
                        var horizontal = Shape(TextLineBreaker.DisplaySlice(text, at, end, ellipsis ? -1 : range.HyphenAt), 0, false);
                        unit = new(horizontal.Width, true, horizontal.Glyphs, 0, Ascent - LineHeight / 2);
                    }
                    Emit(unit);
                    at = end;
                }
                if (suffix != null && pen + suffix.Advance <= maxHeight) Emit(suffix);
                height = Math.Max(height, pen);

                void Emit(VerticalUnit unit)
                {
                    foreach (var g in unit.Glyphs)
                        output.Add(unit.Sideways
                            ? g with { X = center - unit.OriginY - g.Y, Y = pen + g.X, Clockwise = true }
                            : g with { X = center - unit.CenterX + g.X, Y = pen + unit.OriginY + g.Y });
                    pen += unit.Advance;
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
        if (orientation == 0)
        {
            var horizontal = Shape(cluster, 0, true);
            return new(horizontal.Width, true, horizontal.Glyphs, 0, Ascent - LineHeight / 2);
        }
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
}
