using WindEngine.Textures.Basis;

namespace WindEngine.Textures;

internal static class TextureLayout
{
    internal static bool IsSourcePixelLayout(string encoding) => encoding is "rgba8888" or "rgba4444" or "rgba5551" or "rgb565";
    internal static bool IsPixelLayout(string encoding) => IsSourcePixelLayout(encoding) ||
        encoding is "bgra8888" or "argb4444" or "bgra4444" or "argb1555" or "bgr565";

    internal static int[] PhysicalOrder(AssetMip[] mips)
    {
        var order = new int[mips.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => mips[a].Offset.CompareTo(mips[b].Offset));
        return order;
    }

    internal static AssetMip[] PackedLevels(string encoding, AssetMip[] mips, out int size, int[] order = null)
    {
        var levels = new AssetMip[mips.Length];
        size = 0;
        for (int index = 0; index < levels.Length; index++)
        {
            int i = order?[index] ?? index;
            var m = mips[i];
            int pitch = TextureLayout.Pitch(encoding, m.Width);
            int length = TextureLayout.ByteCount(encoding, m.Width, m.Height);
            levels[i] = new(m.Width, m.Height, size, length, pitch);
            size = checked(size + length);
        }
        return levels;
    }

    internal static void ValidateStorage(AssetTextureInfo texture, int length)
    {
        var mips = texture.Mips;
        if (mips == null || mips.Length is < 1 or > 13) throw new InvalidDataException("Missing or excessive mip levels.");
        string source = texture.Encoding;
        bool basis = BasisCapabilities.IsBasis(source);
        for (int i = 0; i < mips.Length; i++)
        {
            var m = mips[i];
            if (m.Width is < 1 or > 4096 || m.Height is < 1 or > 4096 || m.Offset < 0 || m.Length <= 0 || m.Offset > length - m.Length ||
                i > 0 && (m.Width != Math.Max(1, mips[i-1].Width/2) || m.Height != Math.Max(1, mips[i-1].Height/2)))
                throw new InvalidDataException("Invalid texture mip descriptor.");
            if (i > 0 && mips[i-1].Width == 1 && mips[i-1].Height == 1)
                throw new InvalidDataException("Mip chain continues past its terminal level.");
            if (!basis && (m.RowPitch != TextureLayout.Pitch(source, m.Width) ||
                m.Length != TextureLayout.ByteCount(source, m.Width, m.Height)))
                throw new InvalidDataException("Invalid texture storage layout.");
            for (int j = 0; j < i; j++)
                if (m.Offset < mips[j].Offset + mips[j].Length && mips[j].Offset < m.Offset + m.Length)
                    throw new InvalidDataException("Overlapping texture mip levels.");
        }
    }

    internal static int Pitch(string encoding, int width)
    {
        if (encoding is "rgba8888" or "bgra8888") return checked(width*4);
        if (encoding is "argb1555" or "argb4444" or "bgra4444" or "bgr565") return checked(width*2);
        if (encoding == "etc1s" || TextureFormatInfo.IsPvrtc1(encoding)) return 0;
        var format = TextureFormatInfo.Format(encoding);
        return checked((width + format.BlockWidth - 1) / format.BlockWidth * format.BytesPerBlock);
    }

    internal static int ByteCount(string encoding, int width, int height) =>
        IsPixelLayout(encoding) ? checked(Pitch(encoding, width) * height) : TextureFormatInfo.Format(encoding).GetByteCount(width, height);
}
