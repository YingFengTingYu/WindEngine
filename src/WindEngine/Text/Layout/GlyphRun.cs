using WindEngine.Text.HitTesting;
using WindEngine.Fonts;
using WindEngine.Text.Shaping;

namespace WindEngine.Text.Layout
{
    internal sealed class GlyphRun(TrueTypeFont font, string text, bool? rtl, ShapedLine[] shapes, FontLayer[] layers, float sx, float sy)
        : PreparedTextRun(font, text, rtl, Math.Max(0, shapes[font.LayoutLayer].Width * sx),
            new TextHitMap(shapes[font.LayoutLayer].Cells.Select(c => c with { Left = c.Left * sx, Right = c.Right * sx }),
                source: text, rightToLeft: rtl == true))
    {
        internal ShapedLine[] Shapes { get; } = shapes;
        internal FontLayer[] Layers { get; } = layers;
        internal bool[] EnabledLayers { get; } = font.EnabledLayers;
        internal int Ascent { get; } = font.Ascent;
        internal Vector2 Scale { get; } = new(sx, sy);
        internal override int PaintLayerCount => Layers.Length;
    }
}
