using WindEngine.Graphics.Drawing;
using System.Globalization;
using System.Xml.Linq;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using Matrix = System.Numerics.Matrix3x2;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgStyleResolver;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed class SvgGlyphPaint(Node root, bool usesForeground) : IFontGlyphPaint
{
    public bool UsesForeground { get; } = usesForeground;

    internal static SvgGlyphPaint Create(XElement document, XElement selected, Dictionary<string, XElement> ids, int em, OpenTypeTables tables = null)
    {
        StyleSheet sheet = null;
        return Create(document, selected, ids, em, tables, ref sheet);
    }

    internal static SvgGlyphPaint Create(XElement document, XElement selected, Dictionary<string, XElement> ids, int em,
        OpenTypeTables tables, ref StyleSheet sheet)
    {
        try
        {
            var scene = new SvgSceneBuilder(document, selected, ids, em, sheet ??= new(document), tables);
            return new(scene.Root, scene.UsesForeground);
        }
        catch (Unsupported) { return null; }
    }

    internal GlyphMetrics Metrics(FontFace face, int glyph, float pixels, float scale)
    {
        var bounds = root?.Box ?? default;
        if (!bounds.HasArea) bounds = default;
        int x = checked((int)MathF.Floor(bounds.Min.X * scale)), y = checked((int)MathF.Floor(bounds.Min.Y * scale));
        int w = checked((int)MathF.Ceiling(bounds.Max.X * scale) - x), h = checked((int)MathF.Ceiling(bounds.Max.Y * scale) - y);
        return new(face, glyph, pixels, scale, face.Tables.Advance(glyph) * scale, x, y, w, h, Paint: this);
    }

    public void Render(in GlyphMetrics glyph, Span<byte> output, int padding, Color foreground)
    {
        output.Clear();
        if (root == null) return;
        var color = new V4(foreground.Red, foreground.Green, foreground.Blue, 255) / 255f;
        for (int y = 0; y < glyph.Height; y++)
        for (int x = 0; x < glyph.Width; x++)
        {
            V4 sum = default;
            for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
            {
                var p = new V2(glyph.X + x + (i + .5f) / 4, glyph.Y + y + (j + .5f) / 4) / glyph.Scale;
                sum += root.Sample(p, color);
            }
            int at = 4 * ((y + padding) * (glyph.Width + 2 * padding) + x + padding);
            for (int c = 0; c < 4; c++) output[at + c] = (byte)Math.Clamp((int)MathF.Round(BclCompat.Component(sum, c) * (255f / 16)), 0, 255);
        }
    }
}
