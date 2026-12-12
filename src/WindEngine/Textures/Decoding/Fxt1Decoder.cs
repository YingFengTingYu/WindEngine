using System.Buffers.Binary;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class Fxt1Decoder
{
    // FXT1 field layout from GL_3DFX_texture_compression_FXT1. The two
    // halves are 4x4 texel groups, not an 8-wide row-major selector stream.
    // Only RGB is exposed: alpha-coded modes still decode color, with A=255.
    internal static void Decode(ReadOnlySpan<byte> packed, Span<Rgba8> output)
    {
        ulong low = BinaryPrimitives.ReadUInt64LittleEndian(packed);
        ulong high = BinaryPrimitives.ReadUInt64LittleEndian(packed[8..]);
        int mode = (int)(high >> 61);
        Span<Rgba8> palette = stackalloc Rgba8[8];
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
                    p[3] = new Rgba8(0, 0, 0);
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
            palette[7] = new Rgba8(0, 0, 0);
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
                palette[3] = new Rgba8(0, 0, 0);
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

    private static void FourColors(Rgba8 a, Rgba8 b, Span<Rgba8> palette)
    {
        palette[0] = a; palette[1] = Mix(a, b, 1, 3, 1); palette[2] = Mix(a, b, 2, 3, 1); palette[3] = b;
    }

    private static Rgba8 Mix(Rgba8 a, Rgba8 b, int k, int divisor, int rounding) =>
        new((byte)(((divisor - k) * a.Red + k * b.Red + rounding) / divisor),
            (byte)(((divisor - k) * a.Green + k * b.Green + rounding) / divisor),
            (byte)(((divisor - k) * a.Blue + k * b.Blue + rounding) / divisor));

    private static Rgba8 Color555(ulong high, int shift, int greenLowBit = -1)
    {
        int rgb = (int)((high >> shift) & 0x7fff);
        int green = (rgb >> 5) & 31;
        return new Rgba8(Expand5(rgb >> 10),
            greenLowBit < 0 ? Expand5(green) : (byte)((green << 3) | (greenLowBit << 2) | (green >> 3)),
            Expand5(rgb & 31));
    }

    private static byte Expand5(int v) => (byte)((v << 3) | (v >> 2));
}
