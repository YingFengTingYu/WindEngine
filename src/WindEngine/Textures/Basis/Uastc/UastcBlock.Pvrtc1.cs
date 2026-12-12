using WindEngine.Textures.Basis.Shared;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Basis.Uastc;

internal static partial class UastcBlock
{
    internal static void GetPvrtc1Statistics(ReadOnlySpan<byte> block, bool rgba, Span<int> luma,
        out BasisPvrtc1.Color low, out BasisPvrtc1.Color high)
    {
        if (!TryDecodeModeIndex(block, out int mode, out _) || mode == ReservedModeIndex)
            throw new InvalidDataException("Invalid UASTC block.");

        Span<Rgba8> pixels = stackalloc Rgba8[16];
        DecodeBlock(block, pixels);
        low = new(255, 255, 255, 255);
        high = default;
        for (int i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            var color = new BasisPvrtc1.Color(p.Red, p.Green, p.Blue, p.Alpha);
            low = low.Min(color);
            high = high.Max(color);
            if (!luma.IsEmpty) luma[i] = p.Red + p.Green + p.Blue + (rgba ? p.Alpha : 0);
        }
    }
}
