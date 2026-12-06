using StbImageSharp;

namespace WindEngine;

// A strike stores its own bearings and pixels per em.
internal readonly record struct FontBitmap(ReadOnlyMemory<byte> ImageBytes, int Width, int Height, int Left, int Top,
    int PpemX, int PpemY, bool RelativeToOutline = false, TiffGlyphImage Tiff = null,
    ReadOnlyMemory<byte> Coverage = default, int? StrikeAdvance = null, bool VerticalPlacement = false,
    (int Width, int Height)? ScaledSize = null, WeakReference<byte[]> Decoded = null)
{
    internal bool HasColor => !ImageBytes.IsEmpty;
    internal bool Exists => HasColor || StrikeAdvance.HasValue;

    internal static FontBitmap FromImage(ReadOnlyMemory<byte> bytes)
    {
        using var stream = new ReadOnlyMemoryStream(bytes);
        if (ImageInfo.FromStream(stream) is not { Width: > 0, Height: > 0 } info ||
            (long)info.Width * info.Height > 16 * 1024 * 1024) return default;
        return new(bytes, info.Width, info.Height, 0, 0, 0, 0);
    }

    internal byte[] Decode()
    {
        if (Decoded?.TryGetTarget(out var cached) == true) return cached;
        if (StrikeAdvance.HasValue)
        {
            var coverage = Coverage.Span;
            var pixels = new byte[4 * coverage.Length];
            for (int i = 0; i < coverage.Length; i++)
                pixels.AsSpan(4 * i, 4).Fill(coverage[i]);
            return pixels;
        }
        if (Tiff != null) return Tiff.Decode();
        using var stream = new ReadOnlyMemoryStream(ImageBytes);
        var rgba = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha).Data;
        for (int p = 0; p < rgba.Length; p += 4)
            for (int channel = 0; channel < 3; channel++)
                rgba[p + channel] = (byte)((rgba[p + channel] * rgba[p + 3] + 127) / 255);
        return rgba;
    }

    internal void Paint(Span<byte> destination, int width, int height, int padding, bool smoothing)
    {
        var rgba = Decode();
        // Replicate native grayscale samples in the oversampled atlas. The draw
        // sampler applies smoothing when the finished text is transformed.
        smoothing &= HasColor;
        destination.Clear();
        for (int y = 0; y < height; y++)
        {
            float sy = SourceCoordinate(y, height, Height, ScaledSize?.Height);
            int y0 = smoothing ? (int)sy : (int)MathF.Round(sy), y1 = Math.Min(y0 + 1, Height - 1);
            float ty = smoothing ? sy - y0 : 0;
            for (int x = 0; x < width; x++)
            {
                float sx = SourceCoordinate(x, width, Width, ScaledSize?.Width);
                int x0 = smoothing ? (int)sx : (int)MathF.Round(sx), x1 = Math.Min(x0 + 1, Width - 1);
                float tx = smoothing ? sx - x0 : 0;
                int dst = 4 * ((y + padding) * (width + 2 * padding) + x + padding);
                for (int c = 0; c < 4; c++)
                {
                    float top = float.Lerp(rgba[4 * (y0 * Width + x0) + c], rgba[4 * (y0 * Width + x1) + c], tx);
                    float bottom = float.Lerp(rgba[4 * (y1 * Width + x0) + c], rgba[4 * (y1 * Width + x1) + c], tx);
                    destination[dst + c] = (byte)MathF.Round(float.Lerp(top, bottom, ty));
                }
            }
        }
    }

    private static float SourceCoordinate(int pixel, int rasterSize, int sourceSize, int? scaledSize)
    {
        if (scaledSize is int target)
        {
            // Scale to the EBSC pixel grid, then sample that grid into the atlas.
            pixel = (int)((pixel + 0.5f) * target / rasterSize);
            rasterSize = target;
        }
        return Math.Clamp((pixel + 0.5f) * sourceSize / rasterSize - 0.5f, 0, sourceSize - 1);
    }
}

internal sealed class FontBitmapStrikes
{
    private readonly FontTable locations, images, sbix;
    private readonly int glyphCount;
    private Dictionary<ReadOnlyMemory<byte>, WeakReference<byte[]>> checkedImages;
    internal EmbeddedBitmapStrikes Embedded { get; }
    internal bool HasColor => !locations.Empty && !images.Empty || !sbix.Empty;
    internal bool DrawOutlines => sbix.Length >= 4 && (sbix.U16(2) & 2) != 0;
    internal FontBitmapStrikes(OpenTypeTables tables)
    {
        locations = tables["CBLC"];
        images = tables["CBDT"];
        sbix = tables["sbix"];
        glyphCount = tables["maxp"].U16(4);
        Embedded = new(tables["EBLC"], tables["EBDT"], tables["EBSC"], glyphCount);
    }

