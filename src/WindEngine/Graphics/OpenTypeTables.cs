using System.Buffers.Binary;

namespace WindEngine;

// Offsets in OpenType are relative to the parent table. Slicing keeps nested reads bounded.
internal readonly struct FontTable(ReadOnlyMemory<byte> bytes)
{
    public bool Empty => bytes.IsEmpty;
    public int Length => bytes.Length;
    public ReadOnlyMemory<byte> Bytes => bytes;
    public int U8(int at) => bytes.Span[at];
    public int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(bytes.Span[at..]);
    public int I16(int at) => BinaryPrimitives.ReadInt16BigEndian(bytes.Span[at..]);
    public int U32(int at) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.Span[at..]));
    public uint Tag(int at) => BinaryPrimitives.ReadUInt32BigEndian(bytes.Span[at..]);
    public FontTable Slice(int at) => new(bytes[at..]);
    public FontTable Offset(int at) => U16(at) is int offset && offset > 0 ? Slice(offset) : default;
    public FontTable Record(uint tag)
    {
        if (Empty) return default;
        for (int i = 0; i < U16(0); i++)
            if (Tag(2 + 6 * i) == tag) return Offset(6 + 6 * i);
        return default;
    }
    public int Coverage(int glyph)
    {
        if (Empty) return -1;
        int format = U16(0), low = 0, high = U16(2);
        while (low < high)
        {
            int mid = (low + high) / 2, at = 4 + mid * (format == 1 ? 2 : 6);
            int first = U16(at), last = format == 1 ? first : U16(at + 2);
            if (glyph < first) high = mid;
            else if (glyph > last) low = mid + 1;
            else return format == 1 ? mid : U16(at + 4) + glyph - first;
        }
        return -1;
    }
    public int Class(int glyph)
    {
        if (Empty) return 0;
        if (U16(0) == 1)
        {
            int i = glyph - U16(2);
            return (uint)i < U16(4) ? U16(6 + i * 2) : 0;
        }
        int low = 0, high = U16(2);
        while (low < high)
        {
            int mid = (low + high) / 2, at = 4 + 6 * mid;
            if (glyph < U16(at)) high = mid;
            else if (glyph > U16(at + 2)) low = mid + 1;
            else return U16(at + 4);
        }
        return 0;
    }
}

internal sealed class OpenTypeTables
{
    private readonly Dictionary<uint, FontTable> tables = [];
    public OpenTypeTables(ReadOnlyMemory<byte> font, int faceOffset)
    {
        FontTable dir = new(font[faceOffset..]);
        for (int i = 0; i < dir.U16(4); i++)
        {
            int entry = 12 + 16 * i;
            tables[dir.Tag(entry)] = new FontTable(font.Slice(dir.U32(entry + 8), dir.U32(entry + 12)));
        }
    }
    internal IEnumerable<KeyValuePair<uint, FontTable>> Records => tables;
    public FontTable this[string tag] => tables.GetValueOrDefault(Tag(tag));
    internal static uint Tag(string tag) => ((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3];
    internal int Advance(int glyph, bool vertical = false)
    {
        FontTable header = this[vertical ? "vhea" : "hhea"], metrics = this[vertical ? "vmtx" : "hmtx"];
        if (header.Empty || metrics.Empty) return this["head"].U16(18);
        int last = header.U16(34) - 1;
        return metrics.U16(4 * Math.Min(glyph, last));
    }
}
