using WindEngine.Textures;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Formats;

namespace WindEngine.Graphics;

internal static unsafe class D3DLegacyTexture
{
    internal const int Ati1 = 0x31495441, Ati2 = 0x32495441;

    // D3D8/9 can treat vendor FourCCs as one byte per pixel, without allocating
    // the minimum block for small or partial mips. Stop at the first such level.
    internal static int GetMipLimit(string encoding, IReadOnlyList<AssetMip> mips)
    {
        if (encoding is "bc4" or "bc5")
            for (int i = 0; i < mips.Count; i++)
                if (((mips[i].Width | mips[i].Height) & 3) != 0) return i;
        return mips.Count;
    }

    internal static bool SupportsLayout(string encoding, IReadOnlyList<AssetMip> mips, out bool compressed)
    {
        compressed = TextureFormatInfo.Get(encoding).BlockWidth > 1;
        int width = mips[0].Width, height = mips[0].Height;
        if (compressed && (((width | height) & 3) != 0 || GetMipLimit(encoding, mips) != mips.Count)) return false;
        for (int i = 0; i < mips.Count; i++)
        {
            if (mips[i].Width != width || mips[i].Height != height) return false;
            if (width == 1 && height == 1) return i == mips.Count - 1;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        return true;
    }

    // Fixed-function ATI2 can return a constant one for blue. Mask unused
    // components in the diffuse color so sprite draws match RGBA decoding.
    internal static uint ColorMask(int format) => format switch
    {
        Ati1 => 0xffff0000u,
        Ati2 => 0xffffff00u,
        _ => uint.MaxValue
    };

    private static int RowPitch(string encoding, int width, int reported)
    {
        // Some runtimes report the width instead of the byte stride of a block row.
        if (reported == width && encoding is "bc4" or "bc5")
            return TextureFormatInfo.Get(encoding).Measure(width, 4).Pitch;
        return reported;
    }

    internal static void Upload(string encoding, AssetMip level, ReadOnlySpan<byte> source, byte* bits, int reported)
    {
        var layout = TextureFormatInfo.Get(encoding);
        var (pitch, length) = layout.Measure(level.Width, level.Height);
        int stride = RowPitch(encoding, level.Width, reported);
        if (level.RowPitch != pitch || source.Length != length || stride < pitch)
            throw new InvalidDataException("Invalid Direct3D texture pitch or mip length.");

        for (int offset = 0; offset < length; offset += pitch, bits += stride)
        {
            var row = source.Slice(offset, pitch);
            var dest = new Span<byte>(bits, pitch);
            if (encoding != "bc5") row.CopyTo(dest);
            else
            {
                // ATI2 stores the green block first. BC5 stores red first.
                for (int x = 0; x < pitch; x += 16)
                {
                    row.Slice(x + 8, 8).CopyTo(dest.Slice(x, 8));
                    row.Slice(x, 8).CopyTo(dest.Slice(x + 8, 8));
                }
            }
        }
    }

    internal static void Read(string encoding, int width, int height, void* bits, int reported, Span<byte> rgba)
    {
        int stride = RowPitch(encoding, width, reported);
        int rows = TextureFormatInfo.Get(encoding).Rows(height);
        var source = new ReadOnlySpan<byte>(bits, checked(stride * rows));
        TextureDecoder.DecodePitched(encoding, source, width, height, stride, rgba);
        if (encoding == "bc5")
            for (int i = 0; i < width * height * 4; i += 4)
                (rgba[i], rgba[i + 1]) = (rgba[i + 1], rgba[i]);
    }
}
