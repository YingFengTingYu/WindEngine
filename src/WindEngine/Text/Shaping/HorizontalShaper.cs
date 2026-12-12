using WindEngine.Fonts;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text.Bidi;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Shaping.OpenType;
using WindEngine.Text.Shaping.Scripts;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping;

internal sealed class HorizontalShaper(ShapingRun context)
{
    private readonly Dictionary<(string Text, int LineSpacing, bool? Direction, float Reduction), ShapedLine> layouts = new(32);

    internal ShapedLine Shape(string text, int lineSpacing, bool cache, bool? rightToLeft = null, float advanceReduction = 0, TextFeatureSlice ranges = default)
    {
        lock (context.Cache.SyncRoot)
        {
            ObjectDisposedException.ThrowIf(!context.IsValid, this);
            cache &= ranges.Empty && text.Length <= 4096;
            var key = (text, lineSpacing, rightToLeft, advanceReduction);
            if (cache && layouts.TryGetValue(key, out var existing)) return existing;
            var output = new List<GlyphPosition>();
            var cells = new List<TextCell>();
            float width = 0, y = 0;
            int pendingContextStart = int.MaxValue;
            for (int start = 0; start < text.Length;)
            {
                int end = start;
                while (end < text.Length && !TextLineBreaker.IsHardBreak(text[end])) end++;
                if (end > start) width = Math.Max(width, ShapeLine(text[start..end], start, y, output, cells,
                    out pendingContextStart, rightToLeft: rightToLeft, advanceReduction: advanceReduction, ranges: ranges));
                if (end == text.Length) break;
                pendingContextStart = int.MaxValue;
                start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
                y += context.LineHeight + lineSpacing;
            }
            var result = new ShapedLine(output.ToArray(), output.Count, width, cells.ToArray(), pendingContextStart);
            if (cache)
            {
                if (layouts.Count >= 512) layouts.Clear();
                layouts[key] = result;
            }
            return result;
        }
    }

    private float ShapeLine(string line, int offset, float y, List<GlyphPosition> output, List<TextCell> cells,
        out int pendingContextStart, bool? rightToLeft = null, float advanceReduction = 0, TextFeatureSlice ranges = default)
    {
        pendingContextStart = int.MaxValue;
        if (line.Contains('\t'))
        {
            float x = 0;
            var runs = new BidiText(line, rightToLeft).Line(0, line.Length);
            for (int i = 0; i < runs.Length; i++)
            {
                var run = runs[i];
                if (i > 0) x += context.Spacing;
                if (line[run.Start] == '\t')
                {
                    float end = x + Font.TabAdvance(x, context.TabInterval - 4 * advanceReduction);
                    cells.Add(new(offset + run.Start, offset + run.End, x, end, run.RightToLeft == true));
                    x = end;
                    continue;
                }
                int firstGlyph = output.Count, firstCell = cells.Count;
                float width = ShapeLine(line[run.Start..run.End], offset + run.Start, y, output, cells,
                    out int runPending, run.RightToLeft, advanceReduction, ranges);
                if (run.End == line.Length) pendingContextStart = runPending;
                for (int g = firstGlyph; g < output.Count; g++) output[g] = output[g] with { X = output[g].X + x };
                for (int c = firstCell; c < cells.Count; c++) cells[c] = cells[c] with { Left = cells[c].Left + x, Right = cells[c].Right + x };
                x += width;
            }
            return x;
        }
        var segments = context.Segments.ShapeSegments(line, offset, false, rightToLeft, ranges, out var fallbackMarks, out pendingContextStart);
        return PositionLine(line, offset, y, output, cells, segments, fallbackMarks, advanceReduction, ranges, ref pendingContextStart);
    }

