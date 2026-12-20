using WindEngine.Graphics.Drawing;
using WindEngine.Fonts;
using WindEngine.UI.Controls;

namespace WindEngine.UI.Styling;

/// <summary>Fonts and colors used by the engine's Markdown reader. Fonts and images remain owned by the caller.</summary>
public sealed record UiMarkdownStyle
{
    public Font? Font { get; init; }
    public Font? HeadingFont { get; init; }
    public Font? StrongFont { get; init; }
    public Font? EmphasisFont { get; init; }
    public Font? CodeFont { get; init; }
    public Color TextColor { get; init; } = Color.White;
    public Color EmphasisColor { get; init; } = new(226, 210, 174);
    public Color LinkColor { get; init; } = new(112, 191, 255);
    public Color ActiveLinkColor { get; init; } = new(255, 228, 145);
    public Color CodeBackground { get; init; } = new(55, 59, 66);
    public Color SelectionColor { get; init; } = new(62, 111, 168, 200);
    public Color RuleColor { get; init; } = new(125, 132, 141);

    internal Font SelectFont(UiMarkdownDocument.Face face, int heading)
    {
        if ((face & UiMarkdownDocument.Face.Code) != 0) return CodeFont ?? Font;
        if (heading > 0 && HeadingFont != null) return HeadingFont;
        if ((heading > 0 || (face & UiMarkdownDocument.Face.Strong) != 0) && StrongFont != null) return StrongFont;
        if ((face & UiMarkdownDocument.Face.Emphasis) != 0 && EmphasisFont != null) return EmphasisFont;
        return Font;
    }
}
