using WindEngine.Textures.Decoding.Formats;

namespace WindEngine.Textures;

internal static class TextureFormatInfo
{
    // Footprint indices follow the Khronos ASTC 2D format order.
    private static readonly (string Name, string HdrName, TextureFormat Ldr, TextureFormat Hdr)[] Astc =
    [
        ("astc4x4", "astc4x4-hdr", TextureFormats.RgbaAstc4x4UNorm, TextureFormats.RgbaAstc4x4Float),
        ("astc5x4", "astc5x4-hdr", TextureFormats.RgbaAstc5x4UNorm, TextureFormats.RgbaAstc5x4Float),
        ("astc5x5", "astc5x5-hdr", TextureFormats.RgbaAstc5x5UNorm, TextureFormats.RgbaAstc5x5Float),
        ("astc6x5", "astc6x5-hdr", TextureFormats.RgbaAstc6x5UNorm, TextureFormats.RgbaAstc6x5Float),
        ("astc6x6", "astc6x6-hdr", TextureFormats.RgbaAstc6x6UNorm, TextureFormats.RgbaAstc6x6Float),
        ("astc8x5", "astc8x5-hdr", TextureFormats.RgbaAstc8x5UNorm, TextureFormats.RgbaAstc8x5Float),
        ("astc8x6", "astc8x6-hdr", TextureFormats.RgbaAstc8x6UNorm, TextureFormats.RgbaAstc8x6Float),
        ("astc8x8", "astc8x8-hdr", TextureFormats.RgbaAstc8x8UNorm, TextureFormats.RgbaAstc8x8Float),
        ("astc10x5", "astc10x5-hdr", TextureFormats.RgbaAstc10x5UNorm, TextureFormats.RgbaAstc10x5Float),
        ("astc10x6", "astc10x6-hdr", TextureFormats.RgbaAstc10x6UNorm, TextureFormats.RgbaAstc10x6Float),
        ("astc10x8", "astc10x8-hdr", TextureFormats.RgbaAstc10x8UNorm, TextureFormats.RgbaAstc10x8Float),
        ("astc10x10", "astc10x10-hdr", TextureFormats.RgbaAstc10x10UNorm, TextureFormats.RgbaAstc10x10Float),
        ("astc12x10", "astc12x10-hdr", TextureFormats.RgbaAstc12x10UNorm, TextureFormats.RgbaAstc12x10Float),
        ("astc12x12", "astc12x12-hdr", TextureFormats.RgbaAstc12x12UNorm, TextureFormats.RgbaAstc12x12Float),
    ];

    internal static bool TryAstc(string encoding, out int index, out bool hdr)
    {
        hdr = false;
        if (encoding.StartsWith("astc", StringComparison.Ordinal))
            for (int i = 0; i < Astc.Length; i++)
            {
                hdr = encoding == Astc[i].HdrName;
                if (hdr || encoding == Astc[i].Name) { index = i; return true; }
            }
        index = -1;
        return false;
    }

    internal static bool IsPvrtc2(string encoding) => encoding is "pvrtc2-2" or "pvrtc2-4";
    internal static bool IsPvrtc1(string encoding) => encoding.StartsWith("pvrtc1-", StringComparison.Ordinal);
    internal static bool IsHdr(string encoding) => encoding is "bc6h-ufloat" or "bc6h-sfloat" || TryAstc(encoding, out _, out bool hdr) && hdr;
    internal static string CanonicalName(string encoding) => encoding switch
    {
        "pvrtc1-4-rgba" => "pvrtc1-4",
        "bc6h" => "bc6h-ufloat",
        _ => encoding
    };

    private static readonly TextureFormat Bc4 = TextureFormat.BlockCompressed(
        "BC4_UNORM", TextureComponents.R, TextureValueKind.UNorm, 8, 0, 0, 0, 4, 4, 64);
    private static readonly TextureFormat Bc5 = TextureFormat.BlockCompressed(
        "BC5_UNORM", TextureComponents.Rg, TextureValueKind.UNorm, 8, 8, 0, 0, 4, 4, 128);
    private static readonly TextureFormat EacR = TextureFormat.BlockCompressed(
        "R11_EAC_UNORM", TextureComponents.R, TextureValueKind.UNorm, 11, 0, 0, 0, 4, 4, 64);
    private static readonly TextureFormat EacRg = TextureFormat.BlockCompressed(
        "RG11_EAC_UNORM", TextureComponents.Rg, TextureValueKind.UNorm, 11, 11, 0, 0, 4, 4, 128);
    private static readonly TextureFormat Fxt1 = TextureFormat.BlockCompressed(
        "RGB_FXT1_UNORM", TextureComponents.Rgb, TextureValueKind.UNorm, 5, 5, 5, 0, 8, 4, 128);

    internal static TextureFormat Format(string encoding) => encoding switch
    {
        "rgba8888" => TextureFormats.Rgba8UNorm,
        "rgba4444" => TextureFormats.Rgba4UNorm,
        "rgba5551" => TextureFormats.Rgb5A1UNorm,
        "rgb565" => TextureFormats.Rgb565UNorm,
        "bc1" => TextureFormats.Bc1Rgba,
        "bc2" => TextureFormats.Bc2Rgba,
        "bc3" => TextureFormats.Bc3Rgba,
        "bc4" => Bc4,
        "bc5" => Bc5,
        "eac-r11" => EacR,
        "eac-rg11" => EacRg,
        "fxt1-rgb" => Fxt1,
        "bc6h-ufloat" => TextureFormats.Bc6HUFloat,
        "bc6h-sfloat" => TextureFormats.Bc6HSFloat,
        "bc7" => TextureFormats.Bc7UNorm,
        "etc1" => TextureFormats.RgbEtc1UNorm,
        "etc2-rgb" => TextureFormats.RgbEtc2UNorm,
        "etc2-rgba1" => TextureFormats.RgbA1Etc2UNorm,
        "etc2-rgba" => TextureFormats.RgbaEtc2EacUNorm,
        "atc-rgb" => TextureFormats.AtcRgb,
        "atc-rgba-explicit" => TextureFormats.AtcRgbaExplicitAlpha,
        "atc-rgba-interpolated" => TextureFormats.AtcRgbaInterpolatedAlpha,
        "pvrtc1-2-rgb" => TextureFormats.RgbPvrtcI2BppUNorm,
        "pvrtc1-2-rgba" => TextureFormats.RgbaPvrtcI2BppUNorm,
        "pvrtc1-4-rgb" => TextureFormats.RgbPvrtcI4BppUNorm,
        "pvrtc1-4" => TextureFormats.RgbaPvrtcI4BppUNorm,
        "pvrtc2-2" => TextureFormats.RgbaPvrtcII2BppUNorm,
        "pvrtc2-4" => TextureFormats.RgbaPvrtcII4BppUNorm,
        "uastc" => TextureFormats.RgbaBasisUastcLdr4x4UNorm,
        "etc1s" => TextureFormats.RgbaBasisEtc1sUNorm,
        _ when TryAstc(encoding, out int index, out bool hdr) => hdr ? Astc[index].Hdr : Astc[index].Ldr,
        _ => throw new NotSupportedException($"Unknown asset texture encoding '{encoding}'.")
    };
}
