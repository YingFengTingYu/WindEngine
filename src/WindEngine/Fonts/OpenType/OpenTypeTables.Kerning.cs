namespace WindEngine.Fonts.OpenType;

internal sealed partial class OpenTypeTables
{
    internal int LegacyKerning(int first, int second, bool vertical)
    {
        var table = this["kern"];
        if (table.Length < 4) return 0;
        bool apple = table.Tag(0) == 0x00010000;
        if (!apple && table.U16(0) != 0 || apple && table.Length < 8) return 0;
        uint count = apple ? table.Tag(4) : (uint)table.U16(2);
        int offset = apple ? 8 : 4;
        int header = apple ? 8 : 6, adjustment = 0;
        for (uint i = 0; i < count && offset <= table.Length - header; i++)
        {
            uint declaredLength = apple ? table.Tag(offset) : (uint)table.U16(offset + 2);
            if (declaredLength < header || declaredLength > table.Length - offset) break;
            int length = (int)declaredLength;
            var sub = new FontTable(table.Bytes.Slice(offset, length));
            offset += length;
            int flags = sub.U16(4);
            bool subtableVertical = apple ? (flags & 0x8000) != 0 : (flags & 1) == 0;
            // Skip cross-stream, minimum and variation subtables.
            if (subtableVertical != vertical || (flags & (apple ? 0x6000 : 6)) != 0) continue;
            int format = apple ? flags & 255 : flags >> 8;
            int? value = format switch {
                0 => KernPair(sub, header, first, second),
                2 => KernClasses(sub, header, first, second),
                3 when apple => KernIndices(sub, header, first, second),
                _ => null
            };
            if (value.HasValue) adjustment = !apple && (flags & 8) != 0 ? value.Value : adjustment + value.Value;
        }
        return adjustment;
    }

    private static int? KernPair(FontTable sub, int at, int left, int right)
    {
        if (sub.Length - at < 8) return null;
        int low = 0, high = sub.U16(at);
        if (high > (sub.Length - at - 8) / 6) return null;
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

    private static int? KernClasses(FontTable sub, int at, int left, int right)
    {
        if (sub.Length - at < 8) return null;
        int width = sub.U16(at), array = sub.U16(at + 6);
        if (width < 2 || array < at + 8 || array > sub.Length - width) return null;
        int row = ClassOffset(sub.U16(at + 2), left, array);
        int column = ClassOffset(sub.U16(at + 4), right, 0);
        if (row < array || column < 0 || column >= width || row + column > sub.Length - 2) return null;
        return sub.I16(row + column);

        int ClassOffset(int table, int glyph, int fallback)
        {
            if (table < at + 8 || table > sub.Length - 4) return -1;
            int count = sub.U16(table + 2);
            if (count > (sub.Length - table - 4) / 2) return -1;
            int index = glyph - sub.U16(table);
            return (uint)index < count ? sub.U16(table + 4 + index * 2) : fallback;
        }
    }

    private static int? KernIndices(FontTable sub, int at, int left, int right)
    {
        if (sub.Length - at < 6) return null;
        int count = sub.U16(at), values = sub.U8(at + 2), rows = sub.U8(at + 3), columns = sub.U8(at + 4);
        if ((uint)left >= count || (uint)right >= count) return null;
        int classes = at + 6 + values * 2;
        if (classes + 2 * count + rows * columns > sub.Length) return null;
        int row = sub.U8(classes + left), column = sub.U8(classes + count + right);
        if (row >= rows || column >= columns) return null;
        int index = sub.U8(classes + 2 * count + row * columns + column);
        return index < values ? sub.I16(at + 6 + 2 * index) : null;
    }
}
