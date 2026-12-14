using System.Buffers.Binary;
using WindEngine.Textures.Basis.Shared;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    internal static void TranscodePvrtc1(BasisSource source, AssetMip[] levels, Span<byte> output, bool rgba)
    {
        var decoder = new BasisEtc1sBitstreamDecoder();
        var container = source.Bytes;
        byte[] scratch = null;
        uint[] endpoints = null;
        for (int i = 0; i < levels.Length; i++)
        {
            var mip = source.Texture.Mips[i];
            var payload = BasisContainer.Etc1s(container, container.Slice((int)mip.Offset, mip.Length), i);
            if (i == 0) Initialize(decoder, payload);
            int columns = (mip.Width + 3) / 4, rows = (mip.Height + 3) / 4;
            bool alpha = rgba && !payload.AlphaSliceData.IsEmpty;
            int stride = alpha ? 16 : 8;
            int size = checked(columns * rows * stride);
            if (scratch == null || scratch.Length < size) scratch = BclCompat.AllocateUninitializedArray<byte>(size);
            var blocks = scratch.AsSpan(0, size);
            decoder.Unpack(payload.RgbSliceData, columns, rows, blocks, stride, 0);
            if (alpha) decoder.Unpack(payload.AlphaSliceData, columns, rows, blocks, stride, 8);
            var level = levels[i];
            BasisPvrtc1.TranscodeMip(blocks, columns, rows, false, alpha, alpha,
                output.Slice((int)level.Offset, level.Length), ref endpoints);
        }
    }

    internal static void GetPvrtc1Statistics(ReadOnlySpan<byte> block, bool alpha, Span<int> luma,
        out BasisPvrtc1.Color low, out BasisPvrtc1.Color high)
    {
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(block[4..]);
        int intensity = BclCompat.ReadAt(block,3) >> 5, red = Expand5(BclCompat.ReadAt(block,0) >> 3), green = Expand5(BclCompat.ReadAt(block,1) >> 3), blue = Expand5(BclCompat.ReadAt(block,2) >> 3);
        int mask = SelectorMask(bits), min = 255, max = -255;
        for (int i = 0; i < 4; i++)
        {
            if (((mask >> i) & 1) == 0) continue;
            int m = Modifier(intensity, i);
            min = Math.Min(min, m);
            max = Math.Max(max, m);
        }

        uint alphaBits = 0;
        int a = 255, aIntensity = 0, minAlpha = 255, maxAlpha = 255;
        if (alpha)
        {
            alphaBits = BinaryPrimitives.ReadUInt32BigEndian(block[12..]);
            a = Expand5(BclCompat.ReadAt(block,9) >> 3);
            aIntensity = BclCompat.ReadAt(block,11) >> 5;
            int alphaMask = SelectorMask(alphaBits);
            maxAlpha = 0;
            for (int i = 0; i < 4; i++)
            {
                if (((alphaMask >> i) & 1) == 0) continue;
                int value = Math.Clamp(a + Modifier(aIntensity, i), 0, 255);
                minAlpha = Math.Min(minAlpha, value);
                maxAlpha = Math.Max(maxAlpha, value);
            }
        }

        low = new(Math.Clamp(red + min, 0, 255), Math.Clamp(green + min, 0, 255), Math.Clamp(blue + min, 0, 255), minAlpha);
        high = new(Math.Clamp(red + max, 0, 255), Math.Clamp(green + max, 0, 255), Math.Clamp(blue + max, 0, 255), maxAlpha);
        if (luma.IsEmpty) return;

        // The RGB path uses the unclamped palette sum; the RGBA path clamps RGB and alpha individually.
        for (int i = 0; i < 16; i++)
        {
            int sum = red + green + blue + 3 * Modifier(intensity, ReadSelector(bits, i));
            luma[i] = alpha ? Math.Clamp(sum, 0, 765) + Math.Clamp(a + Modifier(aIntensity, ReadSelector(alphaBits, i)), 0, 255) : sum;
        }
    }
}
