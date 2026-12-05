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
    internal TextHitMap(IEnumerable<TextCell> cells) => Cells = cells.OrderBy(c => c.Left).ToArray();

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
        return caretStops.TryGetValue(offset, out var stop) ? stop.X
            : Cells.Count == 0 || offset <= 0 ? 0 : Cells[^1].Right;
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
        EnsureStops();
        if (visualOrder.Length == 0) return 0;
        int i = caretStops.TryGetValue(offset, out var stop) ? stop.Position : 0;
        return visualOrder[Math.Clamp(i + Math.Sign(direction), 0, visualOrder.Length - 1)];
    }
    public IEnumerable<TextInterval> Selection(int start, int end)
    {
        TextInterval? current = null;
        foreach (var cell in Cells)
        {
            if (cell.Start >= end || cell.End <= start) continue;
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
