using WindEngine.Textures.Decoding;
using WindEngine.Textures.Layout;

namespace WindEngine.Textures.Upload;

// Storage describes the bytes read from the bundle or .tex. Upload describes the bytes passed to the driver.
internal readonly record struct TexturePlan(AssetTextureInfo Source, string CacheEncoding, string StorageEncoding, AssetMip[] StorageLevels,
    int StorageLength, string UploadEncoding, AssetMip[] UploadLevels, int UploadLength, int[] PhysicalOrder, bool Native)
{
    internal PreparedTexture Prepared(ReadOnlyMemory<byte> bytes) => new(UploadEncoding, UploadLevels, bytes, Native);
    internal int Capacity => Math.Max(StorageLength, UploadLength);
}
internal readonly record struct PreparedTexture(string Encoding, AssetMip[] Levels, ReadOnlyMemory<byte> Data, bool Native)
{
    // Immutable texture reads may end in the middle of a row. Decode only the requested pixels.
    internal void ReadPixels(Rect region, Span<byte> rgba)
    {
        if (!TextureLayout.IsPixelLayout(Encoding)) throw new NotSupportedException(Encoding);
        var mip = Levels[0];
        int offset = checked((int)mip.Offset + region.Y * mip.RowPitch + region.X * TextureLayout.Pitch(Encoding, 1));
        int rows = Math.DivRem(rgba.Length / 4, region.Width, out int tail);
        if (rows != 0)
            TextureDecoder.DecodePitched(Encoding, Data.Span[offset..], region.Width, rows, mip.RowPitch, rgba);
        if (tail != 0)
            TextureDecoder.DecodePitched(Encoding, Data.Span[(offset + rows * mip.RowPitch)..], tail, 1, mip.RowPitch, rgba[^(tail * 4)..]);
    }
}
