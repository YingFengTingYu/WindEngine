using WindEngine.Fonts;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Shaping;

namespace WindEngine.Text.Vertical;

public enum VerticalColumnOrder { RightToLeft, LeftToRight }
internal sealed record VerticalColumn(int Start, int End, float Left, TextHitMap Map,
    int HyphenAt = -1, bool Ellipsized = false) : ITextLine
{
    TextHitMap ITextLine.HitMap => Map;
}
internal sealed record VerticalGlyphLayout(GlyphPosition[] Glyphs, float Width, float Height, VerticalColumn[] Lines, float ColumnWidth)
{
    internal int Columns => Lines.Length;
}

/// <summary>A retained vertical layout. Coordinates are relative to its top-left corner.</summary>
public sealed class VerticalTextLayout
{
    internal TrueTypeFont Font { get; }
    internal VerticalGlyphLayout[] Layers { get; }
    internal FontLayer[] FontLayers { get; }
    internal bool[] EnabledLayers { get; }
    internal Vector2 Scale { get; }
    private readonly VerticalGlyphLayout main;
    public float Width => main.Width * Scale.X;
    public float Height => main.Height * Scale.Y;

    internal VerticalTextLayout(TrueTypeFont font, VerticalGlyphLayout[] layers, FontLayer[] fontLayers, int layoutLayer, bool[] enabledLayers, Vector2 scale)
    {
        Font = font;
        Layers = layers;
        FontLayers = fontLayers;
        EnabledLayers = enabledLayers;
        main = layers[layoutLayer];
        Scale = scale;
    }

    public TextCaret HitTestCaret(float x, float y)
    {
        if (main.Columns == 0) return default;
        var nearest = main.Lines[0];
        float best = float.PositiveInfinity;
        foreach (var column in main.Lines)
        {
            // The caret sits at its column's left edge, even when it touches the previous column.
            if (x == column.Left * Scale.X)
            {
                nearest = column;
                break;
            }
            float distance = Math.Abs(x - (column.Left + main.ColumnWidth / 2) * Scale.X);
            if (distance < best) { best = distance; nearest = column; }
        }
        return TextLineMapping.Hit(nearest, Scale.Y == 0 ? 0 : y / Scale.Y);
    }

    public Vector2 GetCaretPosition(TextCaret caret)
    {
        if (main.Columns == 0) return default;
        var line = main.Lines[TextLineMapping.Find(main.Lines, caret)];
        return new(line.Left * Scale.X, TextLineMapping.Position(line, caret) * Scale.Y);
    }

    public IEnumerable<FRect> Selection(int start, int end)
    {
        foreach (var column in main.Lines)
            foreach (var interval in TextLineMapping.Select(column, start, end))
                yield return new(column.Left * Scale.X, interval.Left * Scale.Y, main.ColumnWidth * Scale.X,
                    (interval.Right - interval.Left) * Scale.Y);
    }
}
