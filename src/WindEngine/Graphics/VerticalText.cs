namespace WindEngine;

public enum VerticalColumnOrder { RightToLeft, LeftToRight }
internal sealed record VerticalColumn(int Start, int End, float Left, TextHitMap Map,
    int HyphenAt = -1, bool Ellipsized = false);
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
    private sealed record VerticalUnit(float Advance, bool Sideways, StbGlyphPosition[] Glyphs, float OriginY,
        TextCell[] Cells = null, int PendingContextStart = int.MaxValue);

    private sealed class UprightShape
    {
        internal List<Segment> Segments = [];
        internal List<(int Start, int Metric)> Marks;
        internal bool HasVerticalAlternate, CrossesOrientation;
    }

    private sealed class VerticalUnits(StbFontRun run, string text, int[] elements, float reduction, TextFeatureSlice features)
    {
        private static readonly VerticalUnit Tab = new(0, false, [], 0);
        private readonly Dictionary<(string Text, TextFeatureSlice Features, bool Place), VerticalUnit> upright = [];

        private int[] Orientations(int first, int stop, int hyphenAt)
        {
            var orientations = new int[stop - first];
            for (int i = first; i < stop; i++)
            {
                int offset = elements[i];
                if (offset == hyphenAt || text[offset] == '\t') continue;
                int scalar = Font.DecodeRune(text.AsSpan(offset), out _).Value;
                orientations[i - first] = UnicodeTextData.DefaultIgnorable(scalar) && IsIgnorableGrapheme(text.AsSpan(offset, elements[i + 1] - offset))
                    ? -1 : UnicodeTextData.VerticalOrientation(scalar);
            }
            for (int i = 0; i < orientations.Length;)
            {
                if (orientations[i] >= 0) { i++; continue; }
                int begin = i++;
                while (i < orientations.Length && orientations[i] < 0) i++;
                int before = begin == 0 ? -1 : orientations[begin - 1];
                int after = i == orientations.Length ? -1 : orientations[i];
                // A hidden grapheme alone must not split an upright shaping span.
                // At a rotation boundary it stays with the sideways text, which resolves bidi.
                int orientation = before == 0 || after == 0 || (before < 0 && after < 0) ? 0 : 1;
                Array.Fill(orientations, orientation, begin, i - begin);
            }
            return orientations;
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
            => LayoutRange(first, stop, hyphenAt, out _, emit);

        private float LayoutRange(int first, int stop, int hyphenAt, out int pending, Action<VerticalUnit, float, int, int, float> emit = null)
        {
            var (sideways, shaped) = Classify(first, stop, hyphenAt, out pending);
            float pen = 0;
            for (int i = first; i < stop;)
            {
                int initial = i, start = elements[i++];
                VerticalUnit unit;
                float advance;
                if (text[start] == '\t')
                {
                    unit = Tab;
                    advance = Font.TabAdvance(pen, run.TabInterval - 4 * reduction);
                }
                else
                {
                    bool rotated = sideways[initial - first];
                    while (i < stop && text[elements[i]] != '\t' && sideways[i - first] == rotated) i++;
                    string display = TextLineBreaker.DisplaySlice(text, start, elements[i], hyphenAt);
                    var slice = features.Window(start, display.Length);
                    bool place = emit != null;
                    if (rotated) unit = run.SidewaysUnit(display, reduction, slice);
                    else if (shaped?.GetValueOrDefault(start) is { HasVerticalAlternate: true, CrossesOrientation: false } shape)
                        unit = run.UprightUnit(display, reduction, slice, place, shape.Segments, shape.Marks, int.MaxValue);
                    else unit = UprightAt(display, slice, place);
                    advance = unit.Advance;
                }
                if (i == stop && unit.PendingContextStart != int.MaxValue)
                    pending = Math.Min(pending, start + unit.PendingContextStart);
                emit?.Invoke(unit, pen, start, elements[i], advance);
                pen += advance;
            }
            return pen;
        }

        internal int PendingContextStart(int from, int to)
        {
            LayoutRange(Array.BinarySearch(elements, from), Array.BinarySearch(elements, to), -1, out int pending);
            return pending;
        }

        private (bool[] Sideways, Dictionary<int, UprightShape> Shapes) Classify(int first, int stop, int hyphenAt, out int pending)
        {
            pending = int.MaxValue;
            var orientations = Orientations(first, stop, hyphenAt);
            var sideways = new bool[stop - first];
            Dictionary<int, UprightShape> shapes = null;
            for (int i = first; i < stop;)
            {
                int orientation = orientations[i - first];
                if (orientation == 0)
                {
                    sideways[i++ - first] = true;
                    continue;
                }

                int begin = i;
                bool hasTransformed = false;
                do
                {
                    sideways[i++ - first] = orientation == 2;
                    hasTransformed |= orientation == 2;
                } while (i < stop && (orientation = orientations[i - first]) != 0);
                if (!hasTransformed) continue;

                // Resolve Tr inside the candidate upright span of this column.
                // The selected face, feature ranges and substitutions all precede rotation.
                int start = elements[begin], end = elements[i];
                string display = text[start..end];
                var segments = run.ShapeSegments(display, 0, true, null, features.Window(start, display.Length), out var marks, out int context);
                if (i == stop && context != int.MaxValue) pending = start + context;
                bool hasVerticalAlternate = false;
                foreach (var segment in segments)
                    foreach (var glyph in segment.Glyphs)
                    {
                        if (!glyph.HasVerticalAlternate) continue;
                        hasVerticalAlternate = true;
                        int glyphStart = start + glyph.Start;
                        int element = Array.BinarySearch(elements, begin, i - begin, glyphStart);
                        for (; element >= 0 && elements[element] < start + glyph.End; element++)
                        {
                            if (!sideways[element - first]) continue;
                            int scalar = Font.DecodeRune(text.AsSpan(elements[element]), out _).Value;
                            if ((elements[element] != glyphStart || scalar == glyph.Scalar) &&
                                run.faces[segment.Face].FindGlyph(scalar) != 0)
                                sideways[element - first] = false;
                        }
                    }
                if (hasVerticalAlternate) SaveUprightShapes(first, begin, i, sideways, segments, marks, shapes ??= []);
            }
            return (sideways, shapes);
        }

        private void SaveUprightShapes(int first, int begin, int stop, bool[] sideways, List<Segment> segments,
            List<(int Start, int Metric)> marks, Dictionary<int, UprightShape> shapes)
        {
            int start = elements[begin];
            if (!sideways.AsSpan(begin - first, stop - begin).Contains(true))
            {
                shapes.Add(start, new() { Segments = segments, Marks = marks, HasVerticalAlternate = true });
                return;
            }
            var owners = new (int Start, int End, UprightShape Shape)[elements[stop] - start];
            for (int i = begin; i < stop;)
            {
                int part = i++;
                if (sideways[part - first]) continue;
                while (i < stop && !sideways[i - first]) i++;
                var shape = new UprightShape();
                shapes.Add(elements[part], shape);
                int left = elements[part] - start, right = elements[i] - start;
                Array.Fill(owners, (left, right, shape), left, right - left);
            }

            foreach (var segment in segments)
            {
                var parts = new Dictionary<UprightShape, Segment>();
                foreach (var glyph in segment.Glyphs)
                {
                    var range = segment.Reordered?.GetValueOrDefault(glyph.Syllable, (glyph.Start, glyph.End)) ?? (glyph.Start, glyph.End);
                    var (left, right, shape) = owners[range.Start];
                    if (shape == null || range.End > right)
                    {
                        // An ordinary ligature can straddle the rotation boundary.
                        // Let the affected upright runs shape independently.
                        for (int offset = range.Start; offset < range.End; offset++)
                            if (owners[offset].Shape is { } crossed) crossed.CrossesOrientation = true;
                        continue;
                    }
                    if (!parts.TryGetValue(shape, out var part))
                    {
                        part = new(segment.Level, segment.Face, segment.Script, []);
                        parts.Add(shape, part);
                        shape.Segments.Add(part);
                    }
                    if (segment.Reordered?.ContainsKey(glyph.Syllable) == true)
                        (part.Reordered ??= [])[glyph.Syllable] = (range.Start - left, range.End - left);
                    shape.HasVerticalAlternate |= glyph.HasVerticalAlternate;
                    glyph.Start -= left;
                    glyph.End -= left;
                    if (glyph.PendingContextStart != int.MaxValue) glyph.PendingContextStart -= left;
                    part.Glyphs.Add(glyph);
                }
            }
            if (marks == null) return;
            foreach (var (offset, metric) in marks)
            {
                var (left, _, shape) = owners[offset];
                if (shape != null) (shape.Marks ??= []).Add((offset - left, metric));
            }
        }
    }

    private readonly record struct VerticalLayoutKey(string Text, float Height, int ColumnSpacing, int MaxColumns,
        VerticalColumnOrder Order, TextTrimming Trimming, float Reduction, DictionaryLineBreaks Breaks);
    private readonly Dictionary<VerticalLayoutKey, VerticalGlyphLayout> verticalLayouts = [];

    internal VerticalGlyphLayout Vertical(string text, float maxHeight, int columnSpacing, int maxColumns,
        VerticalColumnOrder order, TextTrimming trimming, bool cache, float reduction = 0, DictionaryLineBreaks dictionaryBreaks = null, TextFeatureSlice features = default)
    {
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            if (text.Length == 0 || maxColumns <= 0) return new([], 0, 0, [], ColumnWidth);
            var key = new VerticalLayoutKey(text, maxHeight, columnSpacing, maxColumns, order, trimming, reduction, dictionaryBreaks);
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
                        lines[col] = new(range.Start, range.Start, center - ColumnWidth / 2, new([]));
                        continue;
                    }
                    hyphenAt = -1;
                    displayStart = displayFirst = 0;
                    displayedUnits = WithEllipsis(this, elements[stop], out display, out displayStop);

                    bool Fits(int i)
                    {
                        var candidate = WithEllipsis(measureRun, elements[i], out _, out int end);
                        return candidate.LayoutRange(0, end, -1) <= maxHeight;
                    }
                }
                var cells = new List<TextCell>();
                List<TextCell> invisible = null;
                int visibleLength = elements[stop] - range.Start;
                float used = displayedUnits.LayoutRange(displayFirst, displayStop, hyphenAt, Emit);
                var marker = trim ? null : range.BreakMarker(text, used, ColumnWidth);
                lines[col] = new(range.Start, elements[stop], center - ColumnWidth / 2,
                    new(cells, controls: invisible, lineBreak: marker), hyphenAt, trim);
                height = Math.Max(height, used);

                VerticalUnits WithEllipsis(StbFontRun run, int end, out string value, out int unitEnd)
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
            var layout = new VerticalGlyphLayout(output.ToArray(), count == 0 ? 0 : ColumnWidth + (count - 1) * (ColumnWidth + columnSpacing), height, lines, ColumnWidth);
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
        lock (data.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!IsValid, this);
            var glyphs = new List<StbGlyphPosition>();
            foreach (var column in body.Lines)
            {
                float center = column.Left + body.ColumnWidth / 2;
                if (column.Start < column.End || column.Ellipsized)
                {
                    int length = column.End - column.Start;
                    string display = column.Ellipsized ? string.Concat(text.AsSpan(column.Start, length), "…")
                        : TextLineBreaker.DisplaySlice(text, column.Start, column.End, column.HyphenAt);
                    int[] elements = [.. UnicodeBreaks.Starts(display), display.Length];
                    var units = new VerticalUnits(this, display, elements, reduction, features.Window(column.Start, length));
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

    private static StbGlyphPosition PlaceVerticalGlyph(VerticalUnit unit, StbGlyphPosition glyph, float center, float top) =>
        unit.Sideways
            ? glyph with { X = center - unit.OriginY - glyph.Y, Y = top + glyph.X, Clockwise = true }
            : glyph with { X = center + glyph.X, Y = top + glyph.Y };

    private VerticalUnit UprightUnit(string text, float reduction, TextFeatureSlice ranges, bool place)
    {
        var segments = ShapeSegments(text, 0, true, null, ranges, out var marks, out int pending);
        return UprightUnit(text, reduction, ranges, place, segments, marks, pending);
    }

    private VerticalUnit UprightUnit(string text, float reduction, TextFeatureSlice ranges, bool place,
        List<Segment> segments, List<(int Start, int Metric)> marks, int pending)
    {
        bool hasTextSelector = text.Contains('\ufe0e');
        foreach (var segment in segments)
        {
            if (segment.Glyphs.Count == 0) continue;
            var face = faces[segment.Face];
            string script = ResolveScript(face, segment.Script, null);
            float pixels = Pixels * GetSourceScale(segment.Face);
            var classes = GlyphClasses(face.Tables);
            bool kerned = ApplyGlyphPositioning(segment, script, pixels, text, 0, hasTextSelector, ranges, vertical: true,
                offsetUseMark: false, classes);
            if (!kerned) ApplyLegacyVerticalKerning(segment, face, classes, ranges);
            if (ReferenceEquals(segment, segments[^1]))
                foreach (var glyph in segment.Glyphs) pending = Math.Min(pending, glyph.PendingContextStart);
        }

        // Keep the caret span for ligatures and reordered syllables. GPOS runs
        // over the full face/script segment before glyphs are assigned to cells.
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

        var groups = new List<(Segment Segment, ShapedGlyph Glyph)>[text.Length];
        foreach (var segment in segments)
            foreach (var glyph in segment.Glyphs)
                (groups[groupStarts[glyph.Start]] ??= []).Add((segment, glyph));

        var origins = place ? new Dictionary<ShapedGlyph, (float X, float Y)>() : null;
        var spans = place ? new List<(int First, int Next, float Top, float Advance)>(boundaries.Length - 1) : null;
        float pen = 0;
        for (int i = 0; i + 1 < boundaries.Length;)
        {
            int start = boundaries[i], next = i + 1;
            while (boundaries[next] < text.Length && groupStarts[boundaries[next]] == start) next++;
            float advance = 0;
            if (groups[start] is { } group)
            {
                var (baseSegment, baseGlyph) = group[0];
                var face = faces[baseSegment.Face];
                float scale = Scale(baseSegment);
                float natural = Advance(baseSegment, baseGlyph, scale);
                float width = 0, down = 0, cursiveAdvance = 0;
                Segment previous = null;
                foreach (var (segment, glyph) in group)
                {
                    float glyphScale = Scale(segment);
                    if (glyph.HasVerticalCursive)
                    {
                        if (place)
                        {
                            float x = -glyph.VerticalOriginX * glyphScale;
                            float y = OriginY(faces[segment.Face], glyph) * glyphScale;
                            origins[glyph] = (x, pen + down + cursiveAdvance + y);
                        }
                        cursiveAdvance += glyph.VerticalCursiveAdvance is float adjusted ? adjusted * glyphScale :
                            (glyph == baseGlyph ? natural : Advance(segment, glyph, glyphScale));
                    }
                    if (place)
                    {
                        if (previous != null && previous != segment) width += Spacing;
                        if (!glyph.HasVerticalCursive) origins[glyph] = (width, down);
                        width += glyph.Advance * glyphScale;
                        previous = segment;
                    }
                    down += glyph.VerticalAdjustment * glyphScale;
                }
                int trackedLength = boundaries[next] - start;
                if (reduction != 0 && next > i + 1)
                    trackedLength = new ClusterCaretRanges(text, boundaries.AsSpan(i, next - i), boundaries[next]).VisibleLength;
                advance = Math.Max(0, (baseGlyph.HasVerticalCursive ? 0 : natural) + down + cursiveAdvance - reduction * trackedLength);
                if (place)
                {
                    float center = baseGlyph.UsesVerticalBitmap ? baseGlyph.VerticalOriginX * scale : width / 2;
                    float originY = OriginY(face, baseGlyph) * scale;
                    foreach (var (_, glyph) in group)
                        if (!glyph.HasVerticalCursive)
                        {
                            var origin = origins[glyph];
                            origins[glyph] = (origin.X - center, origin.Y + pen + originY);
                        }
                }
            }
            spans?.Add((i, next, pen, advance));
            i = next;
            pen += advance;
        }
        if (!place) return new(pen, false, [], 0, PendingContextStart: pending);

        var groupMarks = marks?.ToLookup(mark => groupStarts[mark.Start]);
        var output = new List<StbGlyphPosition>();
        var cells = new List<TextCell>(boundaries.Length - 1);
        foreach (var (i, next, top, advance) in spans)
        {
            int start = boundaries[i];
            int firstGlyph = output.Count;
            if (groups[start] is { } group)
            {
                foreach (var (segment, glyph) in group)
                {
                    var face = faces[segment.Face];
                    float pixels = Pixels * GetSourceScale(segment.Face);
                    float scale = Scale(segment);
                    var root = glyph;
                    float y = glyph.Y;
                    while (root.AttachedTo != null)
                    {
                        root = root.AttachedTo;
                        y += root.Y;
                    }
                    var origin = origins[root];
                    // GPOS anchors are relative to the design origin. Strike pixels
                    // selected for vertical writing use their own top and left bearings.
                    if (glyph.UsesVerticalBitmap)
                        origin = (origin.X + glyph.VerticalOriginX * scale, origin.Y - OriginY(face, glyph) * scale);
                    AppendPositionedGlyph(output, face, glyph, pixels,
                        origin.X + (glyph.X + glyph.VerticalCursiveOffset) * scale, origin.Y - y * scale,
                        PresentationFor(glyph, text, 0, hasTextSelector), vertical: true,
                        attachmentSource: groupStarts[root.Start] == start ? -1 : groupStarts[root.Start]);
                }
                if (groupMarks != null)
                {
                    var (segment, baseGlyph) = group[0];
                    float scale = Scale(segment);
                    float y = origins[baseGlyph].Y - baseGlyph.Y * scale;
                    if (baseGlyph.UsesVerticalBitmap) y -= OriginY(faces[segment.Face], baseGlyph) * scale;
                    foreach (var (source, index) in groupMarks[start])
                    {
                        var metric = data.GetMetrics(index);
                        float inkCenter = (metric.X + metric.Width / 2f) / StbFontData.Resolution;
                        output.Add(new(index, (baseGlyph.X + baseGlyph.VerticalCursiveOffset) * scale - inkCenter,
                            y, Source: source, SourceEnd: boundaries[next]));
                    }
                }
            }
            var carets = new ClusterCaretRanges(text, boundaries.AsSpan(i, next - i), boundaries[next]);
            float bottom = top + advance;
            float[] stops = carets.VisibleCount > 1
                ? UprightCaretStops(output, firstGlyph, start, boundaries[next], carets.VisibleCount - 1, top, bottom) : null;
            carets.Append(cells, 0, top, bottom, rtl: false, stops);
        }
        return new(pen, false, output.ToArray(), 0, cells.ToArray(), pending);

        static float OriginY(StbFontFace face, ShapedGlyph glyph) =>
            glyph.BitmapVerticalOrigin?.Y ?? face.VerticalOrigin(glyph.Id);

        float Advance(Segment segment, ShapedGlyph glyph, float scale)
        {
            var face = faces[segment.Face];
            if (glyph.Advance == 0 && (glyph.AttachedTo != null || GlyphClasses(face.Tables).Class(glyph.Id) == 3))
                return 0;
            return glyph.BitmapVerticalAdvance ?? face.Tables.Advance(glyph.Id, true) * scale;
        }

        float Scale(Segment segment) =>
            (Pixels * GetSourceScale(segment.Face) / faces[segment.Face].Tables["head"].U16(18)) / StbFontData.Resolution;
    }

    private void ApplyLegacyVerticalKerning(Segment segment, StbFontFace face, FontTable classes, TextFeatureSlice ranges)
    {
        int enabled = Features?.Number("vkrn") ?? 1;
        if (face.Tables["kern"].Empty || enabled == 0 && !ranges.Includes("vkrn")) return;
        ShapedGlyph previous = null;
        foreach (var glyph in segment.Glyphs)
        {
            if (classes.Class(glyph.Id) == 3) continue;
            if (ranges.Value("vkrn", glyph.Start, enabled) == 0)
            {
                previous = null;
                continue;
            }
            // Positive values separate the glyphs. The preceding cell owns the
            // changed advance so the next glyph and its caret start together.
            if (previous != null) previous.VerticalAdjustment += face.GetLegacyKerning(previous.Id, glyph.Id, vertical: true);
            previous = glyph;
        }
        if (previous != null) previous.PendingContextStart = Math.Min(previous.PendingContextStart, previous.Start);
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
            float origin = glyph.Y + (metric.Bitmap.VerticalPlacement
                ? (metric.BitmapVerticalOrigin?.Y ?? metric.Face.VerticalOrigin(id)) * scale : 0);
            var stops = metric.Face.CaretStops(id, count, origin, scale, metric.Pixels / StbFontData.Resolution, top, bottom, vertical: true);
            if (stops != null) return stops;
        }
        return null;
    }

    private VerticalUnit SidewaysUnit(string text, float reduction, TextFeatureSlice features)
    {
        var layout = Shape(text, 0, true, advanceReduction: reduction, ranges: features);
        return new(layout.Width, true, layout.Glyphs, Ascent - LineHeight / 2, layout.Cells, layout.PendingContextStart);
    }
}
