using StbImageSharp;

namespace WindEngine;

// A strike stores its own bearings and pixels per em. Layout advances still come from hmtx.
internal readonly record struct FontBitmap(ReadOnlyMemory<byte> ImageBytes, int Width, int Height, int Left, int Top,
    int PpemX, int PpemY, bool RelativeToOutline = false, TiffGlyphImage Tiff = null)
{
    internal bool Exists => !ImageBytes.IsEmpty;

    internal static FontBitmap FromImage(ReadOnlyMemory<byte> bytes)
    {
        using var stream = new ReadOnlyMemoryStream(bytes);
        if (ImageInfo.FromStream(stream) is not { Width: > 0, Height: > 0 } info ||
            (long)info.Width * info.Height > 16 * 1024 * 1024) return default;
        return new(bytes, info.Width, info.Height, 0, 0, 0, 0);
    }

    internal byte[] Decode()
    {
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
        destination.Clear();
        for (int y = 0; y < height; y++)
        {
            float sy = Math.Clamp((y + 0.5f) * Height / height - 0.5f, 0, Height - 1);
            int y0 = smoothing ? (int)sy : (int)MathF.Round(sy), y1 = Math.Min(y0 + 1, Height - 1);
            float ty = smoothing ? sy - y0 : 0;
            for (int x = 0; x < width; x++)
            {
                float sx = Math.Clamp((x + 0.5f) * Width / width - 0.5f, 0, Width - 1);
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
}

internal sealed class FontBitmapStrikes
{
    private readonly FontTable locations, images, sbix;
    private readonly int glyphCount;
    internal bool DrawOutlines => !sbix.Empty && (sbix.U16(2) & 2) != 0;
    internal FontBitmapStrikes(OpenTypeTables tables)
    {
        locations = tables["CBLC"];
        images = tables["CBDT"];
        sbix = tables["sbix"];
        glyphCount = tables["maxp"].U16(4);
    }

    internal FontBitmap Find(int glyph, float pixels)
    {
        FontBitmap best = default;
        float distance = float.PositiveInfinity;
        int count = locations.Empty || images.Empty ? 0 : locations.U32(4);
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 48;
            int x = locations.U8(at + 44), y = locations.U8(at + 45);
            float difference = Math.Abs(y - pixels);
            if (x == 0 || y == 0 || difference > distance || (difference == distance && y <= best.PpemY)
                || glyph < locations.U16(at + 40) || glyph > locations.U16(at + 42)) continue;
            int list = locations.U32(at);
            for (int j = 0; j < locations.U32(at + 8); j++)
            {
                int entry = list + 8 * j, first = locations.U16(entry);
                if (glyph < first) break;
                if (glyph > locations.U16(entry + 2)) continue;
                var index = locations.Slice(checked(list + locations.U32(entry + 4)));
                var candidate = Read(index, glyph, first, x, y);
                if (candidate.Exists) { best = candidate; distance = difference; }
                break;
            }
        }
        if (sbix.Empty || sbix.U16(0) != 1 || (uint)glyph >= glyphCount) return best;
        int strikes = sbix.U32(4);
        for (int i = 0; i < strikes; i++)
        {
            int start = sbix.U32(8 + 4 * i), end = i + 1 == strikes ? sbix.Length : sbix.U32(12 + 4 * i);
            var strike = new FontTable(sbix.Bytes.Slice(start, end - start));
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
            int start = strike.U32(4 + 4 * glyph), end = strike.U32(8 + 4 * glyph);
            if (start == end) return default;
            var data = new FontTable(strike.Bytes.Slice(start, end - start));
            if (duplicates == null) { left = data.I16(0); bottom = data.I16(2); }
            uint type = data.Tag(4);
            if (type == OpenTypeTables.Tag("dupe"))
            {
                duplicates ??= [];
                if (!duplicates.Add(glyph)) return default;
                glyph = data.U16(8);
                continue;
            }
            var image = data.Bytes[8..];
            if (type == OpenTypeTables.Tag("tiff"))
            {
                var tiff = TiffGlyphImage.Open(image);
                return tiff == null ? default : new(image, tiff.Width, tiff.Height, left, -bottom - tiff.Height, ppem, ppem, RelativeToOutline: true, Tiff: tiff);
            }
            if (type != OpenTypeTables.Tag("png ") && type != OpenTypeTables.Tag("jpg ")) return default;
            var bitmap = FontBitmap.FromImage(image);
            return bitmap.Exists ? bitmap with { Left = left, Top = -bottom - bitmap.Height, PpemX = ppem, PpemY = ppem, RelativeToOutline = true } : default;
        }
        return default;
    }

    private FontBitmap Read(FontTable index, int glyph, int first, int x, int y)
    {
        int format = index.U16(0), kind = index.U16(2), slot = glyph - first;
        if (kind is not (17 or 18 or 19)) return default;
        int start, end;
        if (format is 1 or 3)
        {
            int Offset(int n) => format == 1 ? index.U32(8 + 4 * n) : index.U16(8 + 2 * n);
            start = Offset(slot);
            end = Offset(slot + 1);
        }
        else if (format is 2 or 4 or 5)
        {
            if (format != 2)
            {
                int count = index.U32(format == 4 ? 8 : 20), records = format == 4 ? 12 : 24, stride = format == 4 ? 4 : 2;
                int lo = 0, hi = count;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (index.U16(records + stride * mid) < glyph) lo = mid + 1;
                    else hi = mid;
                }
                if (lo == count || index.U16(records + stride * lo) != glyph) return default;
                slot = lo;
            }
            start = format == 4 ? index.U16(14 + 4 * slot) : checked(slot * index.U32(8));
            end = format == 4 ? index.U16(18 + 4 * slot) : checked(start + index.U32(8));
        }
        else return default;

        if (end <= start) return default;
        var data = new FontTable(images.Bytes.Slice(checked(index.U32(4) + start), end - start));
        if (kind == 19 && format is not (2 or 5)) return default;
        var metrics = kind == 19 ? index.Slice(12) : data;
        int lengthOffset = kind switch { 17 => 5, 18 => 8, _ => 0 };
        var png = new FontTable(data.Bytes.Slice(lengthOffset + 4, data.U32(lengthOffset)));
        int height = metrics.U8(0), width = metrics.U8(1);
        if (png.Length < 33 || png.Tag(0) != 0x89504e47 || png.Tag(4) != 0x0d0a1a0a || png.Tag(12) != 0x49484452
            || width == 0 || height == 0 || png.U32(16) != width || png.U32(20) != height)
            throw new InvalidDataException("Invalid embedded glyph PNG dimensions or header.");
        return new(png.Bytes, width, height, (sbyte)metrics.U8(2), -(sbyte)metrics.U8(3), x, y);
    }
}
