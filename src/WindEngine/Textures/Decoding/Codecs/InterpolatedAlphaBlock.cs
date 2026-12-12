// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Buffers.Binary;

namespace WindEngine.Textures.Decoding.Codecs;

// DXT5 and ATC share the two BC3 alpha ramps. Keep the rounding used by each
// software decoder in the encoder's error metric as well.
internal static class InterpolatedAlphaBlock
{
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