    private float PositionLine(string line, int offset, float y, List<GlyphPosition> output, List<TextCell> cells,
        List<Segment> segments, List<(int Start, GlyphEntry Metric)> fallbackMarks, float advanceReduction, TextFeatureSlice ranges,
        ref int pendingContextStart)
    {
        int lineCellStart = cells.Count;
        bool hasTextSelector = line.Contains('\ufe0e');
        int[] order = Enumerable.Range(0, segments.Count).ToArray();
        BidiParagraph.Reorder(order, segments.Select(s => s.Level).ToArray());
        float pen = 0;
        bool hasPrevious = false;
        foreach (int index in order)
        {
            var segment = segments[index];
            var face = context.Faces[segment.Face];
            var glyphs = segment.Glyphs;
            var tables = face.Tables;
            bool rtl = (segment.Level & 1) != 0;
            string script = ScriptShaper.ResolveScript(face, segment.Script, rtl);
            var reordered = segment.Reordered;
            if (glyphs.Count == 0) continue;
            var classes = GlyphPositioner.GlyphClasses(tables);
            float pixels = context.Pixels * context.GetSourceScale(segment.Face);
            bool kerned = context.Positioner.ApplyGlyphPositioning(segment, script, pixels, line, offset, hasTextSelector, ranges, vertical: false,
                offsetUseMark: !rtl, classes);
            if (index == segments.Count - 1)
                foreach (var glyph in glyphs) pendingContextStart = Math.Min(pendingContextStart, glyph.PendingContextStart);
            bool legacyKerning = !kerned && !tables["kern"].Empty && (context.Features?.Value("kern") != false || ranges.Includes("kern"));
            float scale = pixels / (tables["head"].U16(18) * FontCache.Resolution);
            if (rtl) glyphs.Reverse();
            if (hasPrevious) pen += context.Spacing;
            hasPrevious = true;
            var origins = new Dictionary<ShapedGlyph, float>(glyphs.Count);
            var ligatures = new Dictionary<(int, int), ShapedGlyph>();
            var extents = new Dictionary<(int Start, int End), (float Left, float Right)>();
            ShapedGlyph previous = null;
            int previousCell = -1;
            foreach (var glyph in glyphs)
            {
                if (legacyKerning && previous != null && (ranges.Empty ||
                    ranges.Value("kern", previous.Start, context.Features?.Number("kern") ?? 1) > 0 && ranges.Value("kern", glyph.Start, context.Features?.Number("kern") ?? 1) > 0))
                    pen += face.GetLegacyKerning(previous.Id, glyph.Id) * scale;
                // A pre-base vowel can cross an editing boundary. All glyphs in that
                // reordered syllable share a visual extent while keeping their source
                // offsets for feature ranges and positioning.
                var key = reordered?.GetValueOrDefault(glyph.Syllable, (glyph.Start, glyph.End)) ?? (glyph.Start, glyph.End);
                if (previous != null && previousCell != key.Start) pen += context.Spacing;
                previousCell = key.Start;
                origins[glyph] = pen;
                float right = pen + glyph.Advance * scale;
                if (classes.Class(glyph.Id) == 2 || !ligatures.ContainsKey(key)) ligatures[key] = glyph;
                // A negative adjustment inside a cell can move its final caret
                // back from the farthest intermediate glyph origin.
                extents[key] = extents.TryGetValue(key, out var extent)
                    ? (extent.Left, Math.Max(extent.Left, right)) : (pen, Math.Max(pen, right));
                pen = right;
                previous = glyph;
            }
            int segmentCellStart = cells.Count;
            bool hasLigatureCells = false;
            foreach (var (range, extent) in extents)
            {
                string source = line[(range.Start - offset)..(range.End - offset)];
                int[] starts = UnicodeBreaks.Starts(source);
                hasLigatureCells |= starts.Length > 1;
                var ligature = ligatures[range];
                var carets = new ClusterCaretRanges(source, starts, source.Length);
                float[] stops = carets.VisibleCount > 1 ? face.CaretStops(ligature.Id, carets.VisibleCount - 1, origins[ligature] + ligature.X * scale,
                    scale, pixels / FontCache.Resolution, extent.Left, extent.Right) : null;
                carets.Append(cells, range.Start, extent.Left, extent.Right, rtl, stops);
            }
            if (hasLigatureCells && extents.Count > 1) MergeLigatureCells(cells, segmentCellStart);
            var shifts = advanceReduction == 0 ? null : AdjustAdvances(cells, segmentCellStart, advanceReduction, ref pen);
            foreach (var glyph in glyphs)
            {
                var root = glyph;
                float x = root.X, dy = root.Y;
                while (root.AttachedTo != null)
                {
                    root = root.AttachedTo;
                    x += root.X;
                }
                float gx = origins[root] + x * scale, gy = y - dy * scale;
                // Attached marks follow their base; an RTL ligature starts at its visual left edge.
                if (shifts != null) gx += shifts[rtl ? root.End - 1 : root.Start];
                context.Positioner.AppendPositionedGlyph(output, face, glyph, pixels, gx, gy, GlyphPositioner.PresentationFor(glyph, line, offset, hasTextSelector),
                    vertical: false, attachmentSource: root == glyph ? -1 : root.Start);
            }
        }
        if (fallbackMarks != null)
        {
            var cellsByStart = new Dictionary<int, TextCell>();
            for (int i = lineCellStart; i < cells.Count; i++)
                cellsByStart[cells[i].Start] = cells[i];
            foreach (var (start, index) in fallbackMarks)
            {
                if (!cellsByStart.TryGetValue(start, out var cell)) continue;
                float center = (cell.Left + cell.Right) / 2;
                var metric = index.Metrics;
                float inkCenter = (metric.X + metric.Width / 2f) / FontCache.Resolution;
                output.Add(new(index, center - inkCenter, y, Source: start, SourceEnd: cell.End));
            }
        }
        if (line.Contains('\u00ad'))
        {
            var logical = cells.Skip(lineCellStart).OrderBy(c => c.Start).ToArray();
            int n = 0;
            for (int i = line.IndexOf('\u00ad'); i >= 0; i = line.IndexOf('\u00ad', i + 1))
            {
                int at = offset + i;
                while (n < logical.Length && logical[n].Start < at) n++;
                if (n < logical.Length && logical[n].Start == at) continue;
                var neighbor = n > 0 ? logical[n - 1] : logical.FirstOrDefault();
                float x = (n > 0) != neighbor.RightToLeft ? neighbor.Right : neighbor.Left;
                cells.Add(new(at, at + 1, x, x, neighbor.RightToLeft));
            }
        }
        return pen;
    }

