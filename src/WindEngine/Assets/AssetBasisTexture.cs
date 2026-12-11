namespace WindEngine.Assets;

/// <summary>Explicit block conversion of a 2D Basis KTX2 texture, including data textures.</summary>
public static class AssetBasisTexture
{
    /// <summary>
    /// Convert all mip levels to a supported GPU block format. For single-channel
    /// BC4/EAC R11, R is taken from the source red channel. For BC5/EAC RG11,
    /// the source red and alpha channels become R and G, respectively.
    /// </summary>
    /// <param name="ktx2">A 2D ETC1S or UASTC LDR 4x4 KTX2 image.</param>
    /// <param name="target">A WindEngine texture encoding such as bc4, bc5, eac-r11, or eac-rg11.</param>
    /// <param name="opaque">Set only if the input can be treated as opaque for an RGB-only target.</param>
    public static (byte[] Bytes, AssetMip[] Mips) Transcode(ReadOnlyMemory<byte> ktx2, string target, bool opaque = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        var (encoding, mips) = BasisContainer.Describe(ktx2.Span);
        target = AssetTextureCodec.CanonicalName(target);
        if (!BasisTranscoder.Supports(encoding, target) ||
            BasisTranscoder.OpaqueTarget(target) && !opaque ||
            !BasisTranscoder.SupportsSize(target, mips[0]))
            throw new NotSupportedException($"Unsupported Basis transcode from {encoding} to {target} for this texture.");
        var levels = AssetTextureUpload.PackedLevels(target, mips, out int length);
        var bytes = GC.AllocateUninitializedArray<byte>(length);
        using var payload = new ResourcePayload(ktx2) { Texture = new(encoding, opaque ? "opaque" : "unknown", "linear", mips) };
        BasisTranscoder.Transcode(target, payload, levels, bytes);
        return (bytes, levels);
    }
}
