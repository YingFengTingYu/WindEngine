using System.Buffers.Binary;
using StbImageSharp;

namespace WindEngine.Fonts.ColorGlyphs;

// Reads the first image directory of a classic TIFF stored in an sbix strike.
internal sealed class TiffGlyphImage
{
    private const int MaxPixels = 16 * 1024 * 1024;

    private readonly record struct Field(int Offset, int Size, int Count);
    private readonly ReadOnlyMemory<byte> bytes;
    private readonly bool little;
    private readonly Dictionary<int, Field> fields = [];
    private int width, height, orientation, bits, channels, photo, compression, predictor, alphaChannel = -1;
    private int blockWidth, blockHeight, across, down;
    private bool planar, tiled, associated;
    private Field offsets, counts;
    private byte[] palette;
    private byte[] faxSamples;
    private int faxBlockLength;
    internal int Width => orientation <= 4 ? width : height;
    internal int Height => orientation <= 4 ? height : width;

    private TiffGlyphImage(ReadOnlyMemory<byte> bytes, bool little)
    {
        this.bytes = bytes;
        this.little = little;
    }

    internal static TiffGlyphImage Open(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length < 8) return null;
        ushort order = BinaryPrimitives.ReadUInt16BigEndian(bytes.Span);
        if (order is not (0x4949 or 0x4d4d)) return null;
        var image = new TiffGlyphImage(bytes, order == 0x4949);
        return image.U16(2) == 42 && image.ReadDirectory() ? image : null;
    }

    private ushort U16(int at) => little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.Span[at..]) : BinaryPrimitives.ReadUInt16BigEndian(bytes.Span[at..]);
    private uint U32(int at) => little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span[at..]) : BinaryPrimitives.ReadUInt32BigEndian(bytes.Span[at..]);
    private uint Value(Field f, int i)
    {
        if ((uint)i >= f.Count) throw new InvalidDataException("Missing TIFF field value.");
        int at = f.Offset + i * f.Size;
        return f.Size switch { 1 => BclCompat.ReadAt(bytes.Span,at), 2 => U16(at), _ => U32(at) };
    }
    private int Tag(int tag, int fallback) => fields.TryGetValue(tag, out var f) ? checked((int)Value(f, 0)) : fallback;

    private bool ReadDirectory()
    {
        uint start = U32(4);
        if (start > bytes.Length - 2) return false;
        int n = U16((int)start);
        if (start + 2L + 12L * n > bytes.Length) return false;
        for (int i = 0; i < n; i++)
        {
            int at = (int)start + 2 + 12 * i, tag = U16(at);
            int unit = U16(at + 2) switch { 1 => 1, 3 => 2, 4 => 4, _ => 0 };
            uint count = U32(at + 4);
            if (unit == 0 || count == 0) continue;
            long length = (long)count * unit;
            long offset = length <= 4 ? at + 8 : U32(at + 8);
            if (offset + length > bytes.Length) return false;
            fields[tag] = new((int)offset, unit, (int)count);
        }
        width = Tag(256, 0); height = Tag(257, 0);
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return false;
        orientation = Tag(274, 1); channels = Tag(277, 1); photo = Tag(262, -1);
        compression = Tag(259, 1); predictor = Tag(317, 1); bits = Tag(258, 1);
        bool fax = compression is 2 or 3 or 4;
        uint fillOrder = fields.TryGetValue(266, out var fill) ? Value(fill, 0) : 1;
        int colorChannels = photo == 2 ? 3 : 1;
        if (orientation is < 1 or > 8 || photo is < 0 or > 3 || channels < colorChannels || channels > 4 ||
            bits is not (1 or 2 or 4 or 8 or 16) || predictor is not (1 or 2) ||
            (fillOrder != 1 && !(fax && fillOrder == 2)) ||
            compression is not (1 or 2 or 3 or 4 or 5 or 8 or 32946 or 32773)) return false;
        if (fax && (bits != 1 || channels != 1 || photo > 1 || predictor != 1)) return false;
        if (fields.TryGetValue(258, out var sizes) && (sizes.Count != channels || Enumerable.Range(0, channels).Any(i => Value(sizes, i) != bits))) return false;
        if (fields.TryGetValue(339, out var formats) && (formats.Count != channels || Enumerable.Range(0, channels).Any(i => Value(formats, i) != 1))) return false;
        if (fields.TryGetValue(338, out var extras))
        {
            if (extras.Count > channels - colorChannels) return false;
            for (int i = 0; i < extras.Count; i++)
                if (Value(extras, i) is 1 or 2) { alphaChannel = colorChannels + i; associated = Value(extras, i) == 1; break; }
        }
        if (photo == 3)
        {
            if (!fields.TryGetValue(320, out var map) || map.Size != 2 || map.Count != 3 * (1 << bits)) return false;
            palette = new byte[map.Count];
            for (int i = 0; i < palette.Length; i++) palette[i] = (byte)((Value(map, i) + 128) / 257);
        }
        int configuration = Tag(284, 1);
        if (configuration is not (1 or 2)) return false;
        planar = configuration == 2;
        tiled = fields.ContainsKey(324);
        blockWidth = tiled ? Tag(322, 0) : width;
        blockHeight = tiled ? Tag(323, 0) : fields.TryGetValue(278, out var rows) ? (int)Math.Min((uint)height, Value(rows, 0)) : height;
        if (blockWidth <= 0 || blockHeight <= 0 || (long)blockWidth * blockHeight > MaxPixels) return false;
        across = (width - 1) / blockWidth + 1; down = (height - 1) / blockHeight + 1;
        int blocks = checked(across * down * (planar ? channels : 1));
        if (!fields.TryGetValue(tiled ? 324 : 273, out offsets) || !fields.TryGetValue(tiled ? 325 : 279, out counts) ||
            offsets.Count != blocks || counts.Count != blocks) return false;
        return !fax || ReadFaxBlocks(blocks, fillOrder == 2);
    }

    private bool ReadFaxBlocks(int blocks, bool leastSignificantBitFirst)
    {
        uint options = 0;
        if (compression == 3 && fields.TryGetValue(292, out var t4)) options = Value(t4, 0);
        if (compression == 4 && fields.TryGetValue(293, out var t6)) options = Value(t6, 0);
        uint supported = compression == 3 ? TiffGlyphFaxDecoder.TwoDimensional | TiffGlyphFaxDecoder.AlignedEol : 0u;
        if ((options & ~supported) != 0) return false;
        if (tiled && (long)blockWidth * blockHeight * blocks > MaxPixels) return false;

        // Validate before offering the strike for layout or rasterization. Keep the
        // decoded one-bit samples so painting needs no second pass through the codec.
        int faxStride = (blockWidth + 7) / 8;
        faxBlockLength = faxStride * blockHeight;
        var samples = new byte[tiled ? faxBlockLength * blocks : faxStride * height];
        // Bound fill processing even when multiple blocks point to the same encoded bytes.
        long remainingFillBits = 8L * bytes.Length;
        try
        {
            for (int block = 0; block < blocks; block++)
            {
                uint offset = Value(offsets, block), count = Value(counts, block);
                if (offset > bytes.Length || count == 0 || count > bytes.Length - offset) return false;
                int rows = tiled ? blockHeight : Math.Min(blockHeight, height - block * blockHeight);
                var decoder = new TiffGlyphFaxDecoder(bytes.Span.Slice((int)offset, (int)count), leastSignificantBitFirst);
                decoder.DecodeBlock(samples.AsSpan(block * faxBlockLength, rows * faxStride), blockWidth, rows, compression, options,
                    ref remainingFillBits);
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }
        faxSamples = samples;
        return true;
    }

    internal byte[] Decode()
    {
        byte[] rgba = new byte[checked(width * height * 4)];
        int planes = planar ? channels : 1, stride = checked((blockWidth * (planar ? 1 : channels) * bits + 7) / 8);
        var blocks = new ReadOnlyMemory<byte>[planes];
        Span<int> previous = stackalloc int[4], samples = stackalloc int[4];
        int maximum = (1 << bits) - 1;
        for (int by = 0; by < down; by++)
        for (int bx = 0; bx < across; bx++)
        {
            int rows = Math.Min(blockHeight, height - by * blockHeight), columns = Math.Min(blockWidth, width - bx * blockWidth);
            for (int plane = 0; plane < planes; plane++)
            {
                int block = (plane * down + by) * across + bx;
                int length = checked(stride * (tiled ? blockHeight : rows));
                if (faxSamples != null)
                {
                    blocks[plane] = faxSamples.AsMemory(block * faxBlockLength, length);
                    continue;
                }
                var source = bytes.Slice(checked((int)Value(offsets, block)), checked((int)Value(counts, block)));
                blocks[plane] = Decompress(source, length);
            }
            for (int row = 0; row < rows; row++)
            {
                previous.Clear();
                for (int column = 0; column < columns; column++)
                {
                    for (int c = 0; c < channels; c++)
                    {
                        var line = blocks[planar ? c : 0].Span.Slice(row * stride, stride);
                        int sample = planar ? column : column * channels + c;
                        int value = bits switch {
                            16 => little ? BinaryPrimitives.ReadUInt16LittleEndian(line[(2 * sample)..]) : BinaryPrimitives.ReadUInt16BigEndian(line[(2 * sample)..]),
                            8 => BclCompat.ReadAt(line,sample),
                            _ => (BclCompat.ReadAt(line,sample * bits / 8) >> (8 - bits - sample * bits % 8)) & maximum
                        };
                        samples[c] = previous[c] = predictor == 2 ? (value + previous[c]) & maximum : value;
                    }
                    int x = bx * blockWidth + column, y = by * blockHeight + row;
                    var (dx, dy) = orientation switch {
                        2 => (width - 1 - x, y), 3 => (width - 1 - x, height - 1 - y), 4 => (x, height - 1 - y),
                        5 => (y, x), 6 => (height - 1 - y, x), 7 => (height - 1 - y, width - 1 - x), 8 => (y, width - 1 - x), _ => (x, y)
                    };
                    int at = 4 * (dy * Width + dx);
                    int Byte(int value) => (value * 255 + maximum / 2) / maximum;
                    int alpha = alphaChannel < 0 ? 255 : Byte(samples[alphaChannel]);
                    for (int c = 0; c < 3; c++)
                    {
                        int color = photo switch { 2 => Byte(samples[c]), 3 => palette[c * (maximum + 1) + samples[0]], _ => Byte(samples[0]) };
                        if (photo == 0) color = Math.Max(0, (associated ? alpha : 255) - color);
                        rgba[at + c] = (byte)(associated ? color : (color * alpha + 127) / 255);
                    }
                    rgba[at + 3] = (byte)alpha;
                }
            }
        }
        return rgba;
    }

    private unsafe ReadOnlyMemory<byte> Decompress(ReadOnlyMemory<byte> source, int length)
    {
        if (compression == 1) return source[..length];
        byte[] output = new byte[length];
        if (compression is 8 or 32946)
        {
            fixed (byte* input = &BclCompat.PinReadOnly(source.Span), destination = output)
                if (StbImage.stbi_zlib_decode_buffer((sbyte*)destination, length, (sbyte*)input, source.Length) != length)
                    throw new InvalidDataException("Invalid TIFF Deflate block.");
        }
        else if (compression == 5) DecodeLzw(source.Span, output);
        else
        {
            var input = source.Span;
            int read = 0, write = 0;
            while (write < output.Length)
            {
                int control = (sbyte)BclCompat.ReadAt(input,read++);
                if (control == -128) continue;
                int count = control < 0 ? 1 - control : control + 1;
                var target = output.AsSpan(write, count);
                if (control < 0) target.Fill(BclCompat.ReadAt(input,read++));
                else { input.Slice(read, count).CopyTo(target); read += count; }
                write += count;
            }
        }
        return output;
    }

    private static void DecodeLzw(ReadOnlySpan<byte> data, Span<byte> target)
    {
        Span<ushort> prefix = stackalloc ushort[4096];
        Span<byte> suffix = stackalloc byte[4096], stack = stackalloc byte[4097];
        int width = 9, next = 258, previous = -1, first = 0, bit = 0, written = 0;
        while (written < target.Length)
        {
            int code = 0;
            for (int i = 0; i < width; i++, bit++) code = (code << 1) | ((BclCompat.ReadAt(data,bit / 8) >> (7 - bit % 8)) & 1);
            if (code == 256) { width = 9; next = 258; previous = -1; continue; }
            if (code == 257 || code > next || previous < 0 && code >= 256) throw new InvalidDataException("Invalid TIFF LZW code.");
            int entry = code, count = 0;
            if (entry == next) { stack[count++] = (byte)first; entry = previous; }
            while (entry >= 258) { stack[count++] = suffix[entry]; entry = prefix[entry]; }
            stack[count++] = (byte)(first = entry);
            if (count > target.Length - written) throw new InvalidDataException("TIFF LZW output exceeds its block.");
            while (count > 0) target[written++] = stack[--count];
            if (previous >= 0 && next < 4096)
            {
                prefix[next] = (ushort)previous; suffix[next++] = (byte)first;
                if (width < 12 && next == (1 << width) - 1) width++;
            }
            previous = code;
        }
    }
}
