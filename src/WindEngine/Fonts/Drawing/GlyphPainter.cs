using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Fonts.Atlas;
using WindEngine.Fonts.Rasterization;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Shaping;

namespace WindEngine.Fonts.Drawing
{
    internal sealed class GlyphPainter(FontCache data)
    {
        internal void DrawGlyphRun(DrawingContext g, ReadOnlySpan<GlyphPosition> positions, float originX, float originY, Color tint, FRect clip,
            Transform2D? matrix, int radius, bool smoothing, bool blackOutline, float inset, bool usePalette = false, Vector2? scale = null,
            ReadOnlySpan<TextColorChange> colors = default, TextHitMap colorMap = null, ResolvedFontLayer style = null, bool rtl = false)
        {
            foreach (GlyphPosition position in BclCompat.ReadOnlyItems(positions))
            {
                GlyphMetrics metrics = position.Entry.Metrics;
                if (metrics.Width == 0 || metrics.Height == 0)
                {
                    continue;
                }

                var raster = RasterMetrics(position.Entry, metrics, radius, inset, matrix, scale);
                float sx = scale?.X ?? 1, sy = scale?.Y ?? 1;
                if (colors.IsEmpty) Paint(tint, clip);
                else
                {
                    for (int i = TextColorChange.Find(colors, position.Source); i < colors.Length; i++)
                    {
                        int end = i + 1 < colors.Length ? BclCompat.ReadAt(colors,i + 1).Start : int.MaxValue;
                        var partClip = TextColorChange.Clip(clip, originX, sx, rtl, colorMap,
                            position.Source, position.SourceEnd, BclCompat.ReadAt(colors,i).Start, end);
                        Color partColor = FontPainter.GetLayerColor(style, BclCompat.ReadAt(colors,i).Color);
                        if (inset > 0) partColor = new(255, 255, 255, partColor.Alpha);
                        if (partColor.Alpha != 0 && !partClip.IsEmpty()) Paint(partColor, partClip);
                        if (end >= position.SourceEnd) break;
                    }
                }

                void Paint(Color tint, FRect clip)
                {
                    float resolution = raster.Resolution;
                    AtlasGlyph glyph = data.Atlas.GetGlyph(raster.Entry, raster.Radius, smoothing, blackOutline, raster.Inset, usePalette, tint);
                    float gx = originX + (position.X + glyph.X / resolution) * sx;
                    float gy = originY + (position.Y + glyph.Y / resolution) * sy;
                    float width = glyph.Source.Width / resolution * sx;
                    float height = glyph.Source.Height / resolution * sy;
                    Color color = usePalette && metrics.HasColor ? new Color(255, 255, 255, tint.Alpha)
                        : usePalette && position.PaletteColor is { } palette
                        ? new Color(palette.Red, palette.Green, palette.Blue, palette.Alpha * tint.Alpha / 255) : tint;
                    if (position.Clockwise)
                    {
                        gx = originX + (position.X - (glyph.Y + glyph.Source.Height) / resolution) * sx;
                        gy = originY + (position.Y + glyph.X / resolution) * sy;
                        width = glyph.Source.Height / resolution * sx;
                        height = glyph.Source.Width / resolution * sy;
                    }
                    DrawGlyph(g, glyph, gx, gy, width, height, color, clip, matrix, smoothing, position.Clockwise);
                }
            }
        }

        internal (GlyphEntry Entry, int Radius, float Inset, float Resolution) RasterMetrics(GlyphEntry index, GlyphMetrics metrics, int radius, float inset, Transform2D? matrix = null, Vector2? scale = null)
        {
            float xZoom = Math.Abs(scale?.X ?? 1), yZoom = Math.Abs(scale?.Y ?? 1);
            if (matrix is { } m)
            {
                xZoom *= BclCompat.Hypot(m.M00, m.M10);
                yZoom *= BclCompat.Hypot(m.M01, m.M11);
            }
            float zoom = metrics.Bitmap.Exists ? 1 : Math.Clamp(MathF.Ceiling(Math.Max(xZoom, yZoom)), 1, 16);
            int pad = 2 * (radius + GlyphRasterizer.GetInsetPadding(inset));
            zoom = Math.Min(zoom, Math.Min((data.Atlas.AtlasWidthLimit - 6f) / (metrics.Width + pad + 1),
                (data.Atlas.AtlasHeightLimit - 6f) / (metrics.Height + pad + 1)));
            if (zoom == 1) return (index, radius, inset, FontCache.Resolution);
            return (data.Metrics.Get(metrics.Face, metrics.GlyphId, metrics.Pixels * zoom, metrics.Presentation,
                    metrics.BitmapPixels, metrics.VerticalBitmap),
                (int)MathF.Round(radius * zoom), inset * zoom, FontCache.Resolution * zoom);
        }

        private static void DrawGlyph(DrawingContext g, AtlasGlyph glyph, float x, float y, float width, float height, Color color, FRect clip, Transform2D? matrix, bool smoothing, bool clockwise)
        {
            float u = (float)glyph.Source.X / glyph.Image.TextureWidth;
            float v = (float)glyph.Source.Y / glyph.Image.TextureHeight;
            float u2 = (float)(glyph.Source.X + glyph.Source.Width) / glyph.Image.TextureWidth;
            float v2 = (float)(glyph.Source.Y + glyph.Source.Height) / glyph.Image.TextureHeight;
            Span<TriVertex> vertices = stackalloc TriVertex[4];
            vertices[0] = MakeVertex(x, y, u, clockwise ? v2 : v, color, matrix);
            vertices[1] = MakeVertex(x + width, y, clockwise ? u : u2, v, color, matrix);
            vertices[2] = MakeVertex(x, y + height, clockwise ? u2 : u, v2, color, matrix);
            vertices[3] = MakeVertex(x + width, y + height, u2, clockwise ? v : v2, color, matrix);
            g.DrawTexturedQuad(glyph.Image, vertices, color, (int)g.DrawMode, 0f, 0f, smoothing, clip);
        }

        private static TriVertex MakeVertex(float x, float y, float u, float v, Color color, Transform2D? matrix)
        {
            Vector2 position = new(x, y);
            if (matrix.HasValue)
            {
                position = matrix.Value.Transform(position);
            }

            return new TriVertex(position.X, position.Y, u, v, color.ToInt());
        }
    }
}
