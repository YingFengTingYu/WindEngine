namespace WindEngine.Assets;

internal enum UastcTarget { Astc, Bc7, Etc2, Bc3, Etc1 }

internal static class BasisTranscoder
{
    // Color textures never automatically choose single/dual-channel data formats.
    private static readonly string[] uastcColor = ["astc4x4", "bc7", "etc2-rgba", "bc3",
        "bc1", "etc1", "pvrtc1-4-rgb", "pvrtc1-4"];
    private static readonly string[] etc1sColor = ["etc1", "etc2-rgba", "bc3", "bc1", "bc7", "astc4x4",
        "pvrtc1-4-rgb", "pvrtc1-4", "pvrtc2-4-rgb", "pvrtc2-4", "atc-rgb", "atc-rgba-interpolated", "fxt1-rgb"];

    internal static bool DataTarget(string target) => target is "bc4" or "bc5" or "eac-r11" or "eac-rg11";

    internal static bool OpaqueTarget(string target) =>
        target is "etc1" or "bc1" or "pvrtc1-4-rgb" or "pvrtc2-4-rgb" or "atc-rgb" or "fxt1-rgb";

    internal static bool Supports(string source, string target) =>
        (source == "etc1s" ? etc1sColor : uastcColor).Contains(target, StringComparer.Ordinal) || DataTarget(target);

    internal static bool SupportsSize(string target, AssetMip top) =>
        !AssetTextureCodec.IsPvrtc1(target) ||
        System.Numerics.BitOperations.IsPow2(top.Width) && System.Numerics.BitOperations.IsPow2(top.Height);

    internal static string Select(IAssetTextureDriver driver, AssetTextureInfo texture)
    {
        if (driver == null) return null;
        foreach (string format in texture.Encoding == "etc1s" ? etc1sColor : uastcColor)
        {
            if (OpaqueTarget(format) && texture.Alpha != "opaque") continue;
            if (SupportsSize(format, texture.Mips[0]) && AssetTextureUpload.SupportsLayout(driver, texture, format)) return format;
        }
        return null;
    }

    internal static void Transcode(string encoding, ResourcePayload source, AssetMip[] levels, Span<byte> output)
    {
        string input = source.Texture.Encoding;
        if (!Supports(input, encoding) ||
            OpaqueTarget(encoding) && source.Texture.Alpha != "opaque" ||
            !SupportsSize(encoding, levels[0]))
            throw new NotSupportedException($"Unsupported Basis transcode from {input} to {encoding} for this texture.");

        if (AssetTextureCodec.IsPvrtc1(encoding))
        {
            BasisPvrtc1.Transcode(encoding, source, levels, output);
            return;
        }
        if (input == "etc1s")
        {
            Etc1sTranscoder.Transcode(encoding, source, levels, output);
            return;
        }

        TranscodeUastc(source, encoding, levels, output);
    }

    private static void TranscodeBlock(string encoding, ReadOnlySpan<byte> input, Span<byte> output)
    {
        switch (encoding)
        {
            case "astc4x4": UastcBlock.Transcode(input, output, UastcTarget.Astc); break;
            case "bc7": UastcBlock.Transcode(input, output, UastcTarget.Bc7); break;
            case "etc2-rgba": UastcBlock.Transcode(input, output, UastcTarget.Etc2); break;
            case "bc3": UastcBlock.Transcode(input, output, UastcTarget.Bc3); break;
            case "etc1": UastcBlock.Transcode(input, output, UastcTarget.Etc1); break;
            default: UastcBlock.TranscodeAdditional(input, output, encoding); break;
        }
    }

    private static void TranscodeUastc(ResourcePayload source, string encoding, AssetMip[] levels, Span<byte> output)
    {
        var bytes = source.Bytes.Span;
        using var zstd = BasisContainer.Supercompression(bytes) == 2 ? new ZstdSharp.Decompressor() : null;
        const int inputBlockSize = 16;
        int targetBlockSize = AssetTextureCodec.Format(encoding).BytesPerBlock;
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
                    TranscodeBlock(encoding, block, slot);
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
                TranscodeBlock(encoding, input.Slice(b * inputBlockSize, inputBlockSize),
                    dest.Slice(b * targetBlockSize, targetBlockSize));
        }
    }
}
