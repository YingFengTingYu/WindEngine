using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;

namespace WindEngine.Text;

public enum TextAlignment { Left, Center, Right, Justify }
public enum TextTrimming { None, Ellipsis }
/// <summary>Base direction of a horizontal paragraph. Auto uses its first strong character.</summary>
public enum TextParagraphDirection { Auto, LeftToRight, RightToLeft }

public readonly record struct TextFragment(string Text, float X)
{
    public bool? RightToLeft { get; init; }
    internal int SourceOffset { get; init; }
    internal PreparedTextRun Prepared { get; init; }
}
public sealed record TextLayoutLine(int Start, int Length, string Text, float Width, float Top, float Baseline, IReadOnlyList<TextFragment> Fragments) : ITextLine
{
    int ITextLine.End => Start + Length;
    /// <summary>Positions are relative to the layout origin. Offsets are relative to this line's Start.</summary>
    public TextHitMap HitMap { get; internal init; } = EmptyMap;
    internal static readonly TextHitMap EmptyMap = new([]);
    internal bool RightToLeft { get; init; }
}

public sealed record TextLayout(IReadOnlyList<TextLayoutLine> Lines, float Width, float Height)
{
    internal static readonly TextLayout Empty = new([], 0, 0);
    internal float LineHeight => Lines.Count == 0 ? 0 : Height - Lines[^1].Top;
    internal int PaintLayerCount
    {
        get
        {
            int layers = 1;
            for (int i = 0; i < Lines.Count; i++)
            {
                var fragments = Lines[i].Fragments;
                for (int j = 0; j < fragments.Count; j++)
                    layers = Math.Max(layers, fragments[j].Prepared?.PaintLayerCount ?? 1);
            }
            return layers;
        }
    }

    /// <summary>Hit-test a point relative to the top-left layout origin and return an original UTF-16 offset.</summary>
    public TextCaret HitTestCaret(float x, float y)
    {
        if (Lines.Count == 0) return default;
        var line = Lines[GetLineAtY(y)];
        return TextLineMapping.Hit(line, x);
    }

    internal int GetLineAtY(float y)
    {
        int low = 0, high = Lines.Count - 1;
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (y >= Lines[mid].Top) low = mid;
            else high = mid - 1;
        }
        return low;
    }

    /// <summary>Return the top of the caret, retaining its affinity at a soft wrap.</summary>
    public Vector2 GetCaretPosition(TextCaret caret)
    {
        if (Lines.Count == 0) return default;
        var line = Lines[GetLineIndex(caret)];
        return new(TextLineMapping.Position(line, caret), line.Top);
    }

    internal int GetLineIndex(TextCaret caret) => TextLineMapping.Find(Lines, caret);

    /// <summary>Visual rectangles for a logical UTF-16 selection, in layout coordinates.</summary>
    public IEnumerable<FRect> Selection(int start, int end)
    {
        foreach (var line in Lines)
            foreach (var interval in TextLineMapping.Select(line, start, end))
                yield return new(interval.Left, line.Top, interval.Right - interval.Left, LineHeight);
    }
}
