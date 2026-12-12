using WindEngine.Graphics.Drawing;
using System.Buffers;

namespace WindEngine.Fonts.Rasterization
{
    internal static class GlyphRasterizer
    {
        internal static int GetInsetPadding(float inset)
        {
            return inset > 0f ? (int)MathF.Ceiling(inset * FontCache.Resolution + 1.5f) : 0;
        }

        internal static void RasterizeGlyph(in GlyphMetrics glyph, int radius, bool smoothing, bool blackOutline, Span<byte> output, int insetPadding = 0, bool intrinsicColor = true, Color foreground = default)
        {
            int padding = radius + insetPadding;
            int width = glyph.Width + padding * 2;
            int height = glyph.Height + padding * 2;
            bool painted = glyph.Bitmap.Exists || glyph.Paint != null;
            if (painted)
            {
                if (glyph.Paint != null) glyph.Paint.Render(glyph, output, padding, foreground);
                else glyph.Face.PaintBitmap(glyph, output, padding, smoothing);
                if ((intrinsicColor || !glyph.HasColor) && radius == 0 && insetPadding == 0) return;
            }
            byte[] alphaBuffer = ArrayPool<byte>.Shared.Rent(checked(width * height));
            try
            {
                Span<byte> alpha = alphaBuffer.AsSpan(0, width * height);
                if (painted)
                {
                    for (int i = 0; i < alpha.Length; i++) alpha[i] = output[4 * i + 3];
                }
                else
                {
                    alpha.Clear();
                    glyph.Face.Rasterize(glyph, alpha, width, padding);
                }
                int radiusSquared = radius * radius;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int fill = alpha[y * width + x];
                        int expanded = fill;
                        for (int dy = -radius; dy <= radius && expanded < 255; dy++)
                        {
                            int sourceY = y + dy;
                            if (sourceY < 0 || sourceY >= height)
                            {
                                continue;
                            }

                            for (int dx = -radius; dx <= radius && expanded < 255; dx++)
                            {
                                int sourceX = x + dx;
                                if (sourceX >= 0 && sourceX < width && dx * dx + dy * dy <= radiusSquared)
                                {
                                    expanded = Math.Max(expanded, alpha[sourceY * width + sourceX]);
                                }
                            }
                        }

                        int opacity = blackOutline ? fill + ((255 - fill) * expanded + 127) / 255 : expanded;
                        int color = blackOutline ? fill : opacity;
                        if (!smoothing && !(glyph.HasColor && intrinsicColor) && !glyph.Bitmap.StrikeAdvance.HasValue)
                        {
                            opacity = opacity >= 128 ? 255 : 0;
                            color = blackOutline ? (fill >= 128 ? 255 : 0) : opacity;
                        }

                        int index = (y * width + x) * 4;
                        if (!glyph.HasColor || !intrinsicColor)
                            output[index] = output[index + 1] = output[index + 2] = (byte)color;
                        output[index + 3] = (byte)opacity;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(alphaBuffer);
            }
        }

    }
}
