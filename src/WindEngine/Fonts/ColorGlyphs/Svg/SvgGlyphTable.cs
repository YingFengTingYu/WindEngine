using WindEngine.IO;
using StbImageSharp;
using System.Buffers.Binary;
using System.Xml;
using System.Xml.Linq;
using WindEngine.Fonts.OpenType;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed class SvgGlyphTable(OpenTypeTables tables, int unitsPerEm)
{
    private readonly FontTable table = tables["SVG "];
    private readonly Dictionary<int, SvgGlyphPaint> glyphs = [];
    private int lastDocument = -1;
    private XElement root;
    private Dictionary<string, XElement> elements;
    private SvgStyleResolver.StyleSheet styles;

    internal SvgGlyphPaint Find(int glyph)
    {
        if (glyphs.TryGetValue(glyph, out var cached)) return cached;
        if (table.Length < 10 || table.U16(0) != 0) return null;
        var list = table.Slice(table.U32(2));
        int low = 0, high = list.U16(0);
        while (low < high)
        {
            int mid = low + (high - low) / 2, at = 2 + 12 * mid;
            if (glyph < list.U16(at)) high = mid;
            else if (glyph > list.U16(at + 2)) low = mid + 1;
            else
            {
                int offset = list.U32(at + 4);
                if (lastDocument != offset)
                {
                    var document = list.Bytes.Slice(offset, list.U32(at + 8));
                    if (document.Length > 1 && BclCompat.ReadAt(document.Span,0) == 31 && BclCompat.ReadAt(document.Span,1) == 139) document = Gunzip(document.Span);
                    using var input = new ReadOnlyMemoryStream(document);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024 });
                    var parsed = XElement.Load(reader, LoadOptions.PreserveWhitespace);
                    var ids = new Dictionary<string, XElement>(StringComparer.Ordinal);
                    foreach (var node in parsed.DescendantsAndSelf())
                        if ((string)node.Attribute("id") is { } id) ids.TryAdd(id, node);
                    root = parsed; elements = ids; styles = null; lastDocument = offset;
                }
                var key = "glyph" + glyph.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var paint = elements.TryGetValue(key, out var selected)
                    ? SvgGlyphPaint.Create(root, selected, elements, unitsPerEm, tables, ref styles) : null;
                if (glyphs.Count >= 512) glyphs.Clear();
                return glyphs[glyph] = paint;
            }
        }
        return null;
    }

    // RFC 1952 wraps raw Deflate. Use the same bounded managed inflater as the PNG reader.
    private static unsafe byte[] Gunzip(ReadOnlySpan<byte> source)
    {
        if (source.Length < 18 || BclCompat.ReadAt(source,2) != 8 || (BclCompat.ReadAt(source,3) & 0xe0) != 0) throw new InvalidDataException("Invalid SVG gzip header.");
        int flags = BclCompat.ReadAt(source,3), at = 10, end = source.Length - 8;
        if ((flags & 4) != 0) at += 2 + BinaryPrimitives.ReadUInt16LittleEndian(source[at..]);
        for (int mask = 8; mask <= 16; mask <<= 1)
            if ((flags & mask) != 0)
            {
                int terminator = at < end ? source[at..end].IndexOf((byte)0) : -1;
                if (terminator < 0) throw new InvalidDataException("Unterminated SVG gzip field.");
                at += terminator + 1;
            }
        if ((flags & 2) != 0) at += 2;
        int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source[^4..]));
        if (at >= end || length is <= 0 or > 4 * 1024 * 1024) throw new InvalidDataException("Invalid SVG gzip size.");
        byte[] bytes = new byte[length];
        fixed (byte* compressed = &BclCompat.PinReadOnly(source[at..end]), output = bytes)
            if (StbImage.stbi_zlib_decode_noheader_buffer((sbyte*)output, length, (sbyte*)compressed, end - at) != length)
                throw new InvalidDataException("Invalid SVG Deflate payload.");
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
        }
        if (~crc != BinaryPrimitives.ReadUInt32LittleEndian(source[end..])) throw new InvalidDataException("Invalid SVG gzip checksum.");
        return bytes;
    }
}
