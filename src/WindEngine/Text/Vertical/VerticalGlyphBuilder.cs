using System.Text;
using WindEngine.Fonts;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Shaping;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Shaping.Scripts;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Vertical;

internal sealed class VerticalGlyphBuilder(ShapingRun context)
{
    internal ShapingRun Run => context;

    internal VerticalUnit UprightUnit(string text, float reduction, TextFeatureSlice ranges, bool place)
    {
        var segments = context.Segments.ShapeSegments(text, 0, true, null, ranges, out var marks, out int pending);
        return UprightUnit(text, reduction, ranges, place, segments, marks, pending);
    }

    internal VerticalUnit UprightUnit(string text, float reduction, TextFeatureSlice ranges, bool place,
        List<Segment> segments, List<(int Start, GlyphEntry Metric)> marks, int pending)
    {
        bool hasTextSelector = text.Contains('\ufe0e');
        foreach (var segment in segments)
        {
            if (segment.Glyphs.Count == 0) continue;
            var face = context.Faces[segment.Face];
            string script = ScriptShaper.ResolveScript(face, segment.Script, null);
            float pixels = context.Pixels * context.GetSourceScale(segment.Face);
            var classes = GlyphPositioner.GlyphClasses(face.Tables);
            bool kerned = context.Positioner.ApplyGlyphPositioning(segment, script, pixels, text, 0, hasTextSelector, ranges, vertical: true,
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
                var face = context.Faces[baseSegment.Face];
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
                            float y = OriginY(context.Faces[segment.Face], glyph) * glyphScale;
                            origins[glyph] = (x, pen + down + cursiveAdvance + y);
                        }
                        cursiveAdvance += glyph.VerticalCursiveAdvance is float adjusted ? adjusted * glyphScale :
                            (glyph == baseGlyph ? natural : Advance(segment, glyph, glyphScale));
                    }
                    if (place)
                    {
                        if (previous != null && previous != segment) width += context.Spacing;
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
        var output = new List<GlyphPosition>();
        var cells = new List<TextCell>(boundaries.Length - 1);
        foreach (var (i, next, top, advance) in spans)
        {
            int start = boundaries[i];
            int firstGlyph = output.Count;
            if (groups[start] is { } group)
            {
                foreach (var (segment, glyph) in group)
                {
                    var face = context.Faces[segment.Face];
                    float pixels = context.Pixels * context.GetSourceScale(segment.Face);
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
                    context.Positioner.AppendPositionedGlyph(output, face, glyph, pixels,
                        origin.X + (glyph.X + glyph.VerticalCursiveOffset) * scale, origin.Y - y * scale,
                        GlyphPositioner.PresentationFor(glyph, text, 0, hasTextSelector), vertical: true,
                        attachmentSource: groupStarts[root.Start] == start ? -1 : groupStarts[root.Start]);
                }
                if (groupMarks != null)
                {
                    var (segment, baseGlyph) = group[0];
                    float scale = Scale(segment);
                    float y = origins[baseGlyph].Y - baseGlyph.Y * scale;
                    if (baseGlyph.UsesVerticalBitmap) y -= OriginY(context.Faces[segment.Face], baseGlyph) * scale;
                    foreach (var (source, index) in groupMarks[start])
                    {
                        var metric = index.Metrics;
                        float inkCenter = (metric.X + metric.Width / 2f) / FontCache.Resolution;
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

        static float OriginY(FontFace face, ShapedGlyph glyph) =>
            glyph.BitmapVerticalOrigin?.Y ?? face.VerticalOrigin(glyph.Id);

        float Advance(Segment segment, ShapedGlyph glyph, float scale)
        {
            var face = context.Faces[segment.Face];
            if (glyph.Advance == 0 && (glyph.AttachedTo != null || GlyphPositioner.GlyphClasses(face.Tables).Class(glyph.Id) == 3))
                return 0;
            return glyph.BitmapVerticalAdvance ?? face.Tables.Advance(glyph.Id, true) * scale;
        }

        float Scale(Segment segment) =>
            (context.Pixels * context.GetSourceScale(segment.Face) / context.Faces[segment.Face].Tables["head"].U16(18)) / FontCache.Resolution;
    }

    private void ApplyLegacyVerticalKerning(Segment segment, FontFace face, FontTable classes, TextFeatureSlice ranges)
    {
        int enabled = context.Features?.Number("vkrn") ?? 1;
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

    private float[] UprightCaretStops(List<GlyphPosition> glyphs, int first, int start, int end, int count, float top, float bottom)
    {
        for (int i = first; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (glyph.Source != start || glyph.SourceEnd != end) continue;
            var metric = glyph.Entry.Metrics;
            int id = glyph.BaseGlyphId >= 0 ? glyph.BaseGlyphId : metric.GlyphId;
            float scale = metric.Scale / FontCache.Resolution;
            // Outlines are positioned at their design origin, while vertical strikes are at their vertical origin.
            float origin = glyph.Y + (metric.Bitmap.VerticalPlacement
                ? (metric.BitmapVerticalOrigin?.Y ?? metric.Face.VerticalOrigin(id)) * scale : 0);
            var stops = metric.Face.CaretStops(id, count, origin, scale, metric.Pixels / FontCache.Resolution, top, bottom, vertical: true);
            if (stops != null) return stops;
        }
        return null;
    }

    internal VerticalUnit SidewaysUnit(string text, float reduction, TextFeatureSlice features)
    {
        var layout = context.Shape(text, 0, true, advanceReduction: reduction, ranges: features);
        return new(layout.Width, true, layout.Glyphs, context.Ascent - context.LineHeight / 2, layout.Cells, layout.PendingContextStart);
    }
}
