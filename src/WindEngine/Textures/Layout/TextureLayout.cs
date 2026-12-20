using WindEngine.Textures.Basis;
using WindEngine.Textures.Formats;

namespace WindEngine.Textures.Layout;

internal static class TextureLayout
{
    internal const int MaxLevels = 14;
    internal const int MaxSide = 1 << (MaxLevels - 1);

    internal static bool IsSourcePixelLayout(string encoding) => encoding is "rgba8888" or "rgba4444" or "rgba5551" or "rgb565";
    internal static bool IsPixelLayout(string encoding) => IsSourcePixelLayout(encoding) ||
        encoding is "bgra8888" or "argb4444" or "bgra4444" or "argb1555" or "bgr565";

    internal static int[] PhysicalOrder(IReadOnlyList<AssetMip> mips)
    {
        var order = new int[mips.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => mips[a].Offset.CompareTo(mips[b].Offset));
        return order;
    }

    internal static AssetMip[] PackedLevels(string encoding, IReadOnlyList<AssetMip> mips, out int size, int[] order = null)
    {
        var format = TextureFormatInfo.Get(encoding);
        var levels = new AssetMip[mips.Count];
        size = 0;
        for (int index = 0; index < levels.Length; index++)
        {
            int i = order?[index] ?? index;
            var m = mips[i];
            var (pitch, length) = format.Measure(m.Width, m.Height);
            levels[i] = new(m.Width, m.Height, size, length, pitch);
            size = checked(size + length);
        }
        return levels;
    }

    internal static void ValidateStorage(AssetTextureInfo texture, int length)
    {
        var mips = texture.Mips;
        if (mips == null || mips.Count is < 1 or > MaxLevels) throw new InvalidDataException("Missing or excessive mip levels.");
        string source = texture.Encoding;
        bool basis = BasisCapabilities.IsBasis(source);
        var format = basis ? default : TextureFormatInfo.Get(source);
        for (int i = 0; i < mips.Count; i++)
        {
            var m = mips[i];
            if (m.Width is < 1 or > MaxSide || m.Height is < 1 or > MaxSide || m.Offset < 0 || m.Length <= 0 || m.Offset > length - m.Length ||
                i > 0 && (m.Width != Math.Max(1, mips[i-1].Width/2) || m.Height != Math.Max(1, mips[i-1].Height/2)))
                throw new InvalidDataException("Invalid texture mip descriptor.");
            if (i > 0 && mips[i-1].Width == 1 && mips[i-1].Height == 1)
                throw new InvalidDataException("Mip chain continues past its terminal level.");
            if (!basis && (m.RowPitch, m.Length) != format.Measure(m.Width, m.Height))
                throw new InvalidDataException("Invalid texture storage layout.");
            for (int j = 0; j < i; j++)
                if (m.Offset < mips[j].Offset + mips[j].Length && mips[j].Offset < m.Offset + m.Length)
                    throw new InvalidDataException("Overlapping texture mip levels.");
        }
    }

    internal static int Pitch(string encoding, int width) =>
        encoding == "etc1s" ? 0 : TextureFormatInfo.Get(encoding).Measure(width, 1).Pitch;

    internal static int ByteCount(string encoding, int width, int height) =>
        TextureFormatInfo.Get(encoding).Measure(width, height).Length;
}
