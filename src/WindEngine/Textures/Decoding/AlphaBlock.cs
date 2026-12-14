// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class AlphaBlock
{
    // BC2 and ATC explicit alpha store two 4-bit values per byte.
    internal static void DecodeExplicit(ReadOnlySpan<byte> block, Span<Rgba8> pixels)
    {
        for (int i = 0; i < 8; i++)
        {
            pixels[2 * i].Alpha = (byte)((BclCompat.ReadAt(block,i) & 15) * 17);
            pixels[2 * i + 1].Alpha = (byte)((BclCompat.ReadAt(block,i) >> 4) * 17);
        }
    }

    // ATC rounds the interpolated ramp. BC3, BC4 and BC5 truncate it.
    internal static void DecodeInterpolated(ReadOnlySpan<byte> source, Span<Rgba8> block, bool rounded)
    {
        Span<byte> palette = stackalloc byte[8];
        BuildPalette(BclCompat.ReadAt(source,0), BclCompat.ReadAt(source,1), rounded, palette);
        ulong indices = BinaryPrimitives.ReadUInt64LittleEndian(source) >> 16;
        for (int i = 0; i < 16; i++, indices >>= 3)
            block[i].Alpha = palette[(int)(indices & 7)];
    }

    internal static void BuildPalette(int a, int b, bool rounded, Span<byte> palette)
    {
        palette[0] = (byte)a;
        palette[1] = (byte)b;
        if (a > b) FillRamp(a, b, 7, rounded ? 3 : 0, palette);
        else
        {
            FillRamp(a, b, 5, rounded ? 2 : 0, palette);
            palette[6] = 0;
            palette[7] = 255;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FillRamp(int a, int b, int steps, int bias, Span<byte> palette)
    {
        int numerator = steps * a + bias;
        for (int i = 1; i < steps; i++)
        {
            numerator += b - a;
            palette[i + 1] = (byte)(numerator / steps);
        }
    }
}
