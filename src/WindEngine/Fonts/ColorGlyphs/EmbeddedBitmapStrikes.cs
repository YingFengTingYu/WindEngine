using WindEngine.Fonts.OpenType;

namespace WindEngine.Fonts.ColorGlyphs;

internal readonly record struct BitmapGlyphLocation(int Format, FontTable Data, FontTable SharedMetrics)
{
    internal static bool IsUncompressed(int format) => format is 1 or 2 or 5 or 6 or 7 or 8 or 9;
    internal int MetricSize => Format switch { 1 or 2 or 8 or 17 => 5, 6 or 7 or 9 or 18 => 8, _ => 0 };

    internal BitmapGlyphMetrics ReadMetrics(bool smallVertical)
    {
        int size = MetricSize;
        var metrics = size == 0 ? SharedMetrics : Data;
        if (metrics.Length < (size == 0 ? 8 : size)) return default;

        bool verticalOnly = size == 5 && smallVertical;
        BitmapPlacement? horizontal = verticalOnly ? null : new((sbyte)metrics.U8(2), -(sbyte)metrics.U8(3), metrics.U8(4));
        BitmapPlacement? vertical = size != 5
            ? new((sbyte)metrics.U8(5), (sbyte)metrics.U8(6), metrics.U8(7))
            : verticalOnly ? new((sbyte)metrics.U8(3), (sbyte)metrics.U8(2), metrics.U8(4)) : null;
        return new(metrics.U8(1), metrics.U8(0), horizontal, vertical);
    }

    internal static bool TryReadComponents(int format, FontTable data, out FontTable components)
    {
        components = default;
        int header = format == 8 ? 3 : 2;
        if (data.Length < header) return false;
        int length = 4 * data.U16(header - 2);
        if (header + length > data.Length) return false;
        components = new(data.Bytes.Slice(header, length));
        return true;
    }
}

// EBLC and CBLC share the same five index formats.
internal static class BitmapGlyphIndex
{
    internal static BitmapGlyphLocation Find(FontTable list, int count, FontTable images, int glyph)
    {
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            int entry = 8 * mid, first = list.U16(entry);
            if (glyph < first) hi = mid;
            else if (glyph > list.U16(entry + 2)) lo = mid + 1;
            else
            {
                var index = Subtable(list, count, entry);
                return index.Empty ? default : Read(index, images, glyph, first, list.U16(entry + 2));
            }
        }
        return default;
    }

    internal static IEnumerable<int> Formats(FontTable list, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var index = Subtable(list, count, 8 * i);
            if (!index.Empty) yield return index.U16(2);
        }
    }

    private static FontTable Subtable(FontTable list, int count, int entry)
    {
        uint offset = list.Tag(entry + 4);
        return offset < 8u * count || offset + 8UL > (uint)list.Length ? default : list.Slice((int)offset);
    }

    internal static FontTable List(FontTable locations, int strikeOffset, out int count)
    {
        count = 0;
        uint start = locations.Tag(strikeOffset), length = locations.Tag(strikeOffset + 4);
        uint subtableCount = locations.Tag(strikeOffset + 8);
        if (start + (ulong)length > (uint)locations.Length || 8UL * subtableCount > length) return default;
        count = (int)subtableCount;
        return new(locations.Bytes.Slice((int)start, (int)length));
    }

    private static BitmapGlyphLocation Read(FontTable index, FontTable images, int glyph, int first, int last)
    {
        int format = index.U16(0), slot = glyph - first;
        long start, end;
        FontTable sharedMetrics = default;
        switch (format)
        {
            case 1:
            case 3:
                int size = format == 1 ? 4 : 2;
                if (8 + size * (last - first + 2) > index.Length) return default;
                int offset = 8 + size * slot;
                start = format == 1 ? index.Tag(offset) : index.U16(offset);
                end = format == 1 ? index.Tag(offset + size) : index.U16(offset + size);
                break;
            case 4:
                slot = FindSparseGlyph(index, glyph, 12, 4);
                if (slot < 0) return default;
                start = index.U16(14 + 4 * slot);
                end = index.U16(18 + 4 * slot);
                break;
            case 2:
            case 5:
                if (index.Length < 20) return default;
                if (format == 5)
                {
                    slot = FindSparseGlyph(index, glyph, 24, 2);
                    if (slot < 0) return default;
                }
                long imageSize = index.Tag(8);
                start = slot * imageSize;
                end = start + imageSize;
                sharedMetrics = new(index.Bytes.Slice(12, 8));
                break;
            default:
                return default;
        }

        long dataStart = index.Tag(4) + start, dataEnd = index.Tag(4) + end;
        if (dataStart < 4 || dataEnd > images.Length || dataEnd < dataStart ||
            dataEnd == dataStart && sharedMetrics.Empty) return default;
        return new(index.U16(2), new(images.Bytes.Slice((int)dataStart, (int)(dataEnd - dataStart))), sharedMetrics);
    }

    private static int FindSparseGlyph(FontTable index, int glyph, int start, int size)
    {
        if (index.Length < start) return -1;
        uint count = index.Tag(start - 4);
        int sentinel = size == 4 ? 1 : 0;
        if (count + (ulong)sentinel > (uint)((index.Length - start) / size)) return -1;
        int lo = 0, hi = (int)count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2, id = index.U16(start + size * mid);
            if (glyph == id) return mid;
            if (glyph < id) hi = mid;
            else lo = mid + 1;
        }
        return -1;
    }
}

