namespace WindEngine;

/// <summary>Upstream follows the preceding logical grapheme; downstream precedes the following one.</summary>
public enum TextAffinity { Downstream, Upstream }
public readonly record struct TextCaret(int Offset, TextAffinity Affinity = TextAffinity.Downstream);

public readonly record struct TextCell(int Start, int End, float Left, float Right, bool RightToLeft);
public readonly record struct TextInterval(float Left, float Right);

// Positions are local to a single visual line, indices are UTF-16 grapheme boundaries.
public sealed class TextHitMap
{
    public IReadOnlyList<TextCell> Cells { get; }
    private readonly float emptyX;
    internal TextCell? LineBreak { get; }
    private readonly (TextCaret Caret, float X)[] controlStops;
    private readonly Dictionary<TextCaret, int> controlIndices;
    internal IReadOnlyList<TextCell> InvisibleCells { get; }
    internal bool HasControlStops => controlStops != null;
    /// <summary>Builds a run map from source grapheme ranges and their visual edges.</summary>
    public TextHitMap(IEnumerable<TextCell> cells) : this(cells, 0) { }

    internal TextHitMap(IEnumerable<TextCell> cells, float emptyX = 0, List<TextCell> controls = null, TextCell? lineBreak = null,
        string source = null, bool rightToLeft = false)
    {
        Cells = Array.AsReadOnly(cells.OrderBy(c => c.Left).ToArray());
        this.emptyX = emptyX;
        LineBreak = lineBreak;
        controls ??= FindInvisibleCells(source.AsSpan(), Cells, rightToLeft);
        InvisibleCells = controls;
        if (controls == null) return;
        // Source graphemes without an advance still have two insertion edges.
        var edges = new List<(TextCaret Caret, float X)>();
        foreach (var cell in controls.Concat(Cells).OrderBy(c => c.Left).ThenBy(c => c.Right))
        {
            if (cell.Start == cell.End) continue;
            edges.Add((Edge(cell, false), cell.Left));
            edges.Add((Edge(cell, true), cell.Right));
        }
        // Tracking can make adjacent cells overlap, so order the insertion edges individually.
        var stops = new List<(TextCaret Caret, float X)>(edges.Count);
        controlIndices = [];
        foreach (var (caret, x) in edges.OrderBy(edge => edge.X)) Add(caret, x);
        controlStops = stops.ToArray();

        void Add(TextCaret caret, float x)
        {
            if (controlIndices.ContainsKey(caret)) return;
            if (stops.Count == 0 || stops[^1].Caret.Offset != caret.Offset || stops[^1].X != x)
                stops.Add((caret, x));
            controlIndices.Add(caret, stops.Count - 1);
        }
    }

    internal static List<TextCell> FindInvisibleCells(ReadOnlySpan<char> text, IReadOnlyList<TextCell> cells, bool rtl, float emptyX = 0)
    {
        if (text.IsEmpty) return null;
        int covered = rtl ? text.Length : 0;
        foreach (var cell in cells)
        {
            if (cell.Right <= cell.Left || (rtl ? cell.End : cell.Start) != covered) break;
            covered = rtl ? cell.Start : cell.End;
        }
        if (covered == (rtl ? 0 : text.Length)) return null;

        var logical = cells.OrderBy(cell => cell.Start).ThenByDescending(cell => cell.End)
            .ThenByDescending(cell => cell.Right - cell.Left).ToArray();
        List<TextCell> invisible = null;
        int next = 0;
        for (int start = 0; start < text.Length;)
        {
            int end = start + UnicodeBreaks.GraphemeLength(text[start..]);
            while (next < logical.Length && logical[next].End <= start) next++;
            if (next < logical.Length && logical[next].Start <= start)
            {
                var cell = logical[next];
                if (cell.Left == cell.Right) (invisible ??= []).Add(new(start, end, cell.Left, cell.Right, rtl));
            }
            else
            {
                float edge = next > 0 ? (rtl ? logical[next - 1].Left : logical[next - 1].Right)
                    : logical.Length == 0 ? emptyX : rtl ? logical[0].Right : logical[0].Left;
                (invisible ??= []).Add(new(start, end, edge, edge, rtl));
            }
            start = end;
        }
        if (rtl) invisible?.Reverse();
        return invisible;
    }