    internal FontBitmap Find(int glyph, float pixels)
    {
        FontBitmap best = default;
        float distance = float.PositiveInfinity;
        int count = locations.Length < 8 || images.Length < 4 ? 0 :
            (int)Math.Min(locations.Tag(4), (uint)((locations.Length - 8) / 48));
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 48;
            int x = locations.U8(at + 44), y = locations.U8(at + 45);
            float difference = Math.Abs(y - pixels);
            if (x == 0 || y == 0 || difference > distance || (difference == distance && y <= best.PpemY)
                || glyph < locations.U16(at + 40) || glyph > locations.U16(at + 42)) continue;
            var list = BitmapGlyphIndex.List(locations, at, out int subtables);
            var candidate = ReadColor(BitmapGlyphIndex.Find(list, subtables, images, glyph), x, y);
            if (candidate.Exists) { best = candidate; distance = difference; }
        }
        if (sbix.Length < 8 || sbix.U16(0) != 1 || (uint)glyph >= glyphCount) return best;
        uint strikeCount = sbix.Tag(4);
        if (strikeCount > (uint)((sbix.Length - 8) / 4)) return best;
        int strikes = (int)strikeCount;
        for (int i = 0; i < strikes; i++)
        {
            uint start = sbix.Tag(8 + 4 * i), end = i + 1 == strikes ? (uint)sbix.Length : sbix.Tag(12 + 4 * i);
            if (start < 8 + 4 * strikes || end > sbix.Length || start > end || end - start < 8 + 4 * glyphCount) continue;
            var strike = new FontTable(sbix.Bytes.Slice((int)start, (int)(end - start)));
            int ppem = strike.U16(0);
            float difference = Math.Abs(ppem - pixels);
            if (ppem == 0 || difference > distance || difference == distance && ppem <= best.PpemY) continue;
            var bitmap = ReadSbix(strike, glyph, ppem);
            if (bitmap.Exists) { best = bitmap; distance = difference; }
        }
        return best;
    }

    private FontBitmap ReadSbix(FontTable strike, int glyph, int ppem)
    {
        int left = 0, bottom = 0;
        HashSet<int> duplicates = null;
        while ((uint)glyph < glyphCount)
        {
            uint start = strike.Tag(4 + 4 * glyph), end = strike.Tag(8 + 4 * glyph);
            if (start < 8 + 4 * glyphCount || end > strike.Length || start > end || end - start < 8) return default;
            var data = new FontTable(strike.Bytes.Slice((int)start, (int)(end - start)));
            if (duplicates == null) { left = data.I16(0); bottom = data.I16(2); }
            uint type = data.Tag(4);
            if (type == OpenTypeTables.Tag("dupe"))
            {
                if (data.Length < 10) return default;
                duplicates ??= [];
                if (!duplicates.Add(glyph)) return default;
                glyph = data.U16(8);
                continue;
            }
            var image = data.Bytes[8..];
            try
            {
                FontBitmap bitmap;
                if (type == OpenTypeTables.Tag("tiff"))
                {
                    var tiff = TiffGlyphImage.Open(image);
                    bitmap = tiff == null ? default : new(image, tiff.Width, tiff.Height, 0, 0, 0, 0, Tiff: tiff);
                }
                else if (type == OpenTypeTables.Tag("png ") || type == OpenTypeTables.Tag("jpg "))
                    bitmap = FontBitmap.FromImage(image);
                else return default;
                bitmap = ValidateImage(bitmap);
                return bitmap.Exists ? bitmap with { Left = left, Top = -bottom - bitmap.Height, PpemX = ppem, PpemY = ppem, RelativeToOutline = true } : default;
            }
            catch (Exception error) when (InvalidImage(error)) { return default; }
        }
        return default;
    }

    private FontBitmap ReadColor(BitmapGlyphLocation glyph, int x, int y)
    {
        int kind = glyph.Format;
        if (kind is not (17 or 18 or 19) || kind == 19 && glyph.SharedMetrics.Empty) return default;
        var data = glyph.Data;
        var metrics = kind == 19 ? glyph.SharedMetrics : data;
        int lengthOffset = kind switch { 17 => 5, 18 => 8, _ => 0 };
        if (data.Length < lengthOffset + 4) return default;
        uint length = data.Tag(lengthOffset);
        if (length < 33 || length > data.Length - lengthOffset - 4) return default;
        var png = new FontTable(data.Bytes.Slice(lengthOffset + 4, (int)length));
        int height = metrics.U8(0), width = metrics.U8(1);
        if (png.Tag(0) != 0x89504e47 || png.Tag(4) != 0x0d0a1a0a || png.Tag(12) != 0x49484452
            || width == 0 || height == 0 || png.Tag(16) != width || png.Tag(20) != height) return default;
        return ValidateImage(new(png.Bytes, width, height, (sbyte)metrics.U8(2), -(sbyte)metrics.U8(3), x, y));
    }

    private FontBitmap ValidateImage(FontBitmap bitmap)
    {
        if (!bitmap.Exists) return default;
        // Face selection and layout precede drawing. Validate encoded pixels here so
        // a corrupt strike cannot reserve color or ink that the renderer cannot draw.
        checkedImages ??= [];
        if (!checkedImages.TryGetValue(bitmap.ImageBytes, out var decoded))
        {
            try
            {
                byte[] pixels = bitmap.Decode();
                if (pixels.Length == 4 * bitmap.Width * bitmap.Height) decoded = new(pixels);
            }
            catch (Exception error) when (InvalidImage(error)) { }
            if (checkedImages.Count >= 8192) checkedImages.Clear();
            checkedImages.Add(bitmap.ImageBytes, decoded);
        }
        return decoded != null ? bitmap with { Decoded = decoded } : default;
    }

    private static bool InvalidImage(Exception error) => error is InvalidDataException or InvalidOperationException or
        ArgumentException or OverflowException or IndexOutOfRangeException or EndOfStreamException;
}
