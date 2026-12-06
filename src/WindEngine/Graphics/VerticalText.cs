namespace WindEngine;

public enum VerticalColumnOrder { RightToLeft, LeftToRight }
internal sealed record VerticalColumn(int Start, int End, float Left, TextHitMap Map);
internal sealed record VerticalGlyphLayout(StbGlyphPosition[] Glyphs, float Width, float Height, VerticalColumn[] Lines, float ColumnWidth)
{
    internal int Columns => Lines.Length;
}

/// <summary>A retained vertical layout. Coordinates are relative to its top-left corner.</summary>
public sealed class VerticalTextLayout
{
    internal TrueTypeFont Font { get; }
    internal VerticalGlyphLayout[] Layers { get; }
    internal bool[] EnabledLayers { get; }
    internal Vector2 Scale { get; }
    private readonly VerticalGlyphLayout main;
    public float Width => main.Width * Scale.X;
    public float Height => main.Height * Scale.Y;

    internal VerticalTextLayout(TrueTypeFont font, VerticalGlyphLayout[] layers, int layoutLayer, bool[] enabledLayers, Vector2 scale)
    {
        Font = font;
        Layers = layers;
        EnabledLayers = enabledLayers;
        main = layers[layoutLayer];
        Scale = scale;
    }

    public TextCaret HitTestCaret(float x, float y)
    {
        if (main.Columns == 0) return default;
        var nearest = main.Lines[0];
        float best = float.PositiveInfinity;
        foreach (var column in main.Lines)
        {
            // The caret sits at its column's left edge, even when it touches the previous column.
            if (x == column.Left * Scale.X)
            {
                nearest = column;
                break;
            }
            float distance = Math.Abs(x - (column.Left + main.ColumnWidth / 2) * Scale.X);
            if (distance < best) { best = distance; nearest = column; }
        }
        var caret = nearest.Map.HitTestCaret(Scale.Y == 0 ? 0 : y / Scale.Y);
        return caret with { Offset = caret.Offset + nearest.Start };
    }

    public Vector2 GetCaretPosition(TextCaret caret)
    {
        if (main.Columns == 0) return default;
        int i = 0;
        while (i + 1 < main.Columns && main.Lines[i + 1].Start <= caret.Offset)
        {
            if (caret.Affinity == TextAffinity.Upstream && main.Lines[i].End == caret.Offset) break;
            i++;
        }
        var line = main.Lines[i];
        int offset = Math.Clamp(caret.Offset, line.Start, line.End) - line.Start;
        return new(line.Left * Scale.X, line.Map.CaretX(caret with { Offset = offset }) * Scale.Y);
    }

    public IEnumerable<FRect> Selection(int start, int end)
    {
        foreach (var column in main.Lines)
            foreach (var interval in column.Map.Selection(start - column.Start, end - column.Start))
                yield return new(column.Left * Scale.X, interval.Left * Scale.Y, main.ColumnWidth * Scale.X,
                    (interval.Right - interval.Left) * Scale.Y);
    }
}

internal sealed partial class StbFontRun
{
    private sealed record VerticalUnit(float Advance, bool Sideways, StbGlyphPosition[] Glyphs, float CenterX, float OriginY, TextCell[] Cells = null);
    private readonly Dictionary<(string, float, int, int, VerticalColumnOrder, TextTrimming, float), VerticalGlyphLayout> verticalLayouts = [];

