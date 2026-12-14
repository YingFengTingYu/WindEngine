using WindEngine.Text.HitTesting;
using WindEngine.Fonts;
using WindEngine.Text.Shaping;

namespace WindEngine.Text.Layout
{
    internal static class TextJustification
    {
        internal readonly record struct JustificationGap(int Offset, int OwnerStart);

        internal static JustificationGap[] JustificationGaps(TextFragment fragment, ReadOnlySpan<int> boundaries)
        {
            if (fragment.Prepared is not GlyphRun run || run.Scale.X <= 0) return [];
            int start = fragment.SourceOffset, end = start + fragment.Text.Length;
            int first = LowerBound(boundaries, start + 1);
            var candidates = boundaries[first..LowerBound(boundaries, end)];
            if (candidates.IsEmpty) return [];
            var cells = run.HitMap.Cells.Where(c => c.Right > c.Left).OrderBy(c => c.Start).ToArray();
            if (cells.Length < 2) return [];

            var blocked = new bool[candidates.Length];
            foreach (var shape in run.Shapes)
                foreach (var glyph in shape.Glyphs.AsSpan(0, shape.Count))
                {
                    int lo = glyph.Source, hi = glyph.SourceEnd;
                    if (glyph.AttachmentSource >= 0)
                    {
                        lo = Math.Min(lo, glyph.AttachmentSource);
                        hi = Math.Max(hi, glyph.AttachmentSource + 1);
                    }
                    // Never put space inside a ligature or between a mark and its base.
                    if (hi - lo < 2) continue;
                    for (int i = LowerBound(candidates, start + lo + 1); i < candidates.Length && BclCompat.ReadAt(candidates,i) < start + hi; i++)
                        blocked[i] = true;
                }

            var gaps = new List<JustificationGap>();
            int next = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (blocked[i]) continue;
                int offset = BclCompat.ReadAt(candidates,i) - start;
                while (next < cells.Length && cells[next].End <= offset) next++;
                if (next == cells.Length) break;
                if (next > 0 && cells[next].Start >= offset && (gaps.Count == 0 || gaps[^1].OwnerStart != cells[next - 1].Start))
                    gaps.Add(new(offset, cells[next - 1].Start));
            }
            return gaps.ToArray();
        }

        internal static PreparedTextRun ExpandRun(PreparedTextRun prepared, JustificationGap[] gaps, float extra)
        {
            var run = (GlyphRun)prepared;
            float unit = extra / run.Scale.X;
            bool rtl = run.RightToLeft == true;
            int[] offsets = Array.ConvertAll(gaps, gap => gap.Offset);
            var owners = gaps.Select(gap => gap.OwnerStart).ToHashSet();
            var shapes = new ShapedLine[run.Shapes.Length];
            for (int i = 0; i < shapes.Length; i++)
            {
                var shape = run.Shapes[i];
                if (i > 0 && run.Layers[i].Run == run.Layers[i - 1].Run)
                {
                    shapes[i] = shapes[i - 1];
                    continue;
                }
                var glyphs = new GlyphPosition[shape.Count];
                for (int j = 0; j < glyphs.Length; j++)
                {
                    var glyph = shape.Glyphs[j];
                    int source = glyph.AttachmentSource >= 0 ? glyph.AttachmentSource : glyph.Source;
                    glyphs[j] = glyph with { X = glyph.X + Shift(LowerBound(offsets, source + 1)) };
                }
                var cells = new TextCell[shape.Cells.Length];
                for (int j = 0; j < cells.Length; j++)
                {
                    var cell = shape.Cells[j];
                    int after = LowerBound(offsets, cell.Start + 1);
                    float shift = Shift(after);
                    float expansion = owners.Contains(cell.Start) ? unit : 0;
                    if (cell.Left == cell.Right && after < gaps.Length && cell.Start > gaps[after].OwnerStart && cell.End <= offsets[after])
                        shift += rtl ? -unit : unit;
                    cells[j] = cell with { Left = cell.Left + shift - (rtl ? expansion : 0),
                        Right = cell.Right + shift + (rtl ? 0 : expansion) };
                }
                shapes[i] = shape with { Glyphs = glyphs, Cells = cells, Width = shape.Width + unit * gaps.Length };
            }
            return new GlyphRun((TrueTypeFont)run.Font, run.Text, run.RightToLeft, shapes, run.Layers, run.Scale.X, run.Scale.Y);

            float Shift(int precedingGaps) => unit * (rtl ? gaps.Length - precedingGaps : precedingGaps);
        }

        private static int LowerBound(ReadOnlySpan<int> sorted, int value)
        {
            int index = sorted.BinarySearch(value);
            return index < 0 ? ~index : index;
        }
    }
}
