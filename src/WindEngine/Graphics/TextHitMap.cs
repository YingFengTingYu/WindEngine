using System.Globalization;

namespace WindEngine;

public readonly record struct TextCell(int Start, int End, float Left, float Right, bool RightToLeft);
public readonly record struct TextInterval(float Left, float Right);

// Positions are local to a single visual line, indices are UTF-16 grapheme boundaries.
public sealed class TextHitMap
{
    public IReadOnlyList<TextCell> Cells { get; }
    internal TextHitMap(IEnumerable<TextCell> cells) => Cells = cells.OrderBy(c => c.Left).ToArray();

    public float CaretX(int offset)
    {
        foreach (var cell in Cells)
            if (cell.Start == offset) return cell.RightToLeft ? cell.Right : cell.Left;
        foreach (var cell in Cells)
            if (cell.End == offset) return cell.RightToLeft ? cell.Left : cell.Right;
        return Cells.Count == 0 || offset <= 0 ? 0 : Cells[^1].Right;
    }
    public int HitTest(float x)
    {
        foreach (var cell in Cells)
        {
            if (x < (cell.Left + cell.Right) / 2) return cell.RightToLeft ? cell.End : cell.Start;
            if (x < cell.Right) return cell.RightToLeft ? cell.Start : cell.End;
        }
        return Cells.Count == 0 ? 0 : Cells[^1].RightToLeft ? Cells[^1].Start : Cells[^1].End;
    }
    public int Move(int offset, int direction)
    {
        var stops = Cells.SelectMany(c => new[] { c.Start, c.End }).Distinct().OrderBy(CaretX).ToArray();
        int i = Array.IndexOf(stops, offset);
        return stops.Length == 0 ? 0 : stops[Math.Clamp(i + Math.Sign(direction), 0, stops.Length - 1)];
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
            int to = from + StringInfo.GetNextTextElementLength(text.AsSpan(from));
            cells.Add(new(from, to, font?.MeasureRange(text, 0, from) ?? 0, font?.MeasureRange(text, 0, to) ?? 0, false));
            from = to;
        }
        return new(cells);
    }
}
