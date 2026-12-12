using WindEngine.Text.Shaping;

namespace WindEngine.Fonts.OpenType;

// The same Unicode cmap serves outline glyphs, bitmap strikes and measurement-only faces.
internal sealed class OpenTypeCmap
{
    private readonly FontTable map;
    private readonly FontTable variations;
    private readonly int format;

    internal OpenTypeCmap(FontTable cmap)
    {
        if (cmap.Length < 4 || cmap.U16(2) > (cmap.Length - 4) / 8)
            throw new InvalidDataException("Invalid cmap directory.");
        int priority = 0;
        for (int i = 0; i < cmap.U16(2); i++)
        {
            int at = 4 + 8 * i, platform = cmap.U16(at), encoding = cmap.U16(at + 2);
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            uint offset = cmap.Tag(at + 4);
            if (offset > (uint)(cmap.Length - 2)) continue;
            var sub = cmap.Slice((int)offset);
            int kind = sub.U16(0);
            if (kind == 14)
            {
                if (!variations.Empty || platform != 0 || encoding != 5 || sub.Length < 10) continue;
                uint length14 = sub.Tag(2);
                if (length14 >= 10 && length14 <= (uint)sub.Length && sub.Tag(6) <= (length14 - 10) / 11)
                    variations = new(sub.Bytes[..(int)length14]);
                continue;
            }
            int rank = kind switch { 12 => 8, 13 => 7, 10 => 6, 8 => 5, 4 => 4, 6 => 3, 2 => 2, 0 => 1, _ => 0 };
            int header = kind >= 8 ? 8 : 4;
            if (rank <= priority || sub.Length < header) continue;
            uint length = kind >= 8 ? sub.Tag(4) : (uint)sub.U16(2);
            if (length < 6 || length > (uint)sub.Length) continue;
            map = new(sub.Bytes[..(int)length]);
            format = kind;
            priority = rank;
        }
        if (priority == 0) throw new InvalidDataException("Font has no supported Unicode character map.");
    }

    internal int Glyph(int scalar)
    {
        if ((uint)scalar > 0x10ffff) return 0;
        return format switch
        {
            0 => scalar < 256 && 6 + scalar < map.Length ? map.U8(6 + scalar) : 0,
            2 => MixedBytes(scalar),
            4 => Segment(scalar),
            6 => Trimmed(scalar, map.U16(6), map.U16(8), 10),
            8 => Group(scalar, 8204),
            10 => Trimmed(scalar, map.U32(12), map.U32(16), 20),
            12 or 13 => Group(scalar, 12),
            _ => 0
        };
    }

    internal int VariationGlyph(int scalar, int selector)
    {
        if (variations.Empty || (uint)scalar > 0x10ffff) return 0;
        int low = 0, high = variations.U32(6);
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            int record = 10 + 11 * mid;
            int candidate = UInt24(variations, record);
            if (candidate < selector) low = mid + 1;
            else if (candidate > selector) high = mid;
            else
            {
                var mappings = VariationRecords(variations.Tag(record + 7), 5);
                int mapping = FindVariationValue(mappings, scalar, 5);
                if (mapping >= 0) return mappings.U16(mapping + 3);

                var ranges = VariationRecords(variations.Tag(record + 3), 4);
                return FindVariationValue(ranges, scalar, 4) >= 0 ? Glyph(scalar) : 0;
            }
        }
        return 0;
    }

    private FontTable VariationRecords(uint offset, int stride)
    {
        // Offsets and counts are relative to the format 14 slice, never to the
        // enclosing cmap or an adjacent face in a font collection.
        if (offset < 10 + 11u * variations.Tag(6) || offset > (uint)(variations.Length - 4)) return default;
        var table = variations.Slice((int)offset);
        return table.Tag(0) <= (uint)((table.Length - 4) / stride) ? table : default;
    }

    private static int FindVariationValue(FontTable records, int scalar, int stride)
    {
        if (records.Empty) return -1;
        int low = 0, high = records.U32(0);
        while (low < high)
        {
            int mid = low + (high - low) / 2, at = 4 + stride * mid;
            int start = UInt24(records, at), end = stride == 4 ? start + records.U8(at + 3) : start;
            if (scalar < start) high = mid;
            else if (scalar > end) low = mid + 1;
            else return at;
        }
        return -1;
    }

    private static int UInt24(FontTable table, int at) => (table.U8(at) << 16) | table.U16(at + 1);

    private int Trimmed(int scalar, int first, int count, int array)
    {
        int index = scalar - first;
        return (uint)index < (uint)count && index < (map.Length - array) / 2 ? map.U16(array + 2 * index) : 0;
    }

    private int MixedBytes(int scalar)
    {
        if (scalar > 0xffff) return 0;
        int high = scalar >> 8;
        int key = map.U16(6 + 2 * (high != 0 ? high : scalar));
        if ((key == 0) != (high == 0)) return 0;
        int header = 518 + key, index = (scalar & 255) - map.U16(header);
        if ((uint)index >= map.U16(header + 2)) return 0;
        int at = header + 6 + map.U16(header + 6) + 2 * index;
        return WithDelta(at, map.I16(header + 4));
    }

    private int Segment(int scalar)
    {
        if (scalar > 0xffff) return 0;
        int count = map.U16(6) / 2;
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (map.U16(14 + 2 * mid) < scalar) lo = mid + 1;
            else hi = mid;
        }
        if (lo == count) return 0;
        int first = map.U16(16 + 2 * count + 2 * lo);
        if (scalar < first) return 0;
        int delta = map.I16(16 + 4 * count + 2 * lo);
        int at = 16 + 6 * count + 2 * lo, range = map.U16(at);
        return range == 0 ? (scalar + delta) & 0xffff : WithDelta(at + range + 2 * (scalar - first), delta);
    }

    private int WithDelta(int at, int delta)
    {
        if ((uint)at >= map.Length - 1) return 0;
        int glyph = map.U16(at);
        return glyph == 0 ? 0 : (glyph + delta) & 0xffff;
    }

    private int Group(int scalar, int at)
    {
        int lo = 0, hi = Math.Min(map.U32(at), (map.Length - at - 4) / 12);
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2, group = at + 4 + 12 * mid;
            uint first = map.Tag(group);
            if ((uint)scalar < first) hi = mid;
            else if ((uint)scalar > map.Tag(group + 4)) lo = mid + 1;
            else
            {
                long glyph = map.Tag(group + 8) + (format == 13 ? 0L : scalar - (long)first);
                return glyph <= ushort.MaxValue ? (int)glyph : 0;
            }
        }
        return 0;
    }
}
