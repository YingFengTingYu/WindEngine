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
    private readonly string controlText;
    private readonly bool paragraphRtl;
    internal bool HasControlStops => controlText != null;
    internal TextHitMap(IEnumerable<TextCell> cells, float emptyX = 0, string text = null, bool rightToLeft = false)
    {
        Cells = cells.OrderBy(c => c.Left).ToArray();
        this.emptyX = emptyX;
        if (text != null && text.AsSpan().IndexOfAny("\u061c\u200e\u200f\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069") >= 0)
            controlText = text;
        paragraphRtl = rightToLeft;
    }

    private Dictionary<int, (float X, int Position)> caretStops;
    private int[] visualOrder;
    private void EnsureStops()
    {
        if (caretStops != null) return;
        var stops = new Dictionary<int, (float X, int Position)>();
        foreach (var cell in Cells)
            stops.TryAdd(cell.Start, (cell.RightToLeft ? cell.Right : cell.Left, 0));
        foreach (var cell in Cells)
            stops.TryAdd(cell.End, (cell.RightToLeft ? cell.Left : cell.Right, 0));
        visualOrder = stops.OrderBy(pair => pair.Value.X).Select(pair => pair.Key).ToArray();
        for (int i = 0; i < visualOrder.Length; i++)
            stops[visualOrder[i]] = (stops[visualOrder[i]].X, i);
        caretStops = stops;
    }
    public float CaretX(int offset)
    {
        EnsureStops();
        if (caretStops.TryGetValue(offset, out var stop)) return stop.X;
        // Hidden controls have no ink. Anchor an interior offset at its logical neighbour.
        TextCell? before = null, after = null;
        foreach (var cell in Cells)
        {
            if (cell.End <= offset && (before == null || cell.End > before.Value.End)) before = cell;
            if (cell.Start >= offset && (after == null || cell.Start < after.Value.Start)) after = cell;
        }
        if (before is { } previous) return previous.RightToLeft ? previous.Left : previous.Right;
        return after is { } next ? (next.RightToLeft ? next.Right : next.Left) : emptyX;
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

    private static TextCaret Edge(TextCell c, bool right) => right != c.RightToLeft
        ? new(c.End, TextAffinity.Upstream) : new(c.Start);

    public float CaretX(TextCaret caret)
    {
        if (caret.Affinity == TextAffinity.Upstream)
            foreach (var cell in Cells)
                if (cell.End == caret.Offset) return cell.RightToLeft ? cell.Left : cell.Right;
        return CaretX(caret.Offset);
    }

    public TextCaret HitTestCaret(float x)
    {
        foreach (var cell in Cells)
        {
            if (x < (cell.Left + cell.Right) / 2) return Edge(cell, false);
            if (x < cell.Right) return Edge(cell, true);
        }
        return Cells.Count == 0 ? default : Edge(Cells[^1], true);
    }

    public int HitTest(float x) => HitTestCaret(x).Offset;

    public TextCaret MoveCaret(TextCaret caret, int direction)
    {
        // Bidi controls have no painted cell, but typing on either side can change
        // the direction of inserted text. Keep those logical stops reachable.
        if (HasControlStops && direction != 0)
        {
            bool forward = direction > 0 != paragraphRtl;
            int index = forward ? caret.Offset : caret.Offset - 1;
            if ((uint)index < controlText.Length && Font.IsBidiControl(controlText[index]))
                return forward ? new(index + 1, TextAffinity.Upstream) : new(index);
        }
        float x = CaretX(caret);
        if (direction > 0)
        {
            foreach (var cell in Cells)
                if (cell.Right > x) return Edge(cell, true);
        }
        else if (direction < 0)
        {
            for (int i = Cells.Count - 1; i >= 0; i--)
                if (Cells[i].Left < x) return Edge(Cells[i], false);
        }
        return caret;
    }

    public int Move(int offset, int direction)
    {
        if (HasControlStops) return MoveCaret(new(offset), direction).Offset;
        EnsureStops();
        if (visualOrder.Length == 0) return 0;
        int i = caretStops.TryGetValue(offset, out var stop) ? stop.Position : 0;
        return visualOrder[Math.Clamp(i + Math.Sign(direction), 0, visualOrder.Length - 1)];
    }
    public IEnumerable<TextInterval> Selection(int start, int end)
    {
        if (end <= start) yield break;
        TextInterval? current = null;
        foreach (var cell in Cells)
        {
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
