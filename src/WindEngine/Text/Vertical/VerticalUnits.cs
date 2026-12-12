using System.Text;
using WindEngine.Fonts;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Shaping;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Vertical;

internal sealed record VerticalUnit(float Advance, bool Sideways, GlyphPosition[] Glyphs, float OriginY,
    TextCell[] Cells = null, int PendingContextStart = int.MaxValue);

internal sealed class UprightShape
{
    internal List<Segment> Segments = [];
    internal List<(int Start, GlyphEntry Metric)> Marks;
    internal bool HasVerticalAlternate, CrossesOrientation;
}

internal sealed class VerticalUnits(VerticalGlyphBuilder run, string text, int[] elements, float reduction, TextFeatureSlice features)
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
            int scalar = UnicodeScalar.DecodeRune(text.AsSpan(offset), out _).Value;
            orientations[i - first] = UnicodeTextData.DefaultIgnorable(scalar) && ClusterCaretRanges.IsIgnorableGrapheme(text.AsSpan(offset, elements[i + 1] - offset))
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
                advance = Font.TabAdvance(pen, run.Run.TabInterval - 4 * reduction);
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
            var segments = run.Run.Segments.ShapeSegments(display, 0, true, null, features.Window(start, display.Length), out var marks, out int context);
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
                        int scalar = UnicodeScalar.DecodeRune(text.AsSpan(elements[element]), out _).Value;
                        if ((elements[element] != glyphStart || scalar == glyph.Scalar) &&
                            run.Run.Faces[segment.Face].FindGlyph(scalar) != 0)
                            sideways[element - first] = false;
                    }
                }
            if (hasVerticalAlternate) SaveUprightShapes(first, begin, i, sideways, segments, marks, shapes ??= []);
        }
        return (sideways, shapes);
    }

    private void SaveUprightShapes(int first, int begin, int stop, bool[] sideways, List<Segment> segments,
        List<(int Start, GlyphEntry Metric)> marks, Dictionary<int, UprightShape> shapes)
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
