namespace WindEngine;

internal interface IFontGlyphPaint
{
    bool UsesForeground { get; }
    void Render(in GlyphMetrics glyph, Span<byte> output, int padding, Color foreground);
}
