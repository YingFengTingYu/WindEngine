using WindEngine.Graphics.Drawing;
using WindEngine.Fonts.Rasterization;

namespace WindEngine.Fonts.ColorGlyphs;

internal interface IFontGlyphPaint
{
    bool UsesForeground { get; }
    void Render(in GlyphMetrics glyph, Span<byte> output, int padding, Color foreground);
}
