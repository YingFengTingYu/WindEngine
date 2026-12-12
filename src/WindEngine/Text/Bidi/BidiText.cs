using System.Text;
using WindEngine.Fonts;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Bidi;

// Resolve embedding levels before wrapping, then apply UAX #9 L1/L2 to each displayed line.
internal sealed class BidiText
{
    internal readonly record struct Run(int Start, int End, int Level)
    {
        internal bool? RightToLeft => Level < 0 ? null : (Level & 1) != 0;
    }
    private readonly string text;
    private readonly int[] levels, bases;
    private readonly bool emptyRtl;
    private readonly TextFeatureSlice features;
    internal BidiText(string text, bool? runDirection = null, TextParagraphDirection paragraphDirection = TextParagraphDirection.Auto, TextFeatureSlice features = default)
    {
        this.text = text;
        this.features = features;
        int baseLevel = paragraphDirection switch
        {
            TextParagraphDirection.Auto => -1, TextParagraphDirection.LeftToRight => 0, TextParagraphDirection.RightToLeft => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(paragraphDirection))
        };
        emptyRtl = runDirection ?? baseLevel == 1;
        if (runDirection.HasValue)
        {
            if (runDirection.Value)
            {
                levels = bases = new int[text.Length];
                Array.Fill(levels, 1);
            }
            return;
        }
        if (baseLevel != 1 && !text.EnumerateRunes().Any(r => UnicodeTextData.Direction(r.Value) is
            BidiClass.R or BidiClass.AL or BidiClass.AN or BidiClass.RLE or BidiClass.RLO or BidiClass.LRE or
            BidiClass.LRO or BidiClass.RLI or BidiClass.LRI or BidiClass.FSI)) return;
        levels = new int[text.Length];
        bases = new int[text.Length];
        for (int start = 0; start < text.Length;)
        {
            int end = start;
            while (end < text.Length && !TextLineBreaker.IsHardBreak(text[end])) end++;
            var runes = text[start..end].EnumerateRunes().ToArray();
            var paragraph = BidiParagraph.Resolve(Array.ConvertAll(runes, r => r.Value), baseLevel);
            int offset = start, inherited = paragraph.BaseLevel;
            for (int i = 0; i < runes.Length; i++)
            {
                if (paragraph.Levels[i] >= 0) inherited = paragraph.Levels[i];
                int units = runes[i].Utf16SequenceLength;
                Array.Fill(levels, inherited, offset, units);
                Array.Fill(bases, paragraph.BaseLevel, offset, units);
                offset += units;
            }
            if (end < text.Length) bases[end] = paragraph.BaseLevel;
            start = end + 1;
        }
    }

    internal bool IsRightToLeft(int offset) => bases != null && (uint)offset < bases.Length ? bases[offset] == 1 : emptyRtl;
    internal bool HasResolvedLevels => levels != null;

    internal float Measure(Font font, int start, int end, int hyphenAt = -1)
    {
        if (levels == null && !text.AsSpan(start, end - start).Contains('\t'))
        {
            var slice = features.Window(start, end - start);
            if (!slice.Empty && font is TrueTypeFont shaped) return shaped.MeasureRun(TextLineBreaker.DisplaySlice(text, start, end, hyphenAt), null, slice);
            return hyphenAt < 0 ? font.MeasureRange(text, start, end) : font.MeasureRun(TextLineBreaker.DisplaySlice(text, start, end, hyphenAt), null);
        }
        return PositionRuns(font, Line(start, end, hyphenAt: hyphenAt), hyphenAt, null);
    }

    internal int PendingContextStart(TrueTypeFont font, int start, int end)
    {
        if (levels == null && !text.AsSpan(start, end - start).Contains('\t'))
            return font.PendingContextStart(text, start, end, null, features.Window(start, end - start));
        foreach (var run in Line(start, end))
            if (run.End == end)
                return font.PendingContextStart(text, run.Start, end, run.RightToLeft, features.Window(run.Start, end - run.Start));
        return int.MaxValue;
    }

    internal (TextFragment[] Fragments, float Width) PrepareLine(Font font, int start, int end, IEnumerable<int> splits = null, int hyphenAt = -1)
    {
        var runs = Line(start, end, splits, hyphenAt);
        var fragments = new TextFragment[runs.Length];
        float width = PositionRuns(font, runs, hyphenAt, fragments);
        return (fragments, width);
    }

    private float PositionRuns(Font font, Run[] runs, int hyphenAt, TextFragment[] fragments)
    {
        float x = 0;
        for (int i = 0; i < runs.Length; i++)
        {
            var run = runs[i];
            if (i > 0) x += font.RunSpacing;
            string value = TextLineBreaker.DisplaySlice(text, run.Start, run.End, hyphenAt);
            var slice = features.Window(run.Start, run.End - run.Start);
            var shaped = slice.Empty || value == "\t" ? null : font as TrueTypeFont;
            if (fragments == null) x += shaped == null ? font.MeasureVisualRun(value, run.RightToLeft, x) : shaped.MeasureRun(value, run.RightToLeft, slice);
            else
            {
                var prepared = shaped == null ? font.PrepareRun(value, run.RightToLeft, x) : shaped.PrepareRun(value, run.RightToLeft, x, slice);
                fragments[i] = new(value, x) { SourceOffset = run.Start, RightToLeft = run.RightToLeft, Prepared = prepared };
                x += prepared.Width;
            }
        }
        return x;
    }

    internal Run[] Line(int start, int end, IEnumerable<int> splits = null, int hyphenAt = -1, int[] graphemeBoundaries = null)
    {
        if (end <= start) return [];
        var boundaries = splits?.Where(i => i > start && i < end).ToHashSet();
        for (int tab = text.IndexOf('\t', start, end - start); tab >= 0; tab = text.IndexOf('\t', tab + 1, end - tab - 1))
        {
            boundaries ??= [];
            if (tab > start) boundaries.Add(tab);
            if (tab + 1 < end) boundaries.Add(tab + 1);
        }
        if (levels == null)
        {
            if (boundaries == null || boundaries.Count == 0) return [new(start, end, -1)];
            var result = new List<Run>();
            int from = start;
            foreach (int to in GraphemeStarts(start, end, graphemeBoundaries))
            {
                if (!boundaries.Contains(to)) continue;
                result.Add(new(from, to, -1));
                from = to;
            }
            result.Add(new(from, end, -1));
            return result.ToArray();
        }
        int trailing = end;
        while (trailing > start && trailing - 1 != hyphenAt)
        {
            Rune.DecodeLastFromUtf16(text.AsSpan(start, trailing - start), out Rune r, out int units);
            if (UnicodeTextData.Direction(r.Value) is not (BidiClass.WS or BidiClass.S or BidiClass.B or BidiClass.BN
                or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI or BidiClass.PDF
                or BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO)) break;
            trailing -= units;
        }
        var runs = new List<Run>();
        int runStart = start, level = start < trailing ? levels[start] : bases[start];
        foreach (int pos in GraphemeStarts(start, end, graphemeBoundaries))
        {
            int next = pos < trailing ? levels[pos] : bases[start];
            if (pos == start || (level == next && boundaries?.Contains(pos) != true)) continue;
            runs.Add(new(runStart, pos, level));
            runStart = pos;
            level = next;
        }
        runs.Add(new(runStart, end, level));
        int[] order = Enumerable.Range(0, runs.Count).ToArray();
        BidiParagraph.Reorder(order, runs.Select(r => r.Level).ToArray());
        return Array.ConvertAll(order, i => runs[i]);
    }

    private IEnumerable<int> GraphemeStarts(int start, int end, int[] boundaries)
    {
        if (boundaries == null)
        {
            foreach (var element in UnicodeBreaks.Elements(text[start..end]))
                yield return start + element.Start;
            yield break;
        }
        int i = Array.BinarySearch(boundaries, start);
        for (i = i < 0 ? ~i : i; i < boundaries.Length && boundaries[i] < end; i++)
            yield return boundaries[i];
    }
}
