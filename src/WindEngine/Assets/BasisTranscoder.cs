using System.Buffers;
using System.Runtime.InteropServices;
using TextureCompressor.Bitmaps;
using TextureCompressor.Colors;
using TextureCompressor.Registry;

namespace WindEngine.Assets;

internal enum UastcTarget { Astc, Bc7, Etc2, Bc3 }

internal static class BasisTranscoder
{
    private static readonly string[] targets = ["astc4x4", "bc7", "etc2-rgba", "bc3", "astc6x6", "pvrtc1-4", "bc1", "etc1"];

    private static readonly string[] etc1sTargets = ["etc1", "etc2-rgba", "bc3", "bc1", "bc7", "astc4x4", "astc6x6", "pvrtc1-4"];

    internal static string Select(IAssetTextureDriver driver, AssetTextureInfo texture)
    {
        if (driver == null) return null;
        foreach (string format in texture.Encoding == "etc1s" ? etc1sTargets : targets)
        {
            if (format is "bc1" or "etc1" && texture.Alpha != "opaque") continue;
            if (format == "pvrtc1-4" && (!System.Numerics.BitOperations.IsPow2((uint)texture.Mips[0].Width) ||
                !System.Numerics.BitOperations.IsPow2((uint)texture.Mips[0].Height))) continue;
            if (AssetTextureUpload.SupportsLayout(driver, texture, format)) return format;
        }
        return null;
    }

    internal static void Transcode(string encoding, ResourcePayload source, AssetMip[] levels, Span<byte> output)
    {
        UastcTarget? direct = encoding switch
        {
            "astc4x4" => UastcTarget.Astc, "bc7" => UastcTarget.Bc7,
            "etc2-rgba" => UastcTarget.Etc2, "bc3" => UastcTarget.Bc3, _ => null
        };
        if (source.Texture.Encoding == "uastc" && direct.HasValue) TranscodeUastc(source, direct.Value, levels, output);
        else EncodeBlocks(source, encoding, levels, output);
    }

    private static void TranscodeUastc(ResourcePayload source, UastcTarget target, AssetMip[] levels, Span<byte> output)
    {
        var bytes = source.Bytes.Span;
        using var zstd = BasisContainer.Supercompression(bytes) == 2 ? new ZstdSharp.Decompressor() : null;
        Span<byte> block = stackalloc byte[16];
        for (int i = 0; i < levels.Length; i++)
        {
            var mip = source.Texture.Mips[i];
            var input = bytes.Slice((int)mip.Offset, mip.Length);
            var dest = output.Slice((int)levels[i].Offset, levels[i].Length);
            if (zstd != null)
            {
                // UASTC and all supported GPU targets occupy 16 bytes per block.
                if (zstd.Unwrap(input, dest) != dest.Length) throw new InvalidDataException("Invalid compressed UASTC mip.");
                for (int offset = 0; offset < dest.Length; offset += block.Length)
                {
                    var slot = dest.Slice(offset, block.Length);
                    slot.CopyTo(block);
                    UastcBlock.Transcode(block, slot, target);
                }
            }
            else
            {
                if (input.Length != dest.Length) throw new InvalidDataException("Invalid UASTC block count.");
                for (int offset = 0; offset < dest.Length; offset += 16)
                    UastcBlock.Transcode(input.Slice(offset, 16), dest.Slice(offset, 16), target);
            }
        }
    }

    private static void EncodeBlocks(ResourcePayload source, string encoding, AssetMip[] levels, Span<byte> output)
    {
        var mips = source.Texture.Mips;
        using var compressed = AssetTextureCodec.ScratchFor(source);
        int scratchSize = checked(mips[0].Width * mips[0].Height * 4);
        // Avoid retaining a full 4096-square RGBA surface in the shared pool.
        bool pooled = scratchSize <= (8 << 20);
        byte[] scratch = pooled ? ArrayPool<byte>.Shared.Rent(scratchSize) : GC.AllocateUninitializedArray<byte>(scratchSize);
        var coder = TextureCoderManager.Global.GetCoder(AssetTextureCodec.Format(encoding));
        try
        {
            for (int i = 0; i < levels.Length; i++)
            {
                var mip = mips[i];
                var rgba = scratch.AsSpan(0, checked(mip.Width * mip.Height * 4));
                AssetTextureCodec.Decode(source.Texture.Encoding, false, source.Bytes.Span, mip, i, rgba, compressed);
                var view = new BitmapView<Rgba8UNorm>(MemoryMarshal.Cast<byte, Rgba8UNorm>(rgba), mip.Width, mip.Height);
                coder.Encode(view, output.Slice((int)levels[i].Offset, levels[i].Length));
            }
        }
        finally { if (pooled) ArrayPool<byte>.Shared.Return(scratch); }
    }
}
