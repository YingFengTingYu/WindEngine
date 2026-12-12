using WindEngine.Fonts;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.HitTesting;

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
    private readonly bool sharedBreakEdge;
    internal TextCell? LineBreak { get; }
    private volatile VisualCaretStops visualStops;
    internal IReadOnlyList<TextCell> InvisibleCells { get; }
    internal float VisualLeft { get; }
    internal bool HasControlStops => InvisibleCells != null;
    /// <summary>Builds a run map from source grapheme ranges and their visual edges.</summary>
    public TextHitMap(IEnumerable<TextCell> cells) : this(cells, 0) { }

    internal TextHitMap(IEnumerable<TextCell> cells, float emptyX = 0, List<TextCell> controls = null, TextCell? lineBreak = null,
        string source = null, bool rightToLeft = false)
    {
        Cells = Array.AsReadOnly(cells.OrderBy(c => c.Left).ToArray());
        this.emptyX = emptyX;
        if (lineBreak is { } separator && Cells.Count > 0)
        {
            // Negative tracking can leave a visible cell extending beyond the final advance.
            // Give the break its own span outside the visual cells, on the paragraph's end side.
            float width = separator.Right - separator.Left;
            if (separator.RightToLeft)
            {
                float edge = Cells[0].Left;
                if (edge < separator.Right) lineBreak = separator with { Left = edge - width, Right = edge };
            }
            else
            {
                float edge = Cells.Max(cell => cell.Right);
                if (edge > separator.Left)
                {
                    lineBreak = separator with { Left = edge, Right = edge + width };
                    sharedBreakEdge = true;
                }
            }
        }
        LineBreak = lineBreak;
        InvisibleCells = controls ?? FindInvisibleCells(source.AsSpan(), Cells, rightToLeft);
        VisualLeft = Cells.Count > 0 ? Math.Min(emptyX, Cells[0].Left) : emptyX;
        if (InvisibleCells != null)
            foreach (var cell in InvisibleCells) VisualLeft = Math.Min(VisualLeft, cell.Left);
    }

    internal float RightmostCaretX
    {
        get
        {
            var edges = GetVisualStops().Edges;
            return edges.Length > 0 ? edges[^1].X : emptyX;
        }
    }

    private sealed record VisualCaretStops((TextCaret Caret, float X)[] Edges, Dictionary<TextCaret, int> Indices)
    {
        internal bool TryIndex(TextCaret caret, out int index) => Indices.TryGetValue(caret, out index) ||
            Indices.TryGetValue(OppositeAffinity(caret), out index);
    }

    private VisualCaretStops GetVisualStops()
    {
        if (visualStops is { } cached) return cached;
        IEnumerable<TextCell> cells = HasControlStops ? InvisibleCells.Concat(Cells).OrderBy(c => c.Left).ThenBy(c => c.Right) : Cells;
        var edges = new List<(TextCaret Caret, float X)>(2 * (Cells.Count + (InvisibleCells?.Count ?? 0)));
        float previousRight = float.NegativeInfinity;
        bool ordered = true;
        foreach (var cell in cells)
        {
            // The synthetic ellipsis maps to a source caret but creates no insertion stop.
            if (cell.Start == cell.End) continue;
            edges.Add((Edge(cell, false), cell.Left));
            edges.Add((Edge(cell, true), cell.Right));
            ordered &= cell.Left >= previousRight && cell.Right >= cell.Left;
            previousRight = cell.Right;
        }
        // Gaps expose both affinities, and overlaps can interleave edges of different cells.
        var stops = new List<(TextCaret Caret, float X)>(edges.Count);
        var indices = new Dictionary<TextCaret, int>(edges.Count);
        IEnumerable<(TextCaret Caret, float X)> orderedEdges = ordered ? edges : edges.OrderBy(edge => edge.X);
        foreach (var (caret, x) in orderedEdges)
        {
            if (indices.ContainsKey(caret)) continue;
            if (indices.TryGetValue(OppositeAffinity(caret), out int existing) && stops[existing].X == x)
            {
                indices.Add(caret, existing);
                continue;
            }
            indices.Add(caret, stops.Count);
            stops.Add((caret, x));
        }
        return visualStops = new(stops.ToArray(), indices);
    }

    private static TextCaret OppositeAffinity(TextCaret caret) => caret with
    {
        Affinity = caret.Affinity == TextAffinity.Downstream ? TextAffinity.Upstream : TextAffinity.Downstream
    };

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

    private sealed record LogicalStops(Dictionary<int, (float X, int Position)> ByOffset, int[] VisualOrder);
    private volatile LogicalStops logicalStops;

    private LogicalStops GetLogicalStops()
    {
        if (logicalStops is { } existing) return existing;
        var stops = new Dictionary<int, (float X, int Position)>();
        if (HasControlStops)
        {
            var visual = GetVisualStops();
            for (int i = 0; i < visual.Edges.Length; i++)
            {
                var (caret, x) = visual.Edges[i];
                if (visual.TryIndex(new(caret.Offset), out int primary) && primary == i)
                    stops.TryAdd(caret.Offset, (x, 0));
            }
        }
        foreach (var cell in Cells)
            if (cell.Start < cell.End) stops.TryAdd(cell.Start, (LeadingX(cell), 0));
        foreach (var cell in Cells)
            if (cell.Start < cell.End) stops.TryAdd(cell.End, (TrailingX(cell), 0));
        // Prefer real source edges. An ellipsis-only line uses the leading edge of the marker.
        foreach (var cell in Cells)
            if (cell.Start == cell.End) stops.TryAdd(cell.Start, (LeadingX(cell), 0));
        var visualOrder = stops.OrderBy(pair => pair.Value.X).Select(pair => pair.Key).ToArray();
        for (int i = 0; i < visualOrder.Length; i++)
            stops[visualOrder[i]] = (stops[visualOrder[i]].X, i);
        return logicalStops = new(stops, visualOrder);
    }
    public float CaretX(int offset)
    {
        if (HasControlStops)
        {
            var visual = GetVisualStops();
            if (visual.TryIndex(new(offset), out int index)) return visual.Edges[index].X;
        }
        if (GetLogicalStops().ByOffset.TryGetValue(offset, out var stop)) return stop.X;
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
        if (GetLogicalStops().ByOffset.TryGetValue(offset, out var stop)) return stop.X;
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
        var visual = GetVisualStops();
        if (visual.TryIndex(caret, out int index)) return visual.Edges[index].X;
        return CaretX(caret.Offset);
    }

    public TextCaret HitTestCaret(float x) => HitTestCaret(x, preferContainingCell: false);

    internal TextCaret HitTestCaret(float x, bool preferContainingCell)
    {
        // The break marker reaches the logical line end while the shared edge still belongs to the visible glyph.
        if (LineBreak is { } separator && x >= separator.Left && x < separator.Right && (!sharedBreakEdge || x > separator.Left))
            return new(separator.Start, TextAffinity.Upstream);
        // Beyond the visible cells, use the same directional stops as keyboard navigation.
        var controlStops = HasControlStops ? GetVisualStops().Edges : null;
        if (controlStops is { Length: > 0 } && x < controlStops[0].X && (Cells.Count == 0 || x < Cells[0].Left))
            return controlStops[0].Caret;
        if (Cells.Count > 0 && x < Cells[0].Left) return Edge(Cells[0], false);

        TextCaret nearest = default;
        float nearestX = float.NegativeInfinity, distance = float.PositiveInfinity;
        bool beyondCells = true, foundContainingCell = false;
        foreach (var cell in Cells)
        {
            float fromLeft = x - cell.Left, toRight = cell.Right - x;
            if (toRight > 0) beyondCells = false;
            // Cells can overlap. Stop only once all later edges must be farther away.
            if (-fromLeft > distance) break;
            // Word selection needs the character under the pointer, even if a nearby edge belongs to another character.
            if (preferContainingCell && fromLeft >= 0 && toRight > 0)
            {
                if (!foundContainingCell) distance = float.PositiveInfinity;
                foundContainingCell = true;
            }
            else if (foundContainingCell) continue;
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

    internal int CompareVisualCarets(TextCaret first, TextCaret second)
    {
        var visual = GetVisualStops();
        // Coincident carets can still have distinct positions in keyboard traversal.
        if (visual.TryIndex(first, out int a) && visual.TryIndex(second, out int b)) return a.CompareTo(b);
        return CaretX(first).CompareTo(CaretX(second));
    }

    public TextCaret MoveCaret(TextCaret caret, int direction)
    {
        if (direction == 0) return caret;
        var visual = GetVisualStops();
        var edges = visual.Edges;
        if (visual.TryIndex(caret, out int index))
        {
            int next = Math.Clamp(index + Math.Sign(direction), 0, edges.Length - 1);
            return next == index ? caret : edges[next].Caret;
        }
        float x = CaretX(caret.Offset);
        if (direction > 0)
        {
            foreach (var edge in edges)
                if (edge.X > x) return edge.Caret;
        }
        else
        {
            for (int i = edges.Length - 1; i >= 0; i--)
                if (edges[i].X < x) return edges[i].Caret;
        }
        return caret;
    }

    public int Move(int offset, int direction)
    {
        var (caretStops, visualOrder) = GetLogicalStops();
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
