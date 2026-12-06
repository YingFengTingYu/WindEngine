namespace WindEngine;

internal sealed partial class OpenTypeTables
{
    internal int LegacyKerning(int left, int right)
    {
        var table = this["kern"];
        if (table.Length < 4) return 0;
        bool apple = table.Tag(0) == 0x00010000;
        if (!apple && table.U16(0) != 0 || apple && table.Length < 8) return 0;
        int count = apple ? table.U32(4) : table.U16(2), offset = apple ? 8 : 4;
        int header = apple ? 8 : 6, adjustment = 0;
        for (int i = 0; i < count && offset <= table.Length - header; i++)
        {
            int length = apple ? table.U32(offset) : table.U16(offset + 2);
            if (length < header || length > table.Length - offset) break;
            var sub = new FontTable(table.Bytes.Slice(offset, length));
            offset += length;
            int flags = sub.U16(4);
            if (apple ? (flags & 0xe000) != 0 : (flags & 7) != 1) continue;
            int format = apple ? flags & 255 : flags >> 8;
            int? value = format switch {
                0 => KernPair(sub, header, left, right),
                2 => KernClasses(sub, header, left, right),
                3 when apple => KernIndices(sub, header, left, right),
                _ => null
            };
            if (value.HasValue) adjustment = !apple && (flags & 8) != 0 ? value.Value : adjustment + value.Value;
        }
        return adjustment;
    }

    private static int? KernPair(FontTable sub, int at, int left, int right)
    {
        int low = 0, high = sub.U16(at);
        uint key = (uint)left << 16 | (uint)right;
        while (low < high)
        {
            int mid = low + (high - low) / 2, pair = at + 8 + 6 * mid;
            uint candidate = sub.Tag(pair);
            if (candidate < key) low = mid + 1;
            else if (candidate > key) high = mid;
            else return sub.I16(pair + 4);
        }
        return null;
    }

    private static int KernClasses(FontTable sub, int at, int left, int right)
    {
        int ClassOffset(int table, int glyph, int fallback)
        {
            int index = glyph - sub.U16(table);
            return (uint)index < sub.U16(table + 2) ? sub.U16(table + 4 + index * 2) : fallback;
        }
        int row = ClassOffset(sub.U16(at + 2), left, sub.U16(at + 6));
        int column = ClassOffset(sub.U16(at + 4), right, 0);
        return sub.I16(row + column);
    }

    private static int? KernIndices(FontTable sub, int at, int left, int right)
    {
        int count = sub.U16(at), values = sub.U8(at + 2), rows = sub.U8(at + 3), columns = sub.U8(at + 4);
        if ((uint)left >= count || (uint)right >= count) return null;
        int classes = at + 6 + values * 2;
        int row = sub.U8(classes + left), column = sub.U8(classes + count + right);
        if (row >= rows || column >= columns) return null;
        int index = sub.U8(classes + 2 * count + row * columns + column);
        return index < values ? sub.I16(at + 6 + 2 * index) : null;
    }
}
