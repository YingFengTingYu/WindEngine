using System.Buffers.Binary;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class ChannelBlockDecoder
{
    // BC4 and BC5 use the BC3 alpha ramp, but write R and optionally G.
    internal static void DecodeBc(ReadOnlySpan<byte> packed, Span<Rgba8> block)
    {
        Span<byte> red = stackalloc byte[8], green = stackalloc byte[8];
        ulong r = BcPalette(packed, red);
        if (packed.Length == 8)
        {
            for (int i = 0; i < 16; i++, r >>= 3)
                block[i] = new Rgba8(red[(int)(r & 7)], 0, 0);
            return;
        }
        ulong g = BcPalette(packed[8..], green);
        for (int i = 0; i < 16; i++, r >>= 3, g >>= 3)
            block[i] = new Rgba8(red[(int)(r & 7)], green[(int)(g & 7)], 0);
    }

    private static ulong BcPalette(ReadOnlySpan<byte> packed, Span<byte> palette)
    {
        AlphaBlock.BuildPalette(packed[0], packed[1], rounded: false, palette);
        return BinaryPrimitives.ReadUInt64LittleEndian(packed) >> 16;
    }

    internal static void DecodeEac(ReadOnlySpan<byte> packed, Span<Rgba8> block)
    {
        Span<byte> red = stackalloc byte[8], green = stackalloc byte[8];
        ulong r = EacPalette(packed, red);
        ulong g = 0;
        if (packed.Length == 16) g = EacPalette(packed[8..], green);
        else green[0] = 0;

        // EAC selectors are big endian and column-major.
        for (int i = 0; i < 16; i++, r <<= 3, g <<= 3)
            block[(i % 4) * 4 + i / 4] = new Rgba8(red[(int)(r >> 61)], green[(int)(g >> 61)], 0);
    }

    // EAC_UNSIGNED_R11: the multiplier is applied in 11-bit space. Unlike ETC2
    // alpha, a zero multiplier means a modifier scale of one, not zero.
    private static ulong EacPalette(ReadOnlySpan<byte> packed, Span<byte> palette)
    {
        int table = (packed[1] & 15) * 8;
        int multiplier = packed[1] >> 4;
        int step = multiplier == 0 ? 1 : multiplier * 8;
        int baseline = packed[0] * 8 + 4;
        for (int i = 0; i < 8; i++)
        {
            int sample = Math.Clamp(baseline + EtcTables.EacModifiers[table + i] * step, 0, 2047);
            palette[i] = (byte)((sample * 255 + 1023) / 2047);
        }

        return BinaryPrimitives.ReadUInt64BigEndian(packed) << 16;
    }
}
