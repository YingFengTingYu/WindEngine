using WindEngine.Assets;

namespace WindEngine.Textures;

internal static class TextureMemory
{
    internal static long Estimate(TexturePlan plan, AssetBlob blob, AssetTextureInfo info)
    {
        if (blob.Length < 128 * 1024 && info.Encoding == "rgba8888") return 0;
        long bytes = plan.Capacity + (blob.Zstd ? (long)blob.StoredLength : 0);
        if (plan.CacheEncoding == null) return bytes;
        bytes += blob.Length;
        var top = info.Mips[0];
        long blocks = (long)((top.Width + 3) / 4) * ((top.Height + 3) / 4);
        bool pvrtc = TextureFormatInfo.IsPvrtc1(plan.CacheEncoding);
        if (info.Encoding == "etc1s") bytes += blocks * 16 + (2 << 20);
        // Supercompressed UASTC can expand directly into equal-sized target blocks.
        if (info.Encoding == "uastc" && top.RowPitch == 0 &&
            (plan.CacheEncoding == "rgba8888" || pvrtc || TextureFormatInfo.Format(plan.CacheEncoding).BytesPerBlock != 16))
            bytes += blocks * 16;
        if (pvrtc) bytes += blocks * sizeof(uint);
        return bytes;
    }
}
