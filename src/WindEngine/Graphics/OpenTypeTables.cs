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

internal sealed partial class OpenTypeTables
{
    private readonly Dictionary<uint, FontTable> tables = [];
    private readonly int paletteIndex;
    public OpenTypeTables(ReadOnlyMemory<byte> font, int faceOffset, float[] location = null, int paletteIndex = 0)
    {
        this.paletteIndex = paletteIndex;
        FontTable dir = new(font[faceOffset..]);
        for (int i = 0; i < dir.U16(4); i++)
        {
            int entry = 12 + 16 * i;
            tables[dir.Tag(entry)] = new FontTable(font.Slice(dir.U32(entry + 8), dir.U32(entry + 12)));
        }
        var fvar = this["fvar"];
        Coordinates = location ?? (fvar.Empty ? [] : new float[fvar.U16(8)]);
        substitutionFeatures = AlternateFeatures(this["GSUB"]);
        positioningFeatures = AlternateFeatures(this["GPOS"]);
    }
    internal IEnumerable<KeyValuePair<uint, FontTable>> Records => tables;
    public FontTable this[string tag] => tables.GetValueOrDefault(Tag(tag));
    internal static uint Tag(string tag) => Tag(tag.AsSpan());
    internal static uint Tag(ReadOnlySpan<char> tag) => ((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3];

    private static (string Use, string Indic, string Legacy) IndicTags(string script) => script switch
    {
        "dev2" or "dev3" => ("dev3", "dev2", "deva"), "bng2" or "bng3" => ("bng3", "bng2", "beng"),
        "gur2" or "gur3" => ("gur3", "gur2", "guru"), "gjr2" or "gjr3" => ("gjr3", "gjr2", "gujr"),
        "ory2" or "ory3" => ("ory3", "ory2", "orya"), "tml2" or "tml3" => ("tml3", "tml2", "taml"),
        "tel2" or "tel3" => ("tel3", "tel2", "telu"), "knd2" or "knd3" => ("knd3", "knd2", "knda"),
        "mlm2" or "mlm3" => ("mlm3", "mlm2", "mlym"),
        _ => default
    };

    internal static string IndicTableScript(FontTable scripts, string requested)
    {
        var tags = IndicTags(requested);
        if (tags.Use == null || scripts.Empty) return requested;
        if (!scripts.Record(Tag(tags.Use)).Empty) return tags.Use;
        if (!scripts.Record(Tag(tags.Indic)).Empty) return tags.Indic;
        if (!scripts.Record(Tag(tags.Legacy)).Empty) return tags.Legacy;
        if (!scripts.Record(Tag("DFLT")).Empty) return "DFLT";
        return scripts.Record(Tag("latn")).Empty ? requested : "latn";
    }

    internal string ShapingScript(string requested)
    {
        var tags = IndicTags(requested);
        if (tags.Use == null) return requested;
        var gsub = this["GSUB"];
        if (gsub.Empty) return requested;
        string selected = IndicTableScript(gsub.Offset(4), requested);
        return selected == tags.Legacy ? tags.Indic : selected;
    }
    internal int VariationGlyph(int scalar, int selector)
    {
        var cmap = this["cmap"];
        if (cmap.Empty) return 0;
        for (int i = 0; i < cmap.U16(2); i++)
        {
            var sub = cmap.Slice(cmap.U32(8 + i * 8));
            if (sub.U16(0) != 14) continue;
            int UInt24(FontTable t, int at) => (t.U8(at) << 16) | t.U16(at + 1);
            for (int k = 0; k < sub.U32(6); k++)
            {
                int record = 10 + k * 11;
                if (UInt24(sub, record) != selector) continue;
                int offset = sub.U32(record + 7);
                if (offset == 0) return 0;
                var mapping = sub.Slice(offset);
                int low = 0, high = mapping.U32(0);
                while (low < high)
                {
                    int mid = (low + high) / 2, at = 4 + 5 * mid, code = UInt24(mapping, at);
                    if (code < scalar) low = mid + 1;
                    else if (code > scalar) high = mid;
                    else return mapping.U16(at + 3);
                }
                return 0;
            }
        }
        return 0;
    }
    internal Color? PaletteEntry(int index)
    {
        var cpal = this["CPAL"];
        if (cpal.Empty || (uint)index >= cpal.U16(2) || cpal.U16(4) == 0) return null;
        int palette = (uint)paletteIndex < cpal.U16(4) ? paletteIndex : 0;
        int record = cpal.U16(12 + 2 * palette) + index;
        if (record >= cpal.U16(6)) throw new InvalidDataException("Invalid CPAL color record.");
        int at = checked(cpal.U32(8) + record * 4);
        return new Color(cpal.U8(at + 2), cpal.U8(at + 1), cpal.U8(at), cpal.U8(at + 3));
    }

    internal IEnumerable<(int Glyph, Color? Color)> ColorLayers(int glyph)
    {
        var colr = this["COLR"];
        var cpal = this["CPAL"];
        if (colr.Empty || cpal.Empty) yield break;
        int low = 0, high = colr.U16(2), baseOffset = colr.U32(4);
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (colr.U16(baseOffset + 6 * mid) < glyph) low = mid + 1;
            else high = mid;
        }
        if (low >= colr.U16(2) || colr.U16(baseOffset + 6 * low) != glyph) yield break;
        int first = colr.U16(baseOffset + 6 * low + 2), count = colr.U16(baseOffset + 6 * low + 4);
        int records = colr.U32(8);
        if (first + count > colr.U16(12)) throw new InvalidDataException("Invalid COLR layer range.");
        for (int i = first; i < first + count; i++)
        {
            int index = colr.U16(records + 4 * i + 2);
            Color? color = index == 65535 ? null : PaletteEntry(index) ?? throw new InvalidDataException("Invalid COLR palette index.");
            yield return (colr.U16(records + 4 * i), color);
        }
    }
    internal int Advance(int glyph, bool vertical = false)
    {
        FontTable header = this[vertical ? "vhea" : "hhea"], metrics = this[vertical ? "vmtx" : "hmtx"];
        if (header.Empty || metrics.Empty) return this["head"].U16(18);
        int last = header.U16(34) - 1;
        return metrics.U16(4 * Math.Min(glyph, last));
    }

    internal int Bearing(int glyph, bool vertical)
    {
        FontTable metrics = this[vertical ? "vmtx" : "hmtx"];
        int count = this[vertical ? "vhea" : "hhea"].U16(34);
        return metrics.I16(glyph < count ? glyph * 4 + 2 : count * 4 + (glyph - count) * 2);
    }

    internal int? VerticalOrigin(int glyph)
    {
        var vorg = this["VORG"];
        if (vorg.Empty) return null;
        int low = 0, high = vorg.U16(6);
        while (low < high)
        {
            int mid = (low + high) / 2;
            int at = 8 + 4 * mid, id = vorg.U16(at);
            if (id < glyph) low = mid + 1;
            else if (id > glyph) high = mid;
            else return vorg.I16(at + 2);
        }
        return vorg.I16(4);
    }
}
