namespace WindEngine;

// The same Unicode cmap serves outline glyphs, bitmap strikes and measurement-only faces.
internal sealed class OpenTypeCmap
{
    private readonly FontTable map;
    private readonly int format;

    internal OpenTypeCmap(FontTable cmap)
    {
        int priority = 0;
        for (int i = 0; i < cmap.U16(2); i++)
        {
            int at = 4 + 8 * i, platform = cmap.U16(at), encoding = cmap.U16(at + 2);
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            var sub = cmap.Slice(cmap.U32(at + 4));
            int kind = sub.U16(0);
            int rank = kind switch { 12 => 8, 13 => 7, 10 => 6, 8 => 5, 4 => 4, 6 => 3, 2 => 2, 0 => 1, _ => 0 };
            if (rank <= priority) continue;
            int length = kind >= 8 ? sub.U32(4) : sub.U16(2);
            if (length < 6 || length > sub.Length) continue;
            map = new(sub.Bytes[..length]);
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
