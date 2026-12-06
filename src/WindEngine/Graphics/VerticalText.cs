namespace WindEngine;

public enum VerticalColumnOrder { RightToLeft, LeftToRight }
internal sealed record VerticalColumn(int Start, int End, float Left, TextHitMap Map,
    int HyphenAt = -1, TextInterval? Ellipsis = null);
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
    private sealed record VerticalUnit(float Advance, bool Sideways, StbGlyphPosition[] Glyphs, float CenterX, float OriginY,
        TextCell[] Cells = null, int PendingContextStart = int.MaxValue);

    private sealed class VerticalUnits(StbFontRun run, string text, int[] elements, float reduction, TextFeatureSlice features)
    {
        private readonly VerticalUnit[] units = new VerticalUnit[elements.Length - 1];
        private readonly Dictionary<(string Text, TextFeatureSlice Features, bool Place), VerticalUnit> upright = [];
        private VerticalUnit hyphen;
        private VerticalUnit UnitAt(int i, int hyphenAt)
        {
            int start = elements[i], end = elements[i + 1];
            var slice = features.Window(start, end - start);
            if (start == hyphenAt) return slice.Empty ? hyphen ??= run.MakeUnit("-", reduction) : run.MakeUnit("-", reduction, slice);
            return units[i] ??= run.MakeUnit(text[start..end], reduction, slice);
        }

        private bool SidewaysAt(int i, int hyphenAt)
        {
            int start = elements[i];
            if (start == hyphenAt) return true;
            int orientation = UnicodeTextData.VerticalOrientation(Font.DecodeRune(text.AsSpan(start), out _).Value);
            // A transformed-rotated grapheme can join the upright run when the
            // face supplies its vertical form. Otherwise keep it with sideways text.
            return orientation == 0 || orientation == 2 && UnitAt(i, hyphenAt).Sideways;
        }

        private VerticalUnit UprightAt(string display, TextFeatureSlice ranges, bool place)
        {
            var key = (display, ranges, place);
            if (upright.TryGetValue(key, out var unit)) return unit;
            unit = run.UprightUnit(display, reduction, ranges, place);
            // Repeated short spans can recur across probes and columns.
            if (display.Length <= 128 && upright.Count < 128) upright.Add(key, unit);
            return unit;
        }

        internal float LayoutRange(int first, int stop, int hyphenAt, Action<VerticalUnit, float, int, int, float> emit = null)
        {
            float pen = 0;
            for (int i = first; i < stop;)
            {
                int initial = i, start = elements[i++];
                VerticalUnit unit;
                float advance;
                if (text[start] == '\t')
                {
                    unit = UnitAt(initial, hyphenAt);
                    advance = Font.TabAdvance(pen, run.TabInterval - 4 * reduction);
                }
                else
                {
                    bool sideways = SidewaysAt(initial, hyphenAt);
                    while (i < stop && text[elements[i]] != '\t' && SidewaysAt(i, hyphenAt) == sideways) i++;
                    if (i == initial + 1) unit = UnitAt(initial, hyphenAt);
                    else
                    {
                        string display = TextLineBreaker.DisplaySlice(text, start, elements[i], hyphenAt);
                        var slice = features.Window(start, display.Length);
                        unit = sideways ? run.SidewaysUnit(display, reduction, slice) : UprightAt(display, slice, emit != null);
                    }
                    advance = unit.Advance;
                }
                emit?.Invoke(unit, pen, start, elements[i], advance);
                pen += advance;
            }
            return pen;
        }

        internal int PendingContextStart(int from, int to)
        {
            int pending = int.MaxValue;
            LayoutRange(Array.BinarySearch(elements, from), Array.BinarySearch(elements, to), -1, (unit, _, start, end, _) =>
            {
                if (end == to && unit.PendingContextStart != int.MaxValue) pending = start + unit.PendingContextStart;
            });
            return pending;
        }
    }

    private readonly Dictionary<(string, float, int, int, VerticalColumnOrder, TextTrimming, float), VerticalGlyphLayout> verticalLayouts = [];

    internal VerticalGlyphLayout Vertical(string text, float maxHeight, int columnSpacing, int maxColumns,
        VerticalColumnOrder order, TextTrimming trimming, bool cache, float reduction = 0, DictionaryLineBreaks dictionaryBreaks = null, TextFeatureSlice features = default)
    {
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            if (text.Length == 0 || maxColumns <= 0) return new([], 0, 0, [], ColumnWidth);
            var key = (text, maxHeight, columnSpacing, maxColumns, order, trimming, reduction);
            cache &= features.Empty && text.Length <= 4096;
            if (cache && verticalLayouts.TryGetValue(key, out var cached)) return cached;
            int[] elements = [.. UnicodeBreaks.Starts(text), text.Length];
            var units = new VerticalUnits(this, text, elements, reduction, features);
            var measureRun = features.Empty && float.IsFinite(maxHeight) ? ForMeasurement(vertical: true) : this;
            var probes = measureRun == this ? units : new VerticalUnits(measureRun, text, elements, reduction, features);
            float Measure(int start, int end, int hyphenAt) =>
                probes.LayoutRange(Array.BinarySearch(elements, start), Array.BinarySearch(elements, end), hyphenAt);
            var columns = TextLineBreaker.Lines(text, maxHeight, Measure, dictionaryBreaks, graphemeBoundaries: elements,
                pendingContextStart: probes.PendingContextStart).Take(maxColumns).ToList();
            int count = columns.Count;
            var lines = new VerticalColumn[count];
            var output = new List<StbGlyphPosition>();
            float height = 0;
            for (int col = 0; col < count; col++)
            {
                var range = columns[col];
                float center = ColumnWidth / 2 + (order == VerticalColumnOrder.LeftToRight ? col : count - col - 1) * (ColumnWidth + columnSpacing);
                int first = Array.BinarySearch(elements, range.Start), stop = Array.BinarySearch(elements, range.End);
                int hyphenAt = range.HyphenAt;
                bool trim = trimming == TextTrimming.Ellipsis && (col + 1 == maxColumns && TextLineBreaker.HasMore(text, range) ||
                    probes.LayoutRange(first, stop, hyphenAt) > maxHeight);
                var suffix = trim ? measureRun.MakeUnit("…", reduction) : null;
                if (trim)
                {
                    if (suffix.Advance > maxHeight)
                    {
                        lines[col] = new(range.Start, range.Start, center - ColumnWidth / 2, new([]));
                        continue;
                    }
                    hyphenAt = -1;
                    stop = TextLineBreaker.FitBoundaries(text, first, stop, i => elements[i],
                        i => probes.LayoutRange(first, i, -1) + suffix.Advance <= maxHeight,
                        pendingContextStart: probes.PendingContextStart);
                }
                var cells = new List<TextCell>();
                float used = units.LayoutRange(first, stop, hyphenAt, Emit);
                TextInterval? ellipsis = null;
                if (trim)
                {
                    if (measureRun != this) suffix = MakeUnit("…", reduction);
                    Emit(suffix, used, elements[stop], elements[stop], suffix.Advance);
                    ellipsis = new(used, used + suffix.Advance);
                    used += suffix.Advance;
                }
                var marker = trim ? null : range.BreakMarker(text, used, ColumnWidth);
                lines[col] = new(range.Start, elements[stop], center - ColumnWidth / 2, new(cells, lineBreak: marker), hyphenAt, ellipsis);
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
                    foreach (var glyph in unit.Glyphs)
                        output.Add(PlaceVerticalGlyph(unit, glyph, center, pen));
                }
            }
            var layout = new VerticalGlyphLayout(output.ToArray(), count == 0 ? 0 : ColumnWidth + (count - 1) * (ColumnWidth + columnSpacing), height, lines, ColumnWidth);
            if (cache)
            {
                if (verticalLayouts.Count >= 128) verticalLayouts.Clear();
                verticalLayouts[key] = layout;
            }
            return layout;
        }
    }

    internal VerticalGlyphLayout AlignVerticalLayer(string text, VerticalGlyphLayout body, float reduction, TextFeatureSlice features = default)
    {
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            var glyphs = new List<StbGlyphPosition>();
            foreach (var column in body.Lines)
            {
                float center = column.Left + body.ColumnWidth / 2;
                if (column.Start < column.End)
                {
                    string display = TextLineBreaker.DisplaySlice(text, column.Start, column.End, column.HyphenAt);
                    int[] elements = [.. UnicodeBreaks.Starts(display), display.Length];
                    var units = new VerticalUnits(this, display, elements, reduction, features.Window(column.Start, display.Length));
                    var bodyCenters = new Dictionary<int, float>(column.Map.Cells.Count);
                    foreach (var cell in column.Map.Cells)
                        if (cell.Start < cell.End) bodyCenters.TryAdd(cell.Start, (cell.Left + cell.Right) / 2);

                    units.LayoutRange(0, elements.Length - 1, -1, (unit, _, start, _, advance) =>
                    {
                        if (unit.Glyphs.Length == 0) return;
                        // Keep the layer's glyph metrics and attach each grapheme to its body cell.
                        if (unit.Cells == null)
                        {
                            float top = BodyCenter(start) - advance / 2;
                            foreach (var glyph in unit.Glyphs)
                                glyphs.Add(PlaceVerticalGlyph(unit, glyph, center, top));
                            return;
                        }

                        var localCenters = new Dictionary<int, float>(unit.Cells.Length);
                        foreach (var cell in unit.Cells)
                            localCenters.TryAdd(cell.Start, (cell.Left + cell.Right) / 2);
                        foreach (var glyph in unit.Glyphs)
                        {
                            float top = BodyCenter(start + glyph.Source) - localCenters.GetValueOrDefault(glyph.Source, advance / 2);
                            glyphs.Add(PlaceVerticalGlyph(unit, glyph, center, top));
                        }
                    });

                    float BodyCenter(int start) => bodyCenters.TryGetValue(start, out float value) ? value : column.Map.CaretX(start);
                }

                if (column.Ellipsis is { } interval)
                {
                    var suffix = MakeUnit("…", reduction);
                    float top = (interval.Left + interval.Right - suffix.Advance) / 2;
                    foreach (var glyph in suffix.Glyphs)
                        glyphs.Add(PlaceVerticalGlyph(suffix, glyph, center, top));
                }
            }
            return body with { Glyphs = glyphs.ToArray() };
        }
    }

    private static StbGlyphPosition PlaceVerticalGlyph(VerticalUnit unit, StbGlyphPosition glyph, float center, float top) =>
        unit.Sideways
            ? glyph with { X = center - unit.OriginY - glyph.Y, Y = top + glyph.X, Clockwise = true }
            : glyph with { X = center - unit.CenterX + glyph.X, Y = top + unit.OriginY + glyph.Y };

    private VerticalUnit MakeUnit(string cluster, float reduction, TextFeatureSlice features = default)
    {
        if (cluster == "\t") return new(TabInterval, false, [], 0, 0);
        int scalar = Font.DecodeRune(cluster, out _).Value;
        int orientation = UnicodeTextData.VerticalOrientation(scalar);
        if (orientation == 0) return SidewaysUnit(cluster, reduction, features);
        var positions = new List<StbGlyphPosition>();
        float width = ShapeLine(cluster, 0, 0, positions, [], out int pending, true, ranges: features);
        if (positions.Count == 0) return new(0, false, [], 0, 0);
        var first = positions[0];
        var metric = data.GetMetrics(first.GlyphIndex);
        int baseGlyph = first.BaseGlyphId >= 0 ? first.BaseGlyphId : metric.GlyphId;
        if (orientation == 2 && baseGlyph == metric.Face.FindGlyph(scalar))
            return SidewaysUnit(cluster, reduction, features);
        var (advance, center, origin) = UprightMetrics(metric, baseGlyph, cluster.Length, reduction, width);
        return new(advance, false, positions.ToArray(), center, origin, PendingContextStart: pending);
    }

    private static (float Advance, float Center, float Origin) UprightMetrics(
        StbGlyphMetrics metric, int baseGlyph, int length, float reduction, float width)
    {
        if (metric.Bitmap.VerticalPlacement)
            return (Math.Max(0, metric.Advance / StbFontData.Resolution - reduction * length), 0, 0);
        float scale = metric.Scale / StbFontData.Resolution;
        return (VerticalAdvance(metric.Face, baseGlyph, length, reduction, scale), width / 2, metric.Face.VerticalOrigin(baseGlyph) * scale);
    }

    private static float VerticalAdvance(StbFontFace face, int glyph, int length, float reduction, float scale) =>
        Math.Max(0, face.Tables.Advance(glyph, true) * scale - reduction * length);

    private VerticalUnit UprightUnit(string text, float reduction, TextFeatureSlice ranges, bool place)
    {
        var segments = ShapeSegments(text, 0, true, null, ranges, out var marks, out int pending);
        // Shape neighboring upright graphemes together. Only a ligature or reordered
        // syllable that spans multiple graphemes shares their vertical advance.
        var groupStarts = new int[text.Length];
        foreach (var segment in segments)
            foreach (var glyph in segment.Glyphs)
            {
                var range = segment.Reordered?.GetValueOrDefault(glyph.Syllable, (glyph.Start, glyph.End)) ?? (glyph.Start, glyph.End);
                groupStarts[range.Start] = Math.Max(groupStarts[range.Start], range.End);
            }
        int[] boundaries = [.. UnicodeBreaks.Starts(text), text.Length];
        for (int i = 0; i + 1 < boundaries.Length;)
        {
            int start = boundaries[i], end = boundaries[++i];
            for (int at = start; at < end; at++)
            {
                end = Math.Max(end, groupStarts[at]);
                groupStarts[at] = start;
            }
            while (boundaries[i] < end) i++;
        }

        var groups = new List<Segment>[text.Length];
        foreach (var segment in segments)
        {
            int previous = -1;
            List<ShapedGlyph> glyphs = null;
            foreach (var glyph in segment.Glyphs)
            {
                int start = groupStarts[glyph.Start];
                if (start != previous)
                {
                    glyphs = [];
                    (groups[start] ??= []).Add(segment with { Glyphs = glyphs });
                    previous = start;
                }
                glyphs.Add(glyph);
            }
        }
        var groupMarks = marks?.ToLookup(mark => groupStarts[mark.Start]);
        var output = place ? new List<StbGlyphPosition>() : null;
        var cells = place ? new List<TextCell>(boundaries.Length - 1) : null;
        var positions = new List<StbGlyphPosition>();
        var localCells = new List<TextCell>();
        float pen = 0;
        for (int i = 0; i + 1 < boundaries.Length;)
        {
            int start = boundaries[i], next = i + 1;
            while (boundaries[next] < text.Length && groupStarts[boundaries[next]] == start) next++;
            float advance = 0;
            float[] stops = null;
            if (groups[start] is { } group)
            {
                int end = boundaries[next];
                var segment = group[0];
                var face = faces[segment.Face];
                if (!place && group.Count == 1 && !face.HasMonochromeStrikes)
                {
                    // Upright outline advances depend only on the resulting base glyph.
                    var glyph = (segment.Level & 1) == 0 ? segment.Glyphs[0] : segment.Glyphs[^1];
                    float scale = (Pixels * GetSourceScale(segment.Face) / face.Tables["head"].U16(18)) / StbFontData.Resolution;
                    advance = VerticalAdvance(face, glyph.Id, end - start, reduction, scale);
                }
                else
                {
                    int groupPending = int.MaxValue;
                    float width = PositionLine(text[start..end], start, 0, positions, localCells, group,
                        groupMarks?[start].ToList(), true, 0, ranges, ref groupPending);
                    var firstGlyph = positions[0];
                    var metric = data.GetMetrics(firstGlyph.GlyphIndex);
                    int baseGlyph = firstGlyph.BaseGlyphId >= 0 ? firstGlyph.BaseGlyphId : metric.GlyphId;
                    (advance, float center, float origin) = UprightMetrics(metric, baseGlyph, end - start, reduction, width);
                    if (place)
                    {
                        int first = output.Count;
                        foreach (var glyph in positions)
                            output.Add(glyph with { X = glyph.X - center, Y = pen + origin + glyph.Y });
                        if (next - i > 1)
                            stops = UprightCaretStops(output, first, start, end, next - i - 1, pen, pen + advance);
                    }
                    positions.Clear();
                    localCells.Clear();
                }
            }
            if (place)
            {
                float step = advance / (next - i);
                for (int j = i; j < next; j++)
                    cells.Add(new(boundaries[j], boundaries[j + 1], stops?[j - i] ?? pen + step * (j - i),
                        stops?[j + 1 - i] ?? (j + 1 == next ? pen + advance : pen + step * (j + 1 - i)), false));
            }
            i = next;
            pen += advance;
        }
        return new(pen, false, output?.ToArray() ?? [], 0, 0, cells?.ToArray(), pending);
    }

    private float[] UprightCaretStops(List<StbGlyphPosition> glyphs, int first, int start, int end, int count, float top, float bottom)
    {
        for (int i = first; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (glyph.Source != start || glyph.SourceEnd != end) continue;
            var metric = data.GetMetrics(glyph.GlyphIndex);
            int id = glyph.BaseGlyphId >= 0 ? glyph.BaseGlyphId : metric.GlyphId;
            float scale = metric.Scale / StbFontData.Resolution;
            // Outlines are positioned at their design origin, while vertical strikes are at their vertical origin.
            float origin = glyph.Y + (metric.Bitmap.VerticalPlacement ? metric.Face.VerticalOrigin(id) * scale : 0);
            var stops = metric.Face.VerticalCaretStops(id, count, origin, scale, metric.Pixels / StbFontData.Resolution, top, bottom);
            if (stops != null) return stops;
        }
        return null;
    }

    private VerticalUnit SidewaysUnit(string text, float reduction, TextFeatureSlice features)
    {
        var layout = Shape(text, 0, true, advanceReduction: reduction, ranges: features);
        return new(layout.Width, true, layout.Glyphs, 0, Ascent - LineHeight / 2, layout.Cells, layout.PendingContextStart);
    }
}
