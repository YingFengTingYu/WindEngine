// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using WindEngine.Textures.Decoding.Colors;

namespace WindEngine.Textures.Decoding.Codecs;

internal static class ExplicitAlphaBlock
{

    internal static void Decode(ReadOnlySpan<byte> block, Span<Rgba8UNorm> pixels)
    {
        for (int i = 0; i < 8; i++)
        {
            pixels[2 * i].Alpha = (byte)((block[i] & 15) * 17);
            pixels[2 * i + 1].Alpha = (byte)((block[i] >> 4) * 17);
        }
    }
}
