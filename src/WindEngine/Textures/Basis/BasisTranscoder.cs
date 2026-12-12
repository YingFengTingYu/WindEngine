using WindEngine.Textures.Basis.Etc1s;
using WindEngine.Textures.Basis.Shared;
using WindEngine.Textures.Basis.Uastc;

namespace WindEngine.Textures.Basis;

internal readonly ref struct BasisSource(ReadOnlySpan<byte> bytes, AssetTextureInfo info)
{
    internal readonly ReadOnlySpan<byte> Bytes = bytes;
    internal readonly AssetTextureInfo Texture = info;
}

internal static class BasisTranscoder
{
    internal static void Transcode(ReadOnlySpan<byte> bytes, AssetTextureInfo info,
        BasisTarget target, AssetMip[] levels, Span<byte> output)
    {
        BasisCapabilities.Validate(info, target);
        var source = new BasisSource(bytes, info);
        if (target is BasisTarget.Pvrtc1Rgb or BasisTarget.Pvrtc1Rgba)
            BasisPvrtc1.Transcode(target, source, levels, output);
        else if (info.Encoding == "etc1s")
            Etc1sTranscoder.Transcode(target, source, levels, output);
        else
            UastcTranscoder.Transcode(target, source, levels, output);
    }
}
