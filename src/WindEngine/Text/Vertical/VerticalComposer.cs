using WindEngine.Text.HitTesting;
using System.Text;
using WindEngine.Text.Bidi;
using WindEngine.Text.Layout;
using WindEngine.Text.Shaping;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Vertical;

internal sealed class VerticalComposer(ShapingRun run)
{
    private readonly ShapingRun context = run;
    private readonly VerticalGlyphBuilder builder = new(run);

    private readonly record struct VerticalLayoutKey(string Text, float Height, int ColumnSpacing, int MaxColumns,
        VerticalColumnOrder Order, TextTrimming Trimming, float Reduction, DictionaryLineBreaks Breaks);
    private readonly Dictionary<VerticalLayoutKey, VerticalGlyphLayout> verticalLayouts = [];

    internal VerticalGlyphLayout Vertical(string text, float maxHeight, int columnSpacing, int maxColumns,
        VerticalColumnOrder order, TextTrimming trimming, bool cache, float reduction = 0, DictionaryLineBreaks dictionaryBreaks = null, TextFeatureSlice features = default)
    {
        lock (context.Cache.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!context.IsValid, this);
            if (text.Length == 0 || maxColumns <= 0) return new([], 0, 0, [], context.ColumnWidth);
            dictionaryBreaks ??= DictionaryLineBreaks.Standalone;
            var key = new VerticalLayoutKey(text, maxHeight, columnSpacing, maxColumns, order, trimming, reduction, dictionaryBreaks);
            cache &= features.Empty && text.Length <= 4096;
            if (cache && verticalLayouts.TryGetValue(key, out var cached)) return cached;
            int[] elements = [.. UnicodeBreaks.Starts(text), text.Length];
            var units = new VerticalUnits(builder, text, elements, reduction, features);
            var measureRun = features.Empty && float.IsFinite(maxHeight) ? context.ForMeasurement(vertical: true).Columns : this;
            var probes = measureRun == this ? units : new VerticalUnits(measureRun.builder, text, elements, reduction, features);
            float Measure(int start, int end, int hyphenAt) =>
                probes.LayoutRange(Array.BinarySearch(elements, start), Array.BinarySearch(elements, end), hyphenAt);
            var columns = TextLineBreaker.Lines(text, maxHeight, Measure, dictionaryBreaks, graphemeBoundaries: elements,
                pendingContextStart: probes.PendingContextStart).Take(maxColumns).ToList();
            int count = columns.Count;
            var lines = new VerticalColumn[count];
            var output = new List<GlyphPosition>();
            float height = 0;
            for (int col = 0; col < count; col++)
            {
                var range = columns[col];
                float center = context.ColumnWidth / 2 + (order == VerticalColumnOrder.LeftToRight ? col : count - col - 1) * (context.ColumnWidth + columnSpacing);
                int first = Array.BinarySearch(elements, range.Start), stop = Array.BinarySearch(elements, range.End);
                int hyphenAt = range.HyphenAt;
                bool trim = trimming == TextTrimming.Ellipsis && (col + 1 == maxColumns && TextLineBreaker.HasMore(text, range) ||
                    probes.LayoutRange(first, stop, hyphenAt) > maxHeight);
                string display = text;
                int displayStart = range.Start, displayFirst = first, displayStop = stop;
                var displayedUnits = units;
                if (trim)
                {
                    // The last visible column can retain more of its paragraph when the suffix changes a glyph's advance.
                    int last = stop;
                    if (col + 1 == maxColumns)
                        while (last + 1 < elements.Length && !TextLineBreaker.IsHardBreak(text[elements[last]])) last++;
                    bool emptyFits = Fits(first);
                    stop = TextLineBreaker.FitBoundaries(text, first, last, i => elements[i], Fits,
                        pendingContextStart: probes.PendingContextStart);
                    if (stop == first && !emptyFits)
                    {
                        lines[col] = new(range.Start, range.Start, center - context.ColumnWidth / 2, new([]));
                        continue;
                    }
                    hyphenAt = -1;
                    displayStart = displayFirst = 0;
                    displayedUnits = WithEllipsis(builder, elements[stop], out display, out displayStop);

                    bool Fits(int i)
                    {
                        var candidate = WithEllipsis(measureRun.builder, elements[i], out _, out int end);
                        return candidate.LayoutRange(0, end, -1) <= maxHeight;
                    }
                }
                var cells = new List<TextCell>();
                List<TextCell> invisible = null;
                int visibleLength = elements[stop] - range.Start;
                float used = displayedUnits.LayoutRange(displayFirst, displayStop, hyphenAt, Emit);
                var marker = trim ? null : range.BreakMarker(text, used, context.ColumnWidth);
                lines[col] = new(range.Start, elements[stop], center - context.ColumnWidth / 2,
                    new(cells, controls: invisible, lineBreak: marker), hyphenAt, trim);
                height = Math.Max(height, used);

                VerticalUnits WithEllipsis(VerticalGlyphBuilder run, int end, out string value, out int unitEnd)
                {
                    int length = end - range.Start;
                    value = string.Concat(text.AsSpan(range.Start, length), "…");
                    int[] boundaries = [.. UnicodeBreaks.Starts(value), value.Length];
                    unitEnd = boundaries.Length - 1;
                    return new(run, value, boundaries, reduction, features.Window(range.Start, length));
                }

                void Emit(VerticalUnit unit, float pen, int start, int end, float advance)
                {
                    int offset = start - displayStart;
                    if (unit.Cells != null && start < end)
                    {
                        foreach (var cell in unit.Cells) cells.Add(PlaceCell(cell));
                        var source = display.AsSpan(start, end - start);
                        bool rtl = unit.Sideways && unit.Cells.Length != 0 && unit.Cells[0].RightToLeft;
                        var hidden = TextHitMap.FindInvisibleCells(source, unit.Cells, rtl);
                        if (hidden != null && unit.Sideways) hidden = SidewaysInvisibleCells(source, unit.Cells, hidden);
                        if (hidden != null)
                            foreach (var cell in hidden)
                                if (offset + cell.Start < visibleLength) (invisible ??= []).Add(PlaceCell(cell));
                    }
                    else cells.Add(new(Math.Min(offset, visibleLength), Math.Min(end - displayStart, visibleLength), pen, pen + advance, false));
                    foreach (var glyph in unit.Glyphs)
                        output.Add(PlaceVerticalGlyph(unit, glyph, center, pen));

                    TextCell PlaceCell(TextCell cell) => cell with { Start = Math.Min(offset + cell.Start, visibleLength),
                        End = Math.Min(offset + cell.End, visibleLength),
                        Left = pen + cell.Left, Right = pen + cell.Right };
                }
            }
            var layout = new VerticalGlyphLayout(output.ToArray(), count == 0 ? 0 : context.ColumnWidth + (count - 1) * (context.ColumnWidth + columnSpacing), height, lines, context.ColumnWidth);
            if (cache)
            {
                if (verticalLayouts.Count >= 128) verticalLayouts.Clear();
                verticalLayouts[key] = layout;
            }
            return layout;
        }
    }

    private static List<TextCell> SidewaysInvisibleCells(ReadOnlySpan<char> source, TextCell[] cells, List<TextCell> fallback)
    {
        var bidi = new BidiText(source.ToString());
        if (!bidi.HasResolvedLevels) return fallback;
        List<TextCell> result = null;
        float edge = 0;
        foreach (var run in bidi.Line(0, source.Length))
        {
            var local = cells.Where(cell => cell.Start >= run.Start && cell.End <= run.End)
                .Select(cell => cell with { Start = cell.Start - run.Start, End = cell.End - run.Start }).ToArray();
            var hidden = TextHitMap.FindInvisibleCells(source[run.Start..run.End], local, run.RightToLeft == true, edge);
            if (hidden != null)
                foreach (var cell in hidden)
                    (result ??= []).Add(cell with { Start = cell.Start + run.Start, End = cell.End + run.Start });
            if (local.Length != 0) edge = local.Max(cell => cell.Right);
        }
        return result;
    }

    internal VerticalGlyphLayout AlignVerticalLayer(string text, VerticalGlyphLayout body, float reduction, TextFeatureSlice features = default)
    {
        lock (context.Cache.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!context.IsValid, this);
            var glyphs = new List<GlyphPosition>();
            foreach (var column in body.Lines)
            {
                float center = column.Left + body.ColumnWidth / 2;
                if (column.Start < column.End || column.Ellipsized)
                {
                    int length = column.End - column.Start;
                    string display = column.Ellipsized ? string.Concat(text.AsSpan(column.Start, length), "…")
                        : TextLineBreaker.DisplaySlice(text, column.Start, column.End, column.HyphenAt);
                    int[] elements = [.. UnicodeBreaks.Starts(display), display.Length];
                    var units = new VerticalUnits(builder, display, elements, reduction, features.Window(column.Start, length));
                    var bodyCenters = new Dictionary<int, float>(column.Map.Cells.Count);
                    foreach (var cell in column.Map.Cells)
                        if (cell.Start < cell.End || column.Ellipsized) bodyCenters.TryAdd(cell.Start, (cell.Left + cell.Right) / 2);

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
                            int source = glyph.AttachmentSource >= 0 ? glyph.AttachmentSource : glyph.Source;
                            float top = BodyCenter(start + source) - localCenters.GetValueOrDefault(source, advance / 2);
                            glyphs.Add(PlaceVerticalGlyph(unit, glyph, center, top));
                        }
                    });

                    float BodyCenter(int start) => bodyCenters.TryGetValue(start, out float value) ? value : column.Map.CaretX(start);
                }

            }
            return body with { Glyphs = glyphs.ToArray() };
        }
    }

    private static GlyphPosition PlaceVerticalGlyph(VerticalUnit unit, GlyphPosition glyph, float center, float top) =>
        unit.Sideways
            ? glyph with { X = center - unit.OriginY - glyph.Y, Y = top + glyph.X, Clockwise = true }
            : glyph with { X = center + glyph.X, Y = top + glyph.Y };
}
