namespace WindEngine.Assets;

internal enum UastcTarget { Astc, Bc7, Etc2, Bc3 }

internal static class BasisTranscoder
{
    private static readonly string[] targets = ["astc4x4", "bc7", "etc2-rgba", "bc3"];

    private static readonly string[] etc1sTargets = ["etc1", "etc2-rgba"];

    internal static string Select(IAssetTextureDriver driver, AssetTextureInfo texture)
    {
        if (driver == null) return null;
        foreach (string format in texture.Encoding == "etc1s" ? etc1sTargets : targets)
        {
            if (format == "etc1" && texture.Alpha != "opaque") continue;
            if (AssetTextureUpload.SupportsLayout(driver, texture, format)) return format;
        }
        return null;
    }

    internal static void Transcode(string encoding, ResourcePayload source, AssetMip[] levels, Span<byte> output)
    {
        UastcTarget direct = encoding switch
        {
            "astc4x4" => UastcTarget.Astc, "bc7" => UastcTarget.Bc7,
            "etc2-rgba" => UastcTarget.Etc2, "bc3" => UastcTarget.Bc3,
            _ => throw new NotSupportedException($"Unsupported direct UASTC target: {encoding}.")
        };
        TranscodeUastc(source, direct, levels, output);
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
}