    private Dictionary<int, (float X, int Position)> caretStops;
    private int[] visualOrder;
    private void EnsureStops()
    {
        if (caretStops != null) return;
        var stops = new Dictionary<int, (float X, int Position)>();
        if (HasControlStops)
            for (int i = 0; i < controlStops.Length; i++)
            {
                var (caret, x) = controlStops[i];
                if (TryControlIndex(new(caret.Offset), out int primary) && primary == i)
                    stops.TryAdd(caret.Offset, (x, 0));
            }
        foreach (var cell in Cells)
            if (cell.Start < cell.End) stops.TryAdd(cell.Start, (LeadingX(cell), 0));
        foreach (var cell in Cells)
            if (cell.Start < cell.End) stops.TryAdd(cell.End, (TrailingX(cell), 0));
        // Prefer real source edges. An ellipsis-only line uses the leading edge of the marker.
        foreach (var cell in Cells)
            if (cell.Start == cell.End) stops.TryAdd(cell.Start, (LeadingX(cell), 0));
        visualOrder = stops.OrderBy(pair => pair.Value.X).Select(pair => pair.Key).ToArray();
        for (int i = 0; i < visualOrder.Length; i++)
            stops[visualOrder[i]] = (stops[visualOrder[i]].X, i);
        caretStops = stops;
    }
    public float CaretX(int offset)
    {
        if (HasControlStops && TryControlIndex(new(offset), out int index)) return controlStops[index].X;
        EnsureStops();
        if (caretStops.TryGetValue(offset, out var stop)) return stop.X;
        // Hidden controls have no ink. Anchor an interior offset at its logical neighbour.
        TextCell? before = null, after = null;
        foreach (var cell in Cells)
        {
            if (cell.Start == cell.End) continue;
            if (cell.End <= offset && (before == null || cell.End > before.Value.End)) before = cell;
            if (cell.Start >= offset && (after == null || cell.Start < after.Value.Start)) after = cell;
        }
        if (before is { } previous) return TrailingX(previous);
        if (after is { } next) return LeadingX(next);
        return Cells.Count > 0 ? LeadingX(Cells[0]) : emptyX;
    }

    // Style boundaries can fall inside a grapheme without creating editable caret stops.
    internal float StyleEdgeX(int offset)
    {
        EnsureStops();
        if (caretStops.TryGetValue(offset, out var stop)) return stop.X;
        foreach (var cell in Cells)
        {
            if (offset <= cell.Start || offset >= cell.End) continue;
            float fraction = (float)(offset - cell.Start) / (cell.End - cell.Start);
            return cell.Left + (cell.Right - cell.Left) * (cell.RightToLeft ? 1 - fraction : fraction);
        }
        return CaretX(offset);
    }

    private static float LeadingX(TextCell cell) => cell.RightToLeft ? cell.Right : cell.Left;
    private static float TrailingX(TextCell cell) => cell.RightToLeft ? cell.Left : cell.Right;

    private static TextCaret Edge(TextCell c, bool right) => c.Start == c.End || right != c.RightToLeft
        ? new(c.End, TextAffinity.Upstream) : new(c.Start);

    public float CaretX(TextCaret caret)
    {
        if (HasControlStops && TryControlIndex(caret, out int index)) return controlStops[index].X;
        if (caret.Affinity == TextAffinity.Upstream)
            foreach (var cell in Cells)
                if (cell.Start < cell.End && cell.End == caret.Offset) return TrailingX(cell);
        return CaretX(caret.Offset);
    }

