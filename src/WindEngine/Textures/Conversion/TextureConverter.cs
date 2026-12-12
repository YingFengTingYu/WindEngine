using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Textures.Basis;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Pixels;
using WindEngine.Textures.Upload;

namespace WindEngine.Textures.Conversion;

internal static class TextureConverter
{
    // Read the bundle lazily. A valid derived cache entry needs no source stream.
    internal static ResourcePayload Read(TexturePlan plan, TextureConversionCache cache, AssetBlob blob,
        Func<bool, int, ResourcePayload> read, bool borrow)
    {
        borrow &= plan.Native; // Only native uploads can explicitly promise synchronous consumption.
        var output = plan.CacheEncoding == null
            ? read(borrow, plan.Capacity)
            : AssetDecodeBuffers.Allocate(plan.StorageLength, plan.Capacity, borrow);
        try
        {
            if (plan.CacheEncoding != null)
            {
                string key = cache.GetKey(blob.Hash, blob.BundleHash, plan.Source, plan.CacheEncoding, plan.StorageLevels.Length);
                if (!cache.TryRead(key, output.WritableBytes))
                {
                    using var input = read(true, 0);
                    ConvertSource(plan, input.Bytes.Span, output.WritableBytes);
                    cache.Put(key, output.Bytes.Span);
                }
            }
            // The storage and upload layouts share a single exclusive allocation.
            output.Bytes = PixelConverter.PrepareLayout(plan, output.Bytes, output.WritableStorage);
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static void ConvertSource(TexturePlan plan, ReadOnlySpan<byte> source, Span<byte> output)
    {
        var info = plan.Source;
        if (info.Encoding is "uastc" or "etc1s")
        {
            var layout = BasisContainer.Describe(source);
            if (layout.Encoding != info.Encoding || !layout.Mips.AsSpan().SequenceEqual(info.Mips))
                throw new InvalidDataException("Basis payload differs from bundle layout.");
            BasisTranscoder.Transcode(source, info, BasisCapabilities.Parse(plan.CacheEncoding), plan.StorageLevels, output);
            return;
        }
        for (int i = 0; i < plan.StorageLevels.Length; i++)
        {
            var mip = plan.StorageLevels[i];
            TextureDecoder.Decode(info.Encoding, source, info.Mips[i], i, output.Slice((int)mip.Offset, mip.Length));
        }
    }
}
