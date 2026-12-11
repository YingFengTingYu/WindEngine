using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Assets.Decoding.Codecs;
using WindEngine.Assets.Decoding.Colors;

namespace WindEngine.Assets;

// CPU fallback for compressed targets that are not covered by the existing
// decode-only codecs. Input is one mip's block bytes, already sliced by the caller.
internal static class AssetAdditionalTextureDecode
{
    internal static bool TryDecode(string encoding, ReadOnlySpan<byte> input, AssetMip mip, Span<byte> rgba)
    {
        int bytesPerBlock = encoding switch
        {
            "bc4" or "eac-r11" => 8,
            "bc5" or "eac-rg11" or "fxt1-rgb" => 16,
            _ => 0
        };
        if (bytesPerBlock == 0) return false;

        bool fxt1 = encoding == "fxt1-rgb";
        bool rg = encoding is "bc5" or "eac-rg11";
        bool eac = encoding is "eac-r11" or "eac-rg11";
        int blockWidth = fxt1 ? 8 : 4;
        const int blockHeight = 4;
        int pitch = checked(((mip.Width + blockWidth - 1) / blockWidth) * bytesPerBlock);
        int rows = (mip.Height + blockHeight - 1) / blockHeight;
        if (mip.Width <= 0 || mip.Height <= 0 || input.Length != checked(pitch * rows))
            throw new InvalidDataException("Invalid compressed texture mip length.");

        Span<Rgba8UNorm> block = stackalloc Rgba8UNorm[32];
        Span<byte> red = stackalloc byte[16], green = stackalloc byte[16];
        for (int y = 0; y < mip.Height; y += blockHeight)
        for (int x = 0; x < mip.Width; x += blockWidth)
        {
            var packed = input.Slice(y / blockHeight * pitch + x / blockWidth * bytesPerBlock, bytesPerBlock);
            if (fxt1)
                DecodeFxt1Rgb(packed, block);
            else
            {
                if (eac)
                {
                    DecodeEac(packed[..8], red);
                    if (rg) DecodeEac(packed[8..], green);
                }
                else
                {
                    DecodeBc4(packed[..8], red);
                    if (rg) DecodeBc4(packed[8..], green);
                }

                // Match sampling an unsigned GPU R/RG format: (R, G or 0, 0, 1).
                for (int i = 0; i < 16; i++)
                    block[i] = new Rgba8UNorm(red[i], rg ? green[i] : (byte)0, 0);
            }
            int cols = Math.Min(blockWidth, mip.Width - x);
            for (int r = 0; r < Math.Min(blockHeight, mip.Height - y); r++)
            {
                int offset = checked(((y + r) * mip.Width + x) * 4);
                MemoryMarshal.AsBytes(block.Slice(r * blockWidth, cols)).CopyTo(rgba.Slice(offset, cols * 4));
            }
        }
        return true;
    }

    // BC4_UNORM / ARB_texture_compression_rgtc. A BC5 block is two BC4 blocks, R then G.
    private static void DecodeBc4(ReadOnlySpan<byte> packed, Span<byte> values)
    {
        Span<byte> palette = stackalloc byte[8];
        // BC4 shares the DXT5 alpha block layout and palette.
        InterpolatedAlphaBlock.BuildPalette(packed[0], packed[1], rounded: false, palette);

        ulong selectors = BinaryPrimitives.ReadUInt64LittleEndian(packed) >> 16;
        for (int i = 0; i < 16; i++, selectors >>= 3) values[i] = palette[(int)(selectors & 7)];
    }

    // EAC_UNSIGNED_R11: the multiplier is applied in 11-bit space. Unlike ETC2
    // alpha, a zero multiplier means a modifier scale of one, not zero.
    private static void DecodeEac(ReadOnlySpan<byte> packed, Span<byte> values)
    {
        int table = (packed[1] & 15) * 8;
        int multiplier = packed[1] >> 4;
        int step = multiplier == 0 ? 1 : multiplier * 8;
        int baseline = packed[0] * 8 + 4;
        Span<byte> palette = stackalloc byte[8];
        for (int i = 0; i < 8; i++)
        {
            int sample = Math.Clamp(baseline + EacModifiers[table + i] * step, 0, 2047);
            palette[i] = (byte)((sample * 255 + 1023) / 2047);
        }

        ulong selectors = BinaryPrimitives.ReadUInt64BigEndian(packed);
        for (int x = 0; x < 4; x++)
        for (int y = 0; y < 4; y++)
            values[y * 4 + x] = palette[(int)((selectors >> (45 - (x * 4 + y) * 3)) & 7)];
    }