internal readonly record struct BitmapPlacement(int Left, int Top, int Advance);
internal readonly record struct BitmapGlyphMetrics(int Width, int Height, BitmapPlacement? Horizontal, BitmapPlacement? Vertical)
{
    internal BitmapPlacement? ForDirection(bool vertical) => vertical ? Vertical ?? Horizontal : Horizontal;
    internal (int Left, int Top)? HorizontalBearingForVertical(bool vertical) =>
        vertical && Vertical.HasValue && Horizontal is { } bearing ? (bearing.Left, bearing.Top) : null;
}
internal readonly record struct BitmapLineMetrics(int Ppem, int Ascent, int Height, int ColumnWidth);

// EBDT coverage is packed most-significant-bit first. Composite offsets are relative
// to the parent's top-left pixel and use the same strike as the parent.
internal readonly struct EmbeddedBitmapStrikes(FontTable locations, FontTable images, FontTable scales, int glyphCount)
{
    internal bool Exists => locations.Length >= 8 && images.Length >= 4 &&
        locations.Tag(0) == 0x00020000 && images.Tag(0) == 0x00020000;

    private readonly record struct Strike(FontTable List, int Count, int Depth, bool SmallVertical);
    private readonly record struct Glyph(int Format, FontTable Data, BitmapGlyphMetrics Metrics)
    {
        internal bool Composite => Format is 8 or 9;
        internal int Width => Metrics.Width;
        internal int Height => Metrics.Height;
    }

    private int StrikeCount =>
        Exists && locations.Tag(4) <= (uint)((locations.Length - 8) / 48) ? (int)locations.Tag(4) : 0;

    private int ScaleCount =>
        scales.Length >= 8 && scales.Tag(0) == 0x00020000 && scales.Tag(4) <= (uint)((scales.Length - 8) / 28)
            ? (int)scales.Tag(4) : 0;

    // Font sizes are specified by a single em size for both axes. The physical
    // strike that supplies the bitmap can have different x and y resolutions.
    private FontTable ScaleRecord(int index, int target)
    {
        int at = 8 + 28 * index;
        return scales.U8(at + 24) == target && scales.U8(at + 25) == target &&
            scales.U8(at + 26) != 0 && scales.U8(at + 27) != 0 ? scales.Slice(at) : default;
    }

    internal BitmapLineMetrics ScaledLineMetrics(float pixels)
    {
        int target = (int)MathF.Round(pixels, MidpointRounding.AwayFromZero);
        int strikes = StrikeCount, scaleCount = ScaleCount;
        if (scaleCount == 0 || HasStrike(strikes, target, target)) return default;
        for (int i = 0; i < scaleCount; i++)
        {
            var record = ScaleRecord(i, target);
            if (record.Empty || !HasStrike(strikes, record.U8(26), record.U8(27))) continue;
            int ascent = (sbyte)record.U8(0);
            return new(target, ascent, ascent - (sbyte)record.U8(1),
                (sbyte)record.U8(12) - (sbyte)record.U8(13));
        }
        return default;
    }

    private bool HasStrike(int count, int x, int y)
    {
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 48;
            if (locations.U8(at + 44) == x && locations.U8(at + 45) == y && !ReadStrike(at).List.Empty) return true;
        }
        return false;
    }

    internal FontBitmap Find(int glyphId, float pixels, bool exact, bool vertical)
    {
        if ((uint)glyphId >= glyphCount) return default;
        int count = StrikeCount, scaleCount = ScaleCount;
        int target = (int)MathF.Round(pixels, MidpointRounding.AwayFromZero);
        for (int i = 0; i < scaleCount; i++)
        {
            var record = ScaleRecord(i, target);
            if (record.Empty) continue;
            var physical = FindAtPpem(count, target, target, glyphId, vertical);
            if (physical.Exists) return physical;

            var substitute = FindAtPpem(count, record.U8(26), record.U8(27), glyphId, vertical);
            if (substitute.Exists) return Scale(substitute, record.U8(24), record.U8(25));
        }

        // Use the ordinary embedded strike policy when no usable substitution exists.
        FontBitmap best = default;
        float distance = float.PositiveInfinity, xDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 48, x = locations.U8(at + 44), y = locations.U8(at + 45);
            if (x == 0 || y == 0 || exact && y != target) continue;
            float difference = Math.Abs(y - pixels), xDifference = Math.Abs(x - pixels);
            if (difference > distance || difference == distance &&
                (xDifference > xDistance || xDifference == xDistance && y <= best.PpemY)) continue;

            var candidate = ReadBitmap(at, x, y, glyphId, vertical);
            if (!candidate.Exists) continue;
            best = candidate;
            distance = difference;
            xDistance = xDifference;
        }
        return best;
    }

    private FontBitmap FindAtPpem(int count, int x, int y, int glyphId, bool vertical)
    {
        for (int i = 0; i < count; i++)
        {
            int at = 8 + i * 48;
            if (locations.U8(at + 44) != x || locations.U8(at + 45) != y) continue;
            var bitmap = ReadBitmap(at, x, y, glyphId, vertical);
            if (bitmap.Exists) return bitmap;
        }
        return default;
    }

    private Strike ReadStrike(int at)
    {
        int depth = locations.U8(at + 46);
        if (depth is not (1 or 2 or 4 or 8)) return default;
        var list = BitmapGlyphIndex.List(locations, at, out int subtables);
        return subtables == 0 ? default : new(list, subtables, depth, (locations.U8(at + 47) & 3) == 2);
    }

    private FontBitmap ReadBitmap(int at, int x, int y, int glyphId, bool vertical)
    {
        if (glyphId < locations.U16(at + 40) || glyphId > locations.U16(at + 42)) return default;
        var strike = ReadStrike(at);
        var glyph = ReadGlyph(strike, glyphId);
        var placement = glyph.Metrics.ForDirection(vertical);
        if (placement is not { } metrics) return default;

        var coverage = new byte[glyph.Width * glyph.Height];
        Span<int> parents = stackalloc int[64];
        int pixelBudget = 8 * 1024 * 1024, componentBudget = 65536;
        if (!Paint(strike, glyphId, glyph, coverage, glyph.Width, new(0, 0, glyph.Width, glyph.Height), 0, 0,
            parents, 0, ref pixelBudget, ref componentBudget)) return default;
        return new(default, glyph.Width, glyph.Height, metrics.Left, metrics.Top, x, y,
            Coverage: coverage, StrikeAdvance: metrics.Advance, VerticalPlacement: vertical && glyph.Metrics.Vertical.HasValue,
            HorizontalBearing: glyph.Metrics.HorizontalBearingForVertical(vertical));
    }

    private static FontBitmap Scale(FontBitmap bitmap, int x, int y)
    {
        int X(int value) => Round(value, x, bitmap.PpemX);
        int Y(int value) => Round(value, y, bitmap.PpemY);
        return bitmap with
        {
            ScaledSize = (X(bitmap.Width), Y(bitmap.Height)),
            Left = X(bitmap.Left),
            Top = Y(bitmap.Top),
            HorizontalBearing = bitmap.HorizontalBearing is { } bearing ? (X(bearing.Left), Y(bearing.Top)) : null,
            StrikeAdvance = bitmap.VerticalPlacement ? Y(bitmap.StrikeAdvance.Value) : X(bitmap.StrikeAdvance.Value),
            PpemX = x,
            PpemY = y
        };

        static int Round(int value, int target, int source) =>
            (int)MathF.Round((float)(value * target) / source, MidpointRounding.AwayFromZero);
    }

    private Glyph ReadGlyph(Strike strike, int glyphId)
    {
        if ((uint)glyphId >= glyphCount) return default;
        var glyph = BitmapGlyphIndex.Find(strike.List, strike.Count, images, glyphId);
        if (!BitmapGlyphLocation.IsUncompressed(glyph.Format)) return default;
        var metrics = glyph.ReadMetrics(strike.SmallVertical);
        return metrics == default ? default : new(glyph.Format, glyph.Data.Slice(glyph.MetricSize), metrics);
    }

    private bool Paint(Strike strike, int glyphId, Glyph glyph, Span<byte> coverage, int stride,
        Rect clip, int left, int top, Span<int> parents, int depth, ref int pixelBudget, ref int componentBudget)
    {
        if (glyph.Format == 0 || depth == parents.Length || parents[..depth].Contains(glyphId) || --componentBudget < 0) return false;
        clip = clip.Intersection(new(left, top, glyph.Width, glyph.Height));
        var data = glyph.Data;
        if (glyph.Composite)
        {
            parents[depth] = glyphId;
            if (!BitmapGlyphLocation.TryReadComponents(glyph.Format, data, out var components)) return false;
            for (int at = 0; at < components.Length; at += 4)
            {
                int id = components.U16(at);
                if (!Paint(strike, id, ReadGlyph(strike, id), coverage, stride, clip,
                    left + (sbyte)components.U8(at + 2), top + (sbyte)components.U8(at + 3), parents, depth + 1,
                    ref pixelBudget, ref componentBudget)) return false;
            }
            return true;
        }

        int rowBits = glyph.Width * strike.Depth;
        if (glyph.Format is 1 or 6) rowBits = (rowBits + 7) & ~7;
        if ((rowBits * glyph.Height + 7) / 8 > data.Length) return false;
        pixelBudget -= clip.Width * clip.Height;
        if (pixelBudget < 0) return false;
        int mask = (1 << strike.Depth) - 1;
        var packed = data.Bytes.Span;
        for (int y = clip.Y; y < clip.Y + clip.Height; y++)
            for (int x = clip.X; x < clip.X + clip.Width; x++)
            {
                int bit = rowBits * (y - top) + (x - left) * strike.Depth;
                int value = (BclCompat.ReadAt(packed,bit / 8) >> (8 - strike.Depth - (bit & 7))) & mask;
                int pixel = y * stride + x;
                coverage[pixel] = Math.Max(coverage[pixel], (byte)(255 * value / mask));
            }
        return true;
    }
}
