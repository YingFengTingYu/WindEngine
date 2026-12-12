// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;

namespace WindEngine.Textures.Decoding.Codecs;

internal sealed partial class S3tcTextureCoder
{
    private enum Dxt5Swizzle { None, Xgbr, Rxbg, Rbxg, Xrbg, Rgxb, Xgxr }

    private static Dxt5Swizzle GetDxt5Swizzle(TextureFormat format)
    {
        if (format == TextureFormats.Dxt5Xgbr) return Dxt5Swizzle.Xgbr;
        if (format == TextureFormats.Dxt5Rxbg) return Dxt5Swizzle.Rxbg;
        if (format == TextureFormats.Dxt5Rbxg) return Dxt5Swizzle.Rbxg;
        if (format == TextureFormats.Dxt5Xrbg) return Dxt5Swizzle.Xrbg;
        if (format == TextureFormats.Dxt5Rgxb) return Dxt5Swizzle.Rgxb;
        if (format == TextureFormats.Dxt5Xgxr || format == TextureFormats.Ati2NDxt5) return Dxt5Swizzle.Xgxr;
        return Dxt5Swizzle.None;
    }

    private static void UnswizzleDxt5(Span<Rgba8UNorm> block, Dxt5Swizzle layout)
    {
        foreach (ref var p in block)
        {
            p = layout switch
            {
                Dxt5Swizzle.Xgbr => new(p.Alpha, p.Green, p.Blue),
                Dxt5Swizzle.Rxbg => new(p.Red, p.Alpha, p.Blue),
                Dxt5Swizzle.Rbxg => new(p.Red, p.Alpha, p.Green),
                Dxt5Swizzle.Xrbg => new(p.Green, p.Alpha, p.Blue),
                Dxt5Swizzle.Rgxb => new(p.Red, p.Green, p.Alpha),
                Dxt5Swizzle.Xgxr => new(p.Alpha, p.Green, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(layout))
            };
        }
    }
}