    internal VerticalGlyphLayout Vertical(string text, float maxHeight, int columnSpacing, int maxColumns,
        VerticalColumnOrder order, TextTrimming trimming, bool cache, float reduction = 0, DictionaryLineBreaks dictionaryBreaks = null)
    {
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            if (text.Length == 0 || maxColumns <= 0) return new([], 0, 0, [], LineHeight);
            var key = (text, maxHeight, columnSpacing, maxColumns, order, trimming, reduction);
            cache &= text.Length <= 4096;
            if (cache && verticalLayouts.TryGetValue(key, out var cached)) return cached;
            int[] elements = [.. UnicodeBreaks.Starts(text), text.Length];
            var units = new VerticalUnit[elements.Length - 1];
            VerticalUnit hyphen = null;
            VerticalUnit UnitAt(int i, int hyphenAt) => elements[i] == hyphenAt
                ? hyphen ??= MakeUnit("-", reduction)
                : units[i] ??= MakeUnit(text[elements[i]..elements[i + 1]], reduction);
            float LayoutRange(int first, int stop, int hyphenAt, Action<VerticalUnit, float, int, int, float> emit = null)
            {
                float pen = 0;
                for (int i = first; i < stop;)
                {
                    int start = elements[i];
                    var unit = UnitAt(i++, hyphenAt);
                    float advance = unit.Advance;
                    if (text[start] == '\t') advance = Font.TabAdvance(pen, TabInterval - 4 * reduction);
                    else if (unit.Sideways)
                    {
                        int next = i;
                        while (i < stop && UnitAt(i, hyphenAt).Sideways) i++;
                        if (next < i) unit = SidewaysUnit(TextLineBreaker.DisplaySlice(text, start, elements[i], hyphenAt), reduction);
                        advance = unit.Advance;
                    }
                    emit?.Invoke(unit, pen, start, elements[i], advance);
                    pen += advance;
                }
                return pen;
            }
            float Measure(int start, int end, int hyphenAt) =>
                LayoutRange(Array.BinarySearch(elements, start), Array.BinarySearch(elements, end), hyphenAt);
            var columns = TextLineBreaker.Lines(text, maxHeight, Measure, dictionaryBreaks).Take(maxColumns).ToList();
            int count = columns.Count;
            var lines = new VerticalColumn[count];
            var output = new List<StbGlyphPosition>();
            float height = 0;
            for (int col = 0; col < count; col++)
            {
                var range = columns[col];
                float center = LineHeight / 2 + (order == VerticalColumnOrder.LeftToRight ? col : count - col - 1) * (LineHeight + columnSpacing);
                int first = Array.BinarySearch(elements, range.Start), stop = Array.BinarySearch(elements, range.End);
                int hyphenAt = range.HyphenAt;
                bool trim = trimming == TextTrimming.Ellipsis && (col + 1 == maxColumns && TextLineBreaker.HasMore(text, range) ||
                    LayoutRange(first, stop, hyphenAt) > maxHeight);
                var suffix = trim ? MakeUnit("…", reduction) : null;
                if (trim)
                {
                    if (suffix.Advance > maxHeight)
                    {
                        lines[col] = new(range.Start, range.Start, center - LineHeight / 2, new([]));
                        continue;
                    }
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
                var cells = new List<TextCell>();
                float used = LayoutRange(first, stop, hyphenAt, Emit);
                if (trim)
                {
                    Emit(suffix, used, elements[stop], elements[stop], suffix.Advance);
                    used += suffix.Advance;
                }
                lines[col] = new(range.Start, elements[stop], center - LineHeight / 2, new(cells));
                height = Math.Max(height, used);

                void Emit(VerticalUnit unit, float pen, int start, int end, float advance)
                {
                    int offset = start - range.Start;
                    if (unit.Cells != null && start < end)
                    {
                        foreach (var cell in unit.Cells)
                            cells.Add(cell with { Start = offset + cell.Start, End = offset + cell.End,
                                Left = pen + cell.Left, Right = pen + cell.Right });
                    }
                    else cells.Add(new(offset, end - range.Start, pen, pen + advance, false));
                    foreach (var g in unit.Glyphs)
                        output.Add(unit.Sideways
                            ? g with { X = center - unit.OriginY - g.Y, Y = pen + g.X, Clockwise = true }
                            : g with { X = center - unit.CenterX + g.X, Y = pen + unit.OriginY + g.Y });
                }
            }
            var layout = new VerticalGlyphLayout(output.ToArray(), count == 0 ? 0 : LineHeight + (count - 1) * (LineHeight + columnSpacing), height, lines, LineHeight);
            if (cache)
            {
                if (verticalLayouts.Count >= 128) verticalLayouts.Clear();
                verticalLayouts[key] = layout;
            }
            return layout;
        }
    }

    private VerticalUnit MakeUnit(string cluster, float reduction)
    {
        if (cluster == "\t") return new(TabInterval, false, [], 0, 0);
        int scalar = Font.DecodeRune(cluster, out _).Value;
        int orientation = UnicodeTextData.VerticalOrientation(scalar);
        if (orientation == 0) return SidewaysUnit(cluster, reduction);
        var positions = new List<StbGlyphPosition>();
        float width = ShapeLine(cluster, 0, 0, positions, [], true);
        if (positions.Count == 0) return new(0, false, [], 0, 0);
        var metric = data.GetMetrics(positions[0].GlyphIndex);
        if (orientation == 2 && metric.GlyphId == metric.Face.FindGlyph(scalar))
            return SidewaysUnit(cluster, reduction);
        float scale = metric.Scale / StbFontData.Resolution;
        return new(Math.Max(0, metric.Face.Tables.Advance(metric.GlyphId, true) * scale - reduction * cluster.Length), false, positions.ToArray(),
            width / 2, metric.Face.VerticalOrigin(metric.GlyphId) * scale);
    }

    private VerticalUnit SidewaysUnit(string text, float reduction)
    {
        var layout = Shape(text, 0, true, advanceReduction: reduction);
        return new(layout.Width, true, layout.Glyphs, 0, Ascent - LineHeight / 2, layout.Cells);
    }
}
