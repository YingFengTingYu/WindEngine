using WindEngine.Assets.Catalog;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Upload;

namespace WindEngine.Textures.Conversion;

internal static class TextureMemory
{
    internal static long Estimate(TexturePlan plan, AssetBlob blob)
    {
        var info = plan.Source;
        if (blob.Length < 128 * 1024 && info.Encoding == "rgba8888") return 0;
        long bytes = plan.Capacity + (blob.Zstd ? (long)blob.StoredLength : 0);
        if (plan.CacheEncoding == null) return bytes;
        bytes += blob.Length;
        var top = info.Mips[0];
        long blocks = (long)((top.Width + 3) / 4) * ((top.Height + 3) / 4);
        bool pvrtc = TextureFormatInfo.IsPvrtc1(plan.CacheEncoding);
        // ETC1S streams blocks from shared codebooks. Only PVRTC1 needs its neighbors again.
        if (info.Encoding == "etc1s") bytes += (2 << 20) + (pvrtc ? blocks * 16 : 0);
        // Supercompressed UASTC can expand directly into equal-sized target blocks.
        if (info.Encoding == "uastc" && top.RowPitch == 0 &&
            (plan.CacheEncoding == "rgba8888" || pvrtc || TextureFormatInfo.Get(plan.CacheEncoding).BytesPerBlock != 16))
            bytes += blocks * 16;
        if (pvrtc) bytes += blocks * sizeof(uint);
        return bytes;
    }
}