    public TextCaret HitTestCaret(float x)
    {
        // The break marker belongs to the logical end of this line, even after a reversed run.
        if (LineBreak is { } separator && x >= separator.Left && x < separator.Right)
            return new(separator.Start, TextAffinity.Upstream);
        // Beyond the visible cells, use the same directional stops as keyboard navigation.
        if (controlStops is { Length: > 0 } && x < controlStops[0].X && (Cells.Count == 0 || x < Cells[0].Left))
            return controlStops[0].Caret;
        if (Cells.Count > 0 && x < Cells[0].Left) return Edge(Cells[0], false);

        TextCaret nearest = default;
        float nearestX = float.NegativeInfinity, distance = float.PositiveInfinity;
        bool beyondCells = true;
        foreach (var cell in Cells)
        {
            float fromLeft = x - cell.Left, toRight = cell.Right - x;
            if (toRight > 0) beyondCells = false;
            // Cells can overlap. Stop only once all later edges must be farther away.
            if (-fromLeft > distance) break;
            bool right = fromLeft >= toRight;
            float candidate = right ? cell.Right : cell.Left;
            float delta = MathF.Abs(right ? toRight : fromLeft);
            if (delta > distance || (delta == distance && (candidate < nearestX || (candidate == nearestX && x < candidate))))
                continue;
            nearest = Edge(cell, right);
            nearestX = candidate;
            distance = delta;
        }
        if (beyondCells && controlStops is { Length: > 0 } && (x > controlStops[^1].X || Cells.Count == 0)) return controlStops[^1].Caret;
        return nearest;
    }

    public int HitTest(float x) => HitTestCaret(x).Offset;

    public TextCaret MoveCaret(TextCaret caret, int direction)
    {
        if (HasControlStops && TryControlIndex(caret, out int index))
        {
            int next = Math.Clamp(index + Math.Sign(direction), 0, controlStops.Length - 1);
            return next == index ? caret : controlStops[next].Caret;
        }
        float x = CaretX(caret);
        if (direction > 0)
        {
            foreach (var cell in Cells)
                if (cell.Start < cell.End && cell.Right > x) return Edge(cell, true);
        }
        else if (direction < 0)
        {
            for (int i = Cells.Count - 1; i >= 0; i--)
                if (Cells[i].Start < Cells[i].End && Cells[i].Left < x) return Edge(Cells[i], false);
        }
        return caret;
    }

    private bool TryControlIndex(TextCaret caret, out int index) =>
        controlIndices.TryGetValue(caret, out index) || controlIndices.TryGetValue(new(caret.Offset,
            caret.Affinity == TextAffinity.Downstream ? TextAffinity.Upstream : TextAffinity.Downstream), out index);

    public int Move(int offset, int direction)
    {
        EnsureStops();
        if (visualOrder.Length == 0) return 0;
        int i = caretStops.TryGetValue(offset, out var stop) ? stop.Position : 0;
        return visualOrder[Math.Clamp(i + Math.Sign(direction), 0, visualOrder.Length - 1)];
    }
    internal bool SelectsLineBreak(int start, int end) => end > start &&
        LineBreak is { } separator && separator.Start < end && separator.End > start;

    public IEnumerable<TextInterval> Selection(int start, int end) => Selection(start, end, null);

    internal IEnumerable<TextInterval> Selection(int start, int end, TextInterval? breakPlacement)
    {
        if (end <= start) yield break;
        TextInterval? current = null;
        TextCell? marker = SelectsLineBreak(start, end) ? LineBreak : null;
        if (marker is { } placed && breakPlacement is { } bounds)
            marker = placed with { Left = bounds.Left, Right = bounds.Right };
        for (int i = 0; i < Cells.Count || marker.HasValue;)
        {
            TextCell cell;
            if (marker is { } separator && (i == Cells.Count || separator.Left <= Cells[i].Left))
            {
                cell = separator;
                marker = null;
            }
            else cell = Cells[i++];
            if (cell.Start == cell.End || cell.Start >= end || cell.End <= start) continue;
            if (current is { } previous && cell.Left <= previous.Right + 0.001f)
                current = previous with { Right = Math.Max(previous.Right, cell.Right) };
            else
            {
                if (current.HasValue) yield return current.Value;
                current = new(cell.Left, cell.Right);
            }
        }
        if (current.HasValue) yield return current.Value;
    }
    internal static TextHitMap Simple(Font font, string text)
    {
        var cells = new List<TextCell>();
        for (int from = 0; from < text.Length;)
        {
            int to = from + UnicodeBreaks.GraphemeLength(text.AsSpan(from));
            cells.Add(new(from, to, font?.MeasureRange(text, 0, from) ?? 0, font?.MeasureRange(text, 0, to) ?? 0, false));
            from = to;
        }
        return new(cells);
    }
}
