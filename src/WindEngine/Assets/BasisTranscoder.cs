namespace WindEngine.Assets;

internal enum UastcTarget { Astc, Bc7, Etc2, Bc3, Etc1 }

internal static class BasisTranscoder
{
    private static readonly string[] targets = ["astc4x4", "bc7", "etc2-rgba", "bc3", "etc1"];

    private static readonly string[] etc1sTargets = ["etc1", "etc2-rgba", "bc3"];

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
            "etc1" when source.Texture.Alpha == "opaque" => UastcTarget.Etc1,
            _ => throw new NotSupportedException($"Unsupported direct UASTC target: {encoding}.")
        };
        TranscodeUastc(source, direct, levels, output);
    }

    private static void TranscodeUastc(ResourcePayload source, UastcTarget target, AssetMip[] levels, Span<byte> output)
    {
        var bytes = source.Bytes.Span;
        using var zstd = BasisContainer.Supercompression(bytes) == 2 ? new ZstdSharp.Decompressor() : null;
        const int inputBlockSize = 16;
        int targetBlockSize = target == UastcTarget.Etc1 ? 8 : 16;
        Span<byte> block = stackalloc byte[inputBlockSize];
        byte[] scratch = null;
        for (int i = 0; i < levels.Length; i++)
        {
            var mip = source.Texture.Mips[i];
            var input = bytes.Slice((int)mip.Offset, mip.Length);
            var level = levels[i];
            var dest = output.Slice((int)level.Offset, level.Length);
            int count = ((mip.Width + 3) / 4) * ((mip.Height + 3) / 4);
            int inputSize = checked(count * inputBlockSize);
            if (dest.Length != checked(count * targetBlockSize))
                throw new InvalidDataException("Invalid UASTC target mip size.");

            if (zstd != null && targetBlockSize == inputBlockSize)
            {
                // For equal-sized blocks, keep the in-place conversion fast path.
                if (zstd.Unwrap(input, dest) != inputSize) throw new InvalidDataException("Invalid compressed UASTC mip.");
                for (int offset = 0; offset < dest.Length; offset += inputBlockSize)
                {
                    var slot = dest.Slice(offset, inputBlockSize);
                    slot.CopyTo(block);
                    UastcBlock.Transcode(block, slot, target);
                }
                continue;
            }
            if (zstd != null)
            {
                if (scratch == null || scratch.Length < inputSize) scratch = GC.AllocateUninitializedArray<byte>(inputSize);
                var expanded = scratch.AsSpan(0, inputSize);
                if (zstd.Unwrap(input, expanded) != inputSize) throw new InvalidDataException("Invalid compressed UASTC mip.");
                input = expanded;
            }
            else if (input.Length != inputSize)
                throw new InvalidDataException("Invalid UASTC block count.");

            for (int b = 0; b < count; b++)
                UastcBlock.Transcode(input.Slice(b * inputBlockSize, inputBlockSize),
                    dest.Slice(b * targetBlockSize, targetBlockSize), target);
        }
    }
}