    private static ReadOnlySpan<sbyte> EacModifiers =>
    [
        -3, -6, -9, -15, 2, 5, 8, 14, -3, -7, -10, -13, 2, 6, 9, 12,
        -2, -5, -8, -13, 1, 4, 7, 12, -2, -4, -6, -13, 1, 3, 5, 12,
        -3, -6, -8, -12, 2, 5, 7, 11, -3, -7, -9, -11, 2, 6, 8, 10,
        -4, -7, -8, -11, 3, 6, 7, 10, -3, -5, -8, -11, 2, 4, 7, 10,
        -2, -6, -8, -10, 1, 5, 7, 9, -2, -5, -8, -10, 1, 4, 7, 9,
        -2, -4, -8, -10, 1, 3, 7, 9, -2, -5, -7, -10, 1, 4, 6, 9,
        -3, -4, -7, -10, 2, 3, 6, 9, -1, -2, -3, -10, 0, 1, 2, 9,
        -4, -6, -8, -9, 3, 5, 7, 8, -3, -5, -7, -9, 2, 4, 6, 8
    ];

    // FXT1 field layout from GL_3DFX_texture_compression_FXT1. The two
    // halves are 4x4 texel groups, not an 8-wide row-major selector stream.
    // Only RGB is exposed: alpha-coded modes still decode color, with A=255.
    private static void DecodeFxt1Rgb(ReadOnlySpan<byte> packed, Span<Rgba8UNorm> output)
    {
        ulong low = BinaryPrimitives.ReadUInt64LittleEndian(packed);
        ulong high = BinaryPrimitives.ReadUInt64LittleEndian(packed[8..]);
        int mode = (int)(high >> 61);
        Span<Rgba8UNorm> palette = stackalloc Rgba8UNorm[8];
        int selectorBits = 2, paletteRight = 0;

        if (mode >= 4) // CC_MIXED
        {
            bool alpha = (high & (1UL << 60)) != 0;
            paletteRight = 4;
            for (int half = 0; half < 2; half++)
            {
                int g1 = (int)((high >> (61 + half)) & 1);
                int g0 = g1 ^ (int)((low >> (32 * half + 1)) & 1);
                var a = Color555(high, 30 * half, alpha ? -1 : g0);
                var b = Color555(high, 30 * half + 15, g1);
                var p = palette.Slice(4 * half, 4);
                if (alpha)
                {
                    p[0] = a; p[1] = Mix(a, b, 1, 2, 0); p[2] = b;
                    p[3] = new Rgba8UNorm(0, 0, 0);
                }
                else
                    FourColors(a, b, p);
            }
        }
        else if (mode <= 1) // CC_HI: last 32 bits of selectors live in the upper word.
        {
            selectorBits = 3;
            var a = Color555(high, 32);
            var b = Color555(high, 47);
            for (int i = 0; i <= 6; i++) palette[i] = Mix(a, b, i, 6, 3);
            palette[7] = new Rgba8UNorm(0, 0, 0);
        }
        else if (mode == 2) // CC_CHROMA
        {
            for (int i = 0; i < 4; i++) palette[i] = Color555(high, i * 15);
        }
        else // CC_ALPHA: color slots remain useful in the RGB view.
        {
            var a = Color555(high, 0);
            var b = Color555(high, 15);
            var c = Color555(high, 30);
            if ((high & (1UL << 60)) != 0)
            {
                paletteRight = 4;
                FourColors(a, b, palette[..4]);
                FourColors(c, b, palette[4..]);
            }
            else
            {
                palette[0] = a; palette[1] = b; palette[2] = c;
                palette[3] = new Rgba8UNorm(0, 0, 0);
            }
        }

        // Use both words at the CC_HI boundary without reading native bitfields.
        uint mask = (1U << selectorBits) - 1;
        for (int i = 0; i < 32; i++)
        {
            int shift = i * selectorBits;
            ulong code = shift >= 64 ? high >> (shift - 64) : low >> shift;
            if (shift < 64 && shift + selectorBits > 64) code |= high << (64 - shift);
            int pixel = (i % 16 / 4) * 8 + i % 4 + (i >= 16 ? 4 : 0);
            output[pixel] = palette[(int)(code & mask) + (i >= 16 ? paletteRight : 0)];
        }
    }

    private static void FourColors(Rgba8UNorm a, Rgba8UNorm b, Span<Rgba8UNorm> palette)
    {
        palette[0] = a; palette[1] = Mix(a, b, 1, 3, 1); palette[2] = Mix(a, b, 2, 3, 1); palette[3] = b;
    }

    private static Rgba8UNorm Mix(Rgba8UNorm a, Rgba8UNorm b, int k, int divisor, int rounding) =>
        new((byte)(((divisor - k) * a.Red + k * b.Red + rounding) / divisor),
            (byte)(((divisor - k) * a.Green + k * b.Green + rounding) / divisor),
            (byte)(((divisor - k) * a.Blue + k * b.Blue + rounding) / divisor));

    private static Rgba8UNorm Color555(ulong high, int shift, int greenLowBit = -1)
    {
        int rgb = (int)((high >> shift) & 0x7fff);
        int green = (rgb >> 5) & 31;
        return new Rgba8UNorm(Expand5(rgb >> 10),
            greenLowBit < 0 ? Expand5(green) : (byte)((green << 3) | (greenLowBit << 2) | (green >> 3)),
            Expand5(rgb & 31));
    }

    private static byte Expand5(int v) => (byte)((v << 3) | (v >> 2));
}
