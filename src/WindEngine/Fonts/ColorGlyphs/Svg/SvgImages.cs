using WindEngine.Graphics.Imaging;
using System.Xml.Linq;
using Matrix = System.Numerics.Matrix3x2;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed class SvgImages
{
    internal sealed record Raster(FontBitmap Bitmap, Lazy<byte[]> Pixels)
    {
        private V4 Pixel(byte[] data, int x, int y)
        {
            int at = 4 * (y * Bitmap.Width + x);
            return new V4(data[at], data[at + 1], data[at + 2], data[at + 3]) / 255;
        }

        internal V4 Sample(V2 p, bool nearest)
        {
            var data = Pixels.Value;
            if (nearest) return Pixel(data, Math.Clamp((int)p.X, 0, Bitmap.Width - 1), Math.Clamp((int)p.Y, 0, Bitmap.Height - 1));
            p = V2.Clamp(p - new V2(.5f), V2.Zero, new V2(Bitmap.Width - 1, Bitmap.Height - 1));
            int x = (int)p.X, y = (int)p.Y, x1 = Math.Min(x + 1, Bitmap.Width - 1), y1 = Math.Min(y + 1, Bitmap.Height - 1);
            var top = V4.Lerp(Pixel(data, x, y), Pixel(data, x1, y), p.X - x);
            var bottom = V4.Lerp(Pixel(data, x, y1), Pixel(data, x1, y1), p.X - x);
            return V4.Lerp(top, bottom, p.Y - y);
        }
    }

    private Dictionary<string, Raster> images;

    internal Node Image(XElement element, Style style, V2 viewportSize)
    {
        string href = (string)element.Attribute("href") ?? (string)element.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
        if (string.IsNullOrWhiteSpace(href)) return null;
        var raster = EmbeddedRaster(href.Trim());
        var natural = new V2(raster.Bitmap.Width, raster.Bitmap.Height);
        var origin = new V2(Length((string)element.Attribute("x"), viewportSize.X), Length((string)element.Attribute("y"), viewportSize.Y));
        float? Dimension(string name, float total) => (string)element.Attribute(name) is { } value && value != "auto" ? Length(value, total) : null;
        float? w = Dimension("width", viewportSize.X), h = Dimension("height", viewportSize.Y);
        var size = new V2(w ?? (h ?? natural.Y) * natural.X / natural.Y, h ?? (w ?? natural.X) * natural.Y / natural.X);
        if (size.X <= 0 || size.Y <= 0) return null;
        var box = new Bounds(origin, origin + size);
        if (style.Visibility is "hidden" or "collapse") return new(Bounds.Empty, (_, _) => default, box);
        var transform = Fit(natural, size, (string)element.Attribute("preserveAspectRatio")) * Matrix.CreateTranslation(origin);
        if (!Matrix.Invert(transform, out var inverse)) return null;
        var ink = box.Intersect(new Bounds(V2.Zero, natural).Transform(transform));
        bool nearest = style.ImageRendering is "pixelated" or "crisp-edges" or "optimizeSpeed";
        return new(ink, (p, _) => ink.Contains(p) ? raster.Sample(V2.Transform(p, inverse), nearest) : default, box);
    }

    internal Raster EmbeddedRaster(string href)
    {
        images ??= new(StringComparer.Ordinal);
        if (images.TryGetValue(href, out var raster)) return raster;
        int comma = href.IndexOf(',');
        if (comma < 0) throw new Unsupported();
        var header = href.AsSpan(0, comma);
        bool png = header.Equals("data:image/png;base64", StringComparison.OrdinalIgnoreCase);
        if (!png && !header.Equals("data:image/jpeg;base64", StringComparison.OrdinalIgnoreCase)) throw new Unsupported();
        byte[] encoded;
        try { encoded = Convert.FromBase64String(href[(comma + 1)..]); }
        catch (FormatException) { throw new Unsupported(); }
        if (png ? encoded.Length < 8 || !encoded.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) :
            encoded.Length < 3 || encoded[0] != 255 || encoded[1] != 216 || encoded[2] != 255) throw new Unsupported();
        var bitmap = FontBitmap.FromImage(encoded);
        if (!bitmap.Exists) throw new Unsupported();
        images.Add(href, raster = new(bitmap, new Lazy<byte[]>(bitmap.Decode)));
        return raster;
    }
}
