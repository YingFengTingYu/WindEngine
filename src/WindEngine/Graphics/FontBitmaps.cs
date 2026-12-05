using StbImageSharp;

namespace WindEngine;

// A strike stores its own bearings and pixels per em. Layout advances still come from hmtx.
internal readonly record struct FontBitmap(ReadOnlyMemory<byte> Png, int Width, int Height, int Left, int Top, int PpemX, int PpemY)
{
    internal bool Exists => !Png.IsEmpty;

    internal void Paint(Span<byte> destination, int width, int height, int padding, bool smoothing)
    {
        using var stream = new ReadOnlyMemoryStream(Png);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        byte[] rgba = image.Data;
        for (int p = 0; p < rgba.Length; p += 4)
            for (int channel = 0; channel < 3; channel++)
                rgba[p + channel] = (byte)((rgba[p + channel] * rgba[p + 3] + 127) / 255);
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
    private readonly FontTable locations, images, cmap;
    internal FontBitmapStrikes(OpenTypeTables tables)
    {
        locations = tables["CBLC"];
        images = tables["CBDT"];
        var mappings = tables["cmap"];
        for (int i = 0; i < mappings.U16(2); i++)
        {
            int at = 4 + i * 8, platform = mappings.U16(at), encoding = mappings.U16(at + 2);
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            var sub = mappings.Slice(mappings.U32(at + 4));
            if (sub.U16(0) == 12) { cmap = sub; break; }
            if (sub.U16(0) == 4) cmap = sub;
        }
        if (cmap.Empty) throw new InvalidDataException("Bitmap font has no Unicode character map.");
    }

    internal int Glyph(int scalar)
    {
        if (cmap.U16(0) == 12)
        {
            int lo = 0, hi = cmap.U32(12);
            while (lo < hi)
            {
                int mid = (lo + hi) / 2, at = 16 + 12 * mid;
                int first = cmap.U32(at);
                if (scalar < first) hi = mid;
                else if (scalar > cmap.U32(at + 4)) lo = mid + 1;
                else return checked(cmap.U32(at + 8) + scalar - first);
            }
        }
        else if ((uint)scalar <= 0xffff)
        {
            int n = cmap.U16(6) / 2;
            for (int i = 0; i < n; i++)
            {
                if (scalar > cmap.U16(14 + 2 * i)) continue;
                int first = cmap.U16(16 + 2 * n + 2 * i);
                if (scalar < first) break;
                int delta = cmap.I16(16 + 4 * n + 2 * i), at = 16 + 6 * n + 2 * i, offset = cmap.U16(at);
                if (offset == 0) return (scalar + delta) & 0xffff;
                int glyph = cmap.U16(at + offset + 2 * (scalar - first));
                return glyph == 0 ? 0 : (glyph + delta) & 0xffff;
            }
        }
        return 0;
    }

    internal FontBitmap Find(int glyph, float pixels)
    {
        FontBitmap best = default;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < locations.U32(4); i++)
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
        return best;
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
