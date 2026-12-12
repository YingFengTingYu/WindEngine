using WindEngine.Fonts.ColorGlyphs;

namespace WindEngine.Fonts.Rasterization
{
    internal enum GlyphPresentation { Default, Text, Outline }

    internal readonly record struct GlyphMetrics(FontFace Face, int GlyphId, float Pixels, float Scale, float Advance, int X, int Y, int Width, int Height, FontBitmap Bitmap = default, IFontGlyphPaint Paint = null)
    {
        internal bool HasColor => Bitmap.HasColor || Paint != null;
        internal float BitmapPixels { get; init; }
        internal GlyphPresentation Presentation { get; init; }
        internal bool VerticalBitmap { get; init; }

        // The two bearings locate the same pixel from different origins.
        internal (float X, float Y)? BitmapVerticalOrigin => Bitmap.HorizontalBearing is { } bearing
            ? ((MathF.Round(bearing.Left * (Pixels / Bitmap.PpemX)) - X) / Scale,
                (Y - MathF.Round(bearing.Top * (Pixels / Bitmap.PpemY))) / Scale)
            : null;
    }
}
