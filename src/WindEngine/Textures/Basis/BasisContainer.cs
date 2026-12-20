using System.Buffers.Binary;
using WindEngine.Textures.Layout;

namespace WindEngine.Textures.Basis;

// KTX2 level offsets are absolute. BasisLZ codebooks are shared between the level slices.
internal static class BasisContainer
{
    internal readonly ref struct Etc1sPayload(int endpointCount, ReadOnlySpan<byte> endpointData,
        int selectorCount, ReadOnlySpan<byte> selectorData, ReadOnlySpan<byte> tablesData,
        ReadOnlySpan<byte> rgbSliceData, ReadOnlySpan<byte> alphaSliceData)
    {
        internal readonly int EndpointCount = endpointCount, SelectorCount = selectorCount;
        internal readonly ReadOnlySpan<byte> EndpointData = endpointData, SelectorData = selectorData,
            TablesData = tablesData, RgbSliceData = rgbSliceData, AlphaSliceData = alphaSliceData;
    }

    private static int U32(ReadOnlySpan<byte> b,int at) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b[at..]));
    private static int U64(ReadOnlySpan<byte> b,int at) => checked((int)BinaryPrimitives.ReadUInt64LittleEndian(b[at..]));
    internal static int Supercompression(ReadOnlySpan<byte> b) =>
        b.Length < 48 ? throw new InvalidDataException("Truncated KTX2 header.") : U32(b,44);

    private static ReadOnlySpan<byte> Range(ReadOnlySpan<byte> data, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > data.Length - length)
            throw new InvalidDataException("Truncated KTX2 data.");
        return data.Slice(offset, length);
    }

    internal static (string Encoding, AssetMip[] Mips) Describe(ReadOnlySpan<byte> b)
    {
        ReadOnlySpan<byte> signature = [0xab,0x4b,0x54,0x58,0x20,0x32,0x30,0xbb,0x0d,0x0a,0x1a,0x0a];
        if (b.Length < 104 || !b.StartsWith(signature) || U32(b,12) != 0 || U32(b,28) != 0 || U32(b,32) != 0 || U32(b,36) != 1)
            throw new InvalidDataException("Expected a two-dimensional Basis KTX2 image.");
        int w = U32(b,20), h = U32(b,24), count = U32(b,40), scheme = Supercompression(b);
        if (w is < 1 or > TextureLayout.MaxSide || h is < 1 or > TextureLayout.MaxSide || count < 1 || count > 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(w,h)))
            throw new InvalidDataException("Invalid KTX2 dimensions or mip count.");
        var dfd = Range(b, U32(b,48), U32(b,52));
        if (b.Length < 80 + count * 24 || dfd.Length < 13)
            throw new InvalidDataException("Truncated KTX2 level index or format descriptor.");
        string encoding = (BclCompat.ReadAt(dfd,12),scheme) switch { (163,1) => "etc1s", (166,0 or 2) => "uastc", _ => throw new NotSupportedException("Unsupported KTX2 Basis format.") };
        var mips = new AssetMip[count];
        for (int i = 0; i < count; i++)
        {
            int at = checked(80 + 24 * i), offset = U64(b,at), length = U64(b,at+8);
            if (length <= 0 || offset < 80 + count * 24 || offset > b.Length - length) throw new InvalidDataException("Invalid KTX2 level range.");
            for (int j = 0; j < i; j++)
                if (offset < mips[j].Offset + mips[j].Length && mips[j].Offset < offset + length)
                    throw new InvalidDataException("Overlapping KTX2 levels.");
            mips[i] = new(w,h,offset,length,scheme == 0 ? TextureLayout.Pitch(encoding,w) : 0);
            w = Math.Max(1,w >> 1); h = Math.Max(1,h >> 1);
        }
        return (encoding,mips);
    }

    internal static Etc1sPayload Etc1s(ReadOnlySpan<byte> container, ReadOnlySpan<byte> pixels, int level)
    {
        if (container.Length < 104) throw new InvalidDataException("Truncated BasisLZ header.");
        var global = Range(container, U64(container,64), U64(container,72));
        int count = U32(container,40), header = checked(20 + count * 20);
        if (level < 0 || level >= count || global.Length < header || U32(global,16) != 0) throw new InvalidDataException("Invalid BasisLZ global data.");
        var desc = global.Slice(20 + 20 * level,20);
        if ((U32(desc,0) & 2) != 0) throw new NotSupportedException("Animated Basis P-frames are not sprite textures.");
        int epSize = U32(global,4), selSize = U32(global,8), tableSize = U32(global,12);
        var books = global[header..];
        if (epSize > books.Length || selSize > books.Length - epSize ||
            tableSize > books.Length - epSize - selSize || U32(desc,8) == 0)
            throw new InvalidDataException("Invalid BasisLZ codebook or slice lengths.");
        return new Etc1sPayload(BinaryPrimitives.ReadUInt16LittleEndian(global),books[..epSize],
            BinaryPrimitives.ReadUInt16LittleEndian(global[2..]),books.Slice(epSize,selSize),books.Slice(checked(epSize+selSize),tableSize),
            Range(pixels,U32(desc,4),U32(desc,8)),Range(pixels,U32(desc,12),U32(desc,16)));
    }
}