    private static void MergeLigatureCells(List<TextCell> cells, int start)
    {
        // A grapheme can share a ligature and still have its own advancing glyphs.
        // Keep the visual span from both cells and let the advancing cell absorb a zero-width mark.
        var indices = new Dictionary<int, int>();
        int write = start;
        for (int i = start; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (indices.TryAdd(cell.Start, write)) cells[write++] = cell;
            else
            {
                int index = indices[cell.Start];
                var existing = cells[index];
                if (cell.Right <= cell.Left) continue;
                cells[index] = existing.Right <= existing.Left ? cell : existing with
                {
                    Left = Math.Min(existing.Left, cell.Left),
                    Right = Math.Max(existing.Right, cell.Right)
                };
            }
        }
        cells.RemoveRange(write, cells.Count - write);
    }

    private static Dictionary<int, float> AdjustAdvances(List<TextCell> cells, int start, float reduction, ref float pen)
    {
        var visual = cells.Skip(start).OrderBy(c => c.Left).ThenBy(c => c.Right).ToArray();
        cells.RemoveRange(start, cells.Count - start);
        var shifts = new Dictionary<int, float>(visual.Length);
        float shift = 0;
        for (int i = 0; i < visual.Length; i++)
        {
            var cell = visual[i];
            shifts[cell.Start] = shifts[cell.End - 1] = shift;
            float left = cell.Left + shift;
            float next = i + 1 < visual.Length ? visual[i + 1].Left : pen;
            float available = Math.Max(0, Math.Min(cell.Right, next) - cell.Left);
            shift -= Math.Min(available, reduction * (cell.End - cell.Start));
            cells.Add(cell with { Left = left, Right = cell.Right + shift });
        }
        pen += shift;
        return shifts;
    }
}
