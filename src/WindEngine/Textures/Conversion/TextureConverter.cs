using WindEngine.Assets;
using WindEngine.Resources;
using WindEngine.Textures.Basis;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Pixels;
using WindEngine.Textures.Upload;

namespace WindEngine.Textures.Conversion;

internal static class TextureConverter
{
    internal static ResourcePayload Read(TexturePlan plan, TextureConversionCache cache, AssetDecodeBuffers buffers,
        Stream stream, AssetBlob blob, AssetTextureInfo info, bool borrow, AssetPackage package = null)
    {
        // The borrowing contract covers CreateAssetTexture only. Generic image drivers may retain the array.
        borrow &= plan.Native;
        if (plan.CacheEncoding != null)
            return ReadConverted(plan, cache, buffers, stream, blob, info, blob.Hash, borrow, null, package);
        using var opened = stream == null ? package.OpenBlob(blob) : null;
        var payload = buffers.Read(stream ?? opened, blob, info, borrow, plan.Capacity);
        try { payload.Prepared = PixelConverter.PrepareLayout(plan, payload); return payload; }
        catch { payload.Dispose(); throw; }
    }

    internal static PreparedTexture Prepare(TexturePlan plan, ResourcePayload source, TextureConversionCache cache)
    {
        if (plan.CacheEncoding == null) return PixelConverter.PrepareLayout(plan, source);
        using var payload = ReadConverted(plan, cache, null, null, null, source.Texture, source.BlobHash, false, source);
        return payload.Prepared.Value;
    }

    private static ResourcePayload ReadConverted(TexturePlan plan, TextureConversionCache cache, AssetDecodeBuffers buffers,
        Stream stream, AssetBlob blob, AssetTextureInfo info, string hash, bool borrow, ResourcePayload source, AssetPackage package = null)
    {
        string key = cache.GetKey(hash, blob?.BundleHash, info, plan.CacheEncoding, plan.StorageLevels.Length);
        var output = buffers?.Allocate(info, hash, plan.StorageLength, plan.Capacity, borrow)
            ?? new ResourcePayload(GC.AllocateUninitializedArray<byte>(plan.Capacity), null, plan.StorageLength) { Texture = info };
        try
        {
            if (!cache.TryRead(key, output.WritableBytes))
            {
                using var opened = source == null && stream == null ? package.OpenBlob(blob) : null;
                using var input = source == null ? buffers.Read(stream ?? opened, blob, info, true) : null;
                ConvertSource(plan, source ?? input, output.WritableBytes);
                cache.Put(key, output.Bytes.Span);
            }
            output.Prepared = PixelConverter.PrepareLayout(plan, output);
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static void ConvertSource(TexturePlan plan, ResourcePayload source, Span<byte> output)
    {
        var info = source.Texture;
        if (info.Encoding is "uastc" or "etc1s")
        {
            var layout = BasisContainer.Describe(source.Bytes.Span);
            if (layout.Encoding != info.Encoding || !layout.Mips.AsSpan().SequenceEqual(info.Mips))
                throw new InvalidDataException("Basis payload differs from bundle layout.");
            BasisTranscoder.Transcode(source.Bytes.Span, info, BasisCapabilities.Parse(plan.CacheEncoding), plan.StorageLevels, output);
            return;
        }
        for (int i = 0; i < plan.StorageLevels.Length; i++)
        {
            var mip = plan.StorageLevels[i];
            TextureDecoder.Decode(info.Encoding, source.Bytes.Span, info.Mips[i], i, output.Slice((int)mip.Offset, mip.Length));
        }
    }
}
