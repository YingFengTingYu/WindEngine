using WindEngine.Graphics.Drawing;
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

        internal override void Draw(DrawingContext g, float x, float baseline, Color color, float scaleX = 1, float scaleY = 1) =>
            DrawLayer(g, x, baseline, color, -1, scaleX, scaleY);

        internal override void DrawLayer(DrawingContext g, float x, float baseline, Color color, int layer, float scaleX = 1, float scaleY = 1) =>
            font.Painter.DrawPreparedText(g, x + g.TransX, baseline + g.TransY, this, color, new(Scale.X * scaleX, Scale.Y * scaleY), layer);

        internal override void DrawColored(DrawingContext g, float x, float baseline, ReadOnlySpan<TextColorChange> colors) =>
            DrawColoredLayer(g, x, baseline, colors, -1);

        internal override void DrawColoredLayer(DrawingContext g, float x, float baseline, ReadOnlySpan<TextColorChange> colors, int layer) =>
            font.Painter.DrawPreparedText(g, x + g.TransX, baseline + g.TransY, this, colors[0].Color, Scale, layer, colors);
    }
}
