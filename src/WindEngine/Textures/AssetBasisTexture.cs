#nullable enable annotations
using WindEngine.Textures.Basis;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;

namespace WindEngine.Textures;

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
        BclCompat.ThrowIfNull(target);
        var (encoding, mips) = BasisContainer.Describe(ktx2.Span);
        target = TextureFormatInfo.CanonicalName(target);
        var format = BasisCapabilities.Parse(target);
        if (format == BasisTarget.Rgba32) throw new NotSupportedException("Expected a GPU block format.");
        var info = new AssetTextureInfo(encoding, opaque ? "opaque" : "unknown", "linear", mips);
        BasisCapabilities.Validate(info, format);
        var levels = TextureLayout.PackedLevels(target, mips, out int length);
        var bytes = BclCompat.AllocateUninitializedArray<byte>(length);
        BasisTranscoder.Transcode(ktx2.Span, info, format, levels, bytes);
        return (bytes, levels);
    }
}
