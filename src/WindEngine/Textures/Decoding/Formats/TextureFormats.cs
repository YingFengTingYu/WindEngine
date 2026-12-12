// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Formats;

internal static class TextureFormats
{

    public static readonly TextureFormat Rgb565UNorm =
        TextureFormat.Uncompressed("RGB565_UNORM", TextureComponents.Rgb, TextureValueKind.UNorm, 5, 6, 5);

    public static readonly TextureFormat Rgba4UNorm =
        TextureFormat.Uncompressed("RGBA4_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 4, 4, 4, 4);

    public static readonly TextureFormat Rgb5A1UNorm =
        TextureFormat.Uncompressed("RGB5_A1_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 5, 5, 5, 1);

    public static readonly TextureFormat Rgba8UNorm =
        TextureFormat.Uncompressed("RGBA8_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 8);

    public static readonly TextureFormat RgbPvrtcI2BppUNorm =
        TextureFormat.BlockCompressed("RGB_PVRTC1_2BPP_UNORM", TextureComponents.Rgb, TextureValueKind.UNorm, 5, 5, 4, 0, 8, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbPvrtcI2BppSrgb =
        TextureFormat.BlockCompressed("RGB_PVRTC1_2BPP_SRGB", TextureComponents.Rgb, TextureValueKind.Srgb, 5, 5, 4, 0, 8, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbaPvrtcI2BppUNorm =
        TextureFormat.BlockCompressed("RGBA_PVRTC1_2BPP_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 5, 5, 4, 3, 8, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbaPvrtcI2BppSrgb =
        TextureFormat.BlockCompressed("RGBA_PVRTC1_2BPP_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 5, 5, 4, 3, 8, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbPvrtcI4BppUNorm =
        TextureFormat.BlockCompressed("RGB_PVRTC1_4BPP_UNORM", TextureComponents.Rgb, TextureValueKind.UNorm, 5, 5, 4, 0, 4, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbPvrtcI4BppSrgb =
        TextureFormat.BlockCompressed("RGB_PVRTC1_4BPP_SRGB", TextureComponents.Rgb, TextureValueKind.Srgb, 5, 5, 4, 0, 4, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbaPvrtcI4BppUNorm =
        TextureFormat.BlockCompressed("RGBA_PVRTC1_4BPP_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 5, 5, 4, 3, 4, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbaPvrtcI4BppSrgb =
        TextureFormat.BlockCompressed("RGBA_PVRTC1_4BPP_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 5, 5, 4, 3, 4, 4, 64, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbaPvrtcII2BppUNorm =
        TextureFormat.BlockCompressed("RGBA_PVRTC2_2BPP_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 5, 5, 4, 3, 8, 4, 64, TexturePayloadSizeMode.PvrtcII);

    public static readonly TextureFormat RgbaPvrtcII2BppSrgb =
        TextureFormat.BlockCompressed("RGBA_PVRTC2_2BPP_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 5, 5, 4, 3, 8, 4, 64, TexturePayloadSizeMode.PvrtcII);

    public static readonly TextureFormat RgbaPvrtcII4BppUNorm =
        TextureFormat.BlockCompressed("RGBA_PVRTC2_4BPP_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 5, 5, 4, 3, 4, 4, 64, TexturePayloadSizeMode.PvrtcII);

    public static readonly TextureFormat RgbaPvrtcII4BppSrgb =
        TextureFormat.BlockCompressed("RGBA_PVRTC2_4BPP_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 5, 5, 4, 3, 4, 4, 64, TexturePayloadSizeMode.PvrtcII);

    public static readonly TextureFormat RgbPvrtcI6BppFloat =
        TextureFormat.BlockCompressed("RGB_PVRTC1_6BPP_FLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 8, 4, 192, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbPvrtcI8BppFloat =
        TextureFormat.BlockCompressed("RGB_PVRTC1_8BPP_FLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 4, 4, 128, TexturePayloadSizeMode.PvrtcI);

    public static readonly TextureFormat RgbPvrtcII6BppFloat =
        TextureFormat.BlockCompressed("RGB_PVRTC2_6BPP_FLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 8, 4, 192, TexturePayloadSizeMode.PvrtcII);

    public static readonly TextureFormat RgbPvrtcII8BppFloat =
        TextureFormat.BlockCompressed("RGB_PVRTC2_8BPP_FLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 4, 4, 128, TexturePayloadSizeMode.PvrtcII);

    public static readonly TextureFormat RgbEtc1UNorm =
        TextureFormat.BlockCompressed("RGB_ETC1_UNORM", TextureComponents.Rgb, TextureValueKind.UNorm, 8, 8, 8, 0, 4, 4, 64);

    public static readonly TextureFormat RgbEtc2UNorm =
        TextureFormat.BlockCompressed("RGB_ETC2_UNORM", TextureComponents.Rgb, TextureValueKind.UNorm, 8, 8, 8, 0, 4, 4, 64);

    public static readonly TextureFormat RgbEtc2Srgb =
        TextureFormat.BlockCompressed("RGB_ETC2_SRGB", TextureComponents.Rgb, TextureValueKind.Srgb, 8, 8, 8, 0, 4, 4, 64);

    public static readonly TextureFormat RgbA1Etc2UNorm =
        TextureFormat.BlockCompressed("RGB_A1_ETC2_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 1, 4, 4, 64);

    public static readonly TextureFormat RgbA1Etc2Srgb =
        TextureFormat.BlockCompressed("RGB_A1_ETC2_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 8, 8, 8, 1, 4, 4, 64);

    public static readonly TextureFormat RgbaEtc2EacUNorm =
        TextureFormat.BlockCompressed("RGBA_ETC2_EAC_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat RgbaEtc2EacSrgb =
        TextureFormat.BlockCompressed("RGBA_ETC2_EAC_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat R11EacUNorm =
        TextureFormat.BlockCompressed("R11_EAC_UNORM", TextureComponents.R, TextureValueKind.UNorm, 11, 0, 0, 0, 4, 4, 64);

    public static readonly TextureFormat R11EacSNorm =
        TextureFormat.BlockCompressed("R11_EAC_SNORM", TextureComponents.R, TextureValueKind.SNorm, 11, 0, 0, 0, 4, 4, 64);

    public static readonly TextureFormat Rg11EacUNorm =
        TextureFormat.BlockCompressed("RG11_EAC_UNORM", TextureComponents.Rg, TextureValueKind.UNorm, 11, 11, 0, 0, 4, 4, 128);

    public static readonly TextureFormat Rg11EacSNorm =
        TextureFormat.BlockCompressed("RG11_EAC_SNORM", TextureComponents.Rg, TextureValueKind.SNorm, 11, 11, 0, 0, 4, 4, 128);

    public static readonly TextureFormat RgbaBasisEtc1sUNorm =
        TextureFormat.BlockCompressed("RGBA_BASIS_ETC1S_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat Bc6HUFloat =
        TextureFormat.BlockCompressed("BC6H_UFLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 4, 4, 128);

    public static readonly TextureFormat Bc6HSFloat =
        TextureFormat.BlockCompressed("BC6H_SFLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 4, 4, 128);

    public static readonly TextureFormat Bc7UNorm =
        TextureFormat.BlockCompressed("BC7_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat Bc7Srgb =
        TextureFormat.BlockCompressed("BC7_SRGB", TextureComponents.Rgba, TextureValueKind.Srgb, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat RgbBptcUFloat =
        TextureFormat.BlockCompressed("RGB_BPTC_UNSIGNED_FLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 4, 4, 128);

    public static readonly TextureFormat RgbBptcSFloat =
        TextureFormat.BlockCompressed("RGB_BPTC_SIGNED_FLOAT", TextureComponents.Rgb, TextureValueKind.Float, 16, 16, 16, 0, 4, 4, 128);

    public static readonly TextureFormat RgbaBptcUNorm =
        TextureFormat.BlockCompressed("RGBA_BPTC_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat RgbaBptcSrgb =
        TextureFormat.BlockCompressed("SRGB_ALPHA_BPTC_UNORM", TextureComponents.Rgba, TextureValueKind.Srgb, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat Dxn =
        TextureFormat.BlockCompressed("DXN", TextureComponents.Rg, TextureValueKind.UNorm, 8, 8, 0, 0, 4, 4, 128);

    public static readonly TextureFormat Ctx1 =
        TextureFormat.BlockCompressed("CTX1", TextureComponents.Rg, TextureValueKind.UNorm, 8, 8, 0, 0, 4, 4, 64);

    public static readonly TextureFormat AtcRgb =
        TextureFormat.BlockCompressed(
            "ATC_RGB_UNORM",
            TextureComponents.Rgb,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            0,
            4,
            4,
            64);

    public static readonly TextureFormat AtcRgbaExplicitAlpha =
        TextureFormat.BlockCompressed(
            "ATC_RGBA_EXPLICIT_ALPHA_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            4,
            4,
            4,
            128);

    public static readonly TextureFormat AtcRgbaInterpolatedAlpha =
        TextureFormat.BlockCompressed(
            "ATC_RGBA_INTERPOLATED_ALPHA_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            8,
            4,
            4,
            128);

    public static readonly TextureFormat Bc1Rgb =
        TextureFormat.BlockCompressed(
            "BC1_RGB_UNORM",
            TextureComponents.Rgb,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            0,
            4,
            4,
            64);

    public static readonly TextureFormat Bc1RgbSrgb =
        TextureFormat.BlockCompressed(
            "BC1_RGB_SRGB",
            TextureComponents.Rgb,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            0,
            4,
            4,
            64);

    public static readonly TextureFormat Bc1Rgba =
        TextureFormat.BlockCompressed(
            "BC1_RGBA_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            1,
            4,
            4,
            64);

    public static readonly TextureFormat Bc1RgbaSrgb =
        TextureFormat.BlockCompressed(
            "BC1_RGBA_SRGB",
            TextureComponents.Rgba,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            1,
            4,
            4,
            64);

    public static readonly TextureFormat Bc2Rgba =
        TextureFormat.BlockCompressed(
            "BC2_RGBA_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            4,
            4,
            4,
            128);

    public static readonly TextureFormat Bc2RgbaSrgb =
        TextureFormat.BlockCompressed(
            "BC2_RGBA_SRGB",
            TextureComponents.Rgba,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            4,
            4,
            4,
            128);

    public static readonly TextureFormat Bc3Rgba =
        TextureFormat.BlockCompressed(
            "BC3_RGBA_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            8,
            4,
            4,
            128);

    public static readonly TextureFormat Bc3RgbaSrgb =
        TextureFormat.BlockCompressed(
            "BC3_RGBA_SRGB",
            TextureComponents.Rgba,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            8,
            4,
            4,
            128);

    public static readonly TextureFormat Dxt1Rgb =
        TextureFormat.BlockCompressed(
            "RGB_DXT1_UNORM",
            TextureComponents.Rgb,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            0,
            4,
            4,
            64);

    public static readonly TextureFormat Dxt1RgbSrgb =
        TextureFormat.BlockCompressed(
            "RGB_DXT1_SRGB",
            TextureComponents.Rgb,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            0,
            4,
            4,
            64);

    public static readonly TextureFormat Dxt1Rgba =
        TextureFormat.BlockCompressed(
            "RGBA_DXT1_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            1,
            4,
            4,
            64);

    public static readonly TextureFormat Dxt1RgbaSrgb =
        TextureFormat.BlockCompressed(
            "RGBA_DXT1_SRGB",
            TextureComponents.Rgba,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            1,
            4,
            4,
            64);

    public static readonly TextureFormat Dxt2Rgba =
        TextureFormat.BlockCompressed(
            "RGBA_DXT2_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            4,
            4,
            4,
            128);

    public static readonly TextureFormat Dxt3Rgba =
        TextureFormat.BlockCompressed(
            "RGBA_DXT3_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            4,
            4,
            4,
            128);

    public static readonly TextureFormat Dxt3RgbaSrgb =
        TextureFormat.BlockCompressed(
            "RGBA_DXT3_SRGB",
            TextureComponents.Rgba,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            4,
            4,
            4,
            128);

    public static readonly TextureFormat Dxt3A =
        TextureFormat.BlockCompressed("DXT3A", TextureComponents.Alpha, TextureValueKind.UNorm, 0, 0, 0, 4, 4, 4, 64);

    public static readonly TextureFormat Dxt3A1111 =
        TextureFormat.BlockCompressed("DXT3A_1111", TextureComponents.Rgba, TextureValueKind.UNorm, 1, 1, 1, 1, 4, 4, 64);

    public static readonly TextureFormat Dxt4Rgba =
        TextureFormat.BlockCompressed(
            "RGBA_DXT4_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            8,
            4,
            4,
            128);

    public static readonly TextureFormat Dxt5Rgba =
        TextureFormat.BlockCompressed(
            "RGBA_DXT5_UNORM",
            TextureComponents.Rgba,
            TextureValueKind.UNorm,
            5,
            6,
            5,
            8,
            4,
            4,
            128);

    public static readonly TextureFormat Dxt5Xgbr = Dxt5Swizzled("DXT5_xGBR", 8, 6, 5);
    public static readonly TextureFormat Dxt5Rxbg = Dxt5Swizzled("DXT5_RxBG", 5, 8, 5);
    public static readonly TextureFormat Dxt5Rbxg = Dxt5Swizzled("DXT5_RBxG", 5, 8, 6);
    public static readonly TextureFormat Dxt5Xrbg = Dxt5Swizzled("DXT5_xRBG", 6, 8, 5);
    public static readonly TextureFormat Dxt5Rgxb = Dxt5Swizzled("DXT5_RGxB", 5, 6, 8);
    public static readonly TextureFormat Dxt5Xgxr = Dxt5Swizzled("DXT5_xGxR", 8, 6, 0);
    public static readonly TextureFormat Ati2NDxt5 = Dxt5Swizzled("ATI2N_DXT5", 8, 6, 0);

    public static readonly TextureFormat Dxt5A =
        TextureFormat.BlockCompressed("DXT5A", TextureComponents.Alpha, TextureValueKind.UNorm, 0, 0, 0, 8, 4, 4, 64);

    public static readonly TextureFormat Dxt5RgbaSrgb =
        TextureFormat.BlockCompressed(
            "RGBA_DXT5_SRGB",
            TextureComponents.Rgba,
            TextureValueKind.Srgb,
            5,
            6,
            5,
            8,
            4,
            4,
            128);

    public static readonly TextureFormat RgbaAstc4x4UNorm =
        Astc("RGBA_ASTC_4X4_UNORM", TextureValueKind.UNorm, 4, 4, 8);

    public static readonly TextureFormat RgbaAstc4x4Srgb =
        Astc("RGBA_ASTC_4X4_SRGB", TextureValueKind.Srgb, 4, 4, 8);

    public static readonly TextureFormat RgbaAstc4x4Float =
        Astc("RGBA_ASTC_4X4_FLOAT", TextureValueKind.Float, 4, 4, 16);

    public static readonly TextureFormat RgbaBasisUastcLdr4x4UNorm =
        TextureFormat.BlockCompressed("RGBA_BASIS_UASTC_LDR_4X4_UNORM", TextureComponents.Rgba, TextureValueKind.UNorm, 8, 8, 8, 8, 4, 4, 128);

    public static readonly TextureFormat RgbaAstc5x4UNorm =
        Astc("RGBA_ASTC_5X4_UNORM", TextureValueKind.UNorm, 5, 4, 8);

    public static readonly TextureFormat RgbaAstc5x4Srgb =
        Astc("RGBA_ASTC_5X4_SRGB", TextureValueKind.Srgb, 5, 4, 8);

    public static readonly TextureFormat RgbaAstc5x4Float =
        Astc("RGBA_ASTC_5X4_FLOAT", TextureValueKind.Float, 5, 4, 16);

    public static readonly TextureFormat RgbaAstc5x5UNorm =
        Astc("RGBA_ASTC_5X5_UNORM", TextureValueKind.UNorm, 5, 5, 8);

    public static readonly TextureFormat RgbaAstc5x5Srgb =
        Astc("RGBA_ASTC_5X5_SRGB", TextureValueKind.Srgb, 5, 5, 8);

    public static readonly TextureFormat RgbaAstc5x5Float =
        Astc("RGBA_ASTC_5X5_FLOAT", TextureValueKind.Float, 5, 5, 16);

    public static readonly TextureFormat RgbaAstc6x5UNorm =
        Astc("RGBA_ASTC_6X5_UNORM", TextureValueKind.UNorm, 6, 5, 8);

    public static readonly TextureFormat RgbaAstc6x5Srgb =
        Astc("RGBA_ASTC_6X5_SRGB", TextureValueKind.Srgb, 6, 5, 8);

    public static readonly TextureFormat RgbaAstc6x5Float =
        Astc("RGBA_ASTC_6X5_FLOAT", TextureValueKind.Float, 6, 5, 16);

    public static readonly TextureFormat RgbaAstc6x6UNorm =
        Astc("RGBA_ASTC_6X6_UNORM", TextureValueKind.UNorm, 6, 6, 8);

    public static readonly TextureFormat RgbaAstc6x6Srgb =
        Astc("RGBA_ASTC_6X6_SRGB", TextureValueKind.Srgb, 6, 6, 8);

    public static readonly TextureFormat RgbaAstc6x6Float =
        Astc("RGBA_ASTC_6X6_FLOAT", TextureValueKind.Float, 6, 6, 16);

    public static readonly TextureFormat RgbaAstc8x5UNorm =
        Astc("RGBA_ASTC_8X5_UNORM", TextureValueKind.UNorm, 8, 5, 8);

    public static readonly TextureFormat RgbaAstc8x5Srgb =
        Astc("RGBA_ASTC_8X5_SRGB", TextureValueKind.Srgb, 8, 5, 8);

    public static readonly TextureFormat RgbaAstc8x5Float =
        Astc("RGBA_ASTC_8X5_FLOAT", TextureValueKind.Float, 8, 5, 16);

    public static readonly TextureFormat RgbaAstc8x6UNorm =
        Astc("RGBA_ASTC_8X6_UNORM", TextureValueKind.UNorm, 8, 6, 8);

    public static readonly TextureFormat RgbaAstc8x6Srgb =
        Astc("RGBA_ASTC_8X6_SRGB", TextureValueKind.Srgb, 8, 6, 8);

    public static readonly TextureFormat RgbaAstc8x6Float =
        Astc("RGBA_ASTC_8X6_FLOAT", TextureValueKind.Float, 8, 6, 16);

    public static readonly TextureFormat RgbaAstc8x8UNorm =
        Astc("RGBA_ASTC_8X8_UNORM", TextureValueKind.UNorm, 8, 8, 8);

    public static readonly TextureFormat RgbaAstc8x8Srgb =
        Astc("RGBA_ASTC_8X8_SRGB", TextureValueKind.Srgb, 8, 8, 8);

    public static readonly TextureFormat RgbaAstc8x8Float =
        Astc("RGBA_ASTC_8X8_FLOAT", TextureValueKind.Float, 8, 8, 16);

    public static readonly TextureFormat RgbaAstc10x5UNorm =
        Astc("RGBA_ASTC_10X5_UNORM", TextureValueKind.UNorm, 10, 5, 8);

    public static readonly TextureFormat RgbaAstc10x5Srgb =
        Astc("RGBA_ASTC_10X5_SRGB", TextureValueKind.Srgb, 10, 5, 8);

    public static readonly TextureFormat RgbaAstc10x5Float =
        Astc("RGBA_ASTC_10X5_FLOAT", TextureValueKind.Float, 10, 5, 16);

    public static readonly TextureFormat RgbaAstc10x6UNorm =
        Astc("RGBA_ASTC_10X6_UNORM", TextureValueKind.UNorm, 10, 6, 8);

    public static readonly TextureFormat RgbaAstc10x6Srgb =
        Astc("RGBA_ASTC_10X6_SRGB", TextureValueKind.Srgb, 10, 6, 8);

    public static readonly TextureFormat RgbaAstc10x6Float =
        Astc("RGBA_ASTC_10X6_FLOAT", TextureValueKind.Float, 10, 6, 16);

    public static readonly TextureFormat RgbaAstc10x8UNorm =
        Astc("RGBA_ASTC_10X8_UNORM", TextureValueKind.UNorm, 10, 8, 8);

    public static readonly TextureFormat RgbaAstc10x8Srgb =
        Astc("RGBA_ASTC_10X8_SRGB", TextureValueKind.Srgb, 10, 8, 8);

    public static readonly TextureFormat RgbaAstc10x8Float =
        Astc("RGBA_ASTC_10X8_FLOAT", TextureValueKind.Float, 10, 8, 16);

    public static readonly TextureFormat RgbaAstc10x10UNorm =
        Astc("RGBA_ASTC_10X10_UNORM", TextureValueKind.UNorm, 10, 10, 8);

    public static readonly TextureFormat RgbaAstc10x10Srgb =
        Astc("RGBA_ASTC_10X10_SRGB", TextureValueKind.Srgb, 10, 10, 8);

    public static readonly TextureFormat RgbaAstc10x10Float =
        Astc("RGBA_ASTC_10X10_FLOAT", TextureValueKind.Float, 10, 10, 16);

    public static readonly TextureFormat RgbaAstc12x10UNorm =
        Astc("RGBA_ASTC_12X10_UNORM", TextureValueKind.UNorm, 12, 10, 8);

    public static readonly TextureFormat RgbaAstc12x10Srgb =
        Astc("RGBA_ASTC_12X10_SRGB", TextureValueKind.Srgb, 12, 10, 8);

    public static readonly TextureFormat RgbaAstc12x10Float =
        Astc("RGBA_ASTC_12X10_FLOAT", TextureValueKind.Float, 12, 10, 16);

    public static readonly TextureFormat RgbaAstc12x12UNorm =
        Astc("RGBA_ASTC_12X12_UNORM", TextureValueKind.UNorm, 12, 12, 8);

    public static readonly TextureFormat RgbaAstc12x12Srgb =
        Astc("RGBA_ASTC_12X12_SRGB", TextureValueKind.Srgb, 12, 12, 8);

    public static readonly TextureFormat RgbaAstc12x12Float =
        Astc("RGBA_ASTC_12X12_FLOAT", TextureValueKind.Float, 12, 12, 16);

    public static readonly TextureFormat RgbaAstc3x3x3UNorm =
        Astc3D("RGBA_ASTC_3X3X3_UNORM", TextureValueKind.UNorm, 3, 3, 3, 8);

    public static readonly TextureFormat RgbaAstc3x3x3Srgb =
        Astc3D("RGBA_ASTC_3X3X3_SRGB", TextureValueKind.Srgb, 3, 3, 3, 8);

    public static readonly TextureFormat RgbaAstc3x3x3Float =
        Astc3D("RGBA_ASTC_3X3X3_FLOAT", TextureValueKind.Float, 3, 3, 3, 16);

    public static readonly TextureFormat RgbaAstc4x3x3UNorm =
        Astc3D("RGBA_ASTC_4X3X3_UNORM", TextureValueKind.UNorm, 4, 3, 3, 8);

    public static readonly TextureFormat RgbaAstc4x3x3Srgb =
        Astc3D("RGBA_ASTC_4X3X3_SRGB", TextureValueKind.Srgb, 4, 3, 3, 8);

    public static readonly TextureFormat RgbaAstc4x3x3Float =
        Astc3D("RGBA_ASTC_4X3X3_FLOAT", TextureValueKind.Float, 4, 3, 3, 16);

    public static readonly TextureFormat RgbaAstc4x4x3UNorm =
        Astc3D("RGBA_ASTC_4X4X3_UNORM", TextureValueKind.UNorm, 4, 4, 3, 8);

    public static readonly TextureFormat RgbaAstc4x4x3Srgb =
        Astc3D("RGBA_ASTC_4X4X3_SRGB", TextureValueKind.Srgb, 4, 4, 3, 8);

    public static readonly TextureFormat RgbaAstc4x4x3Float =
        Astc3D("RGBA_ASTC_4X4X3_FLOAT", TextureValueKind.Float, 4, 4, 3, 16);

    public static readonly TextureFormat RgbaAstc4x4x4UNorm =
        Astc3D("RGBA_ASTC_4X4X4_UNORM", TextureValueKind.UNorm, 4, 4, 4, 8);

    public static readonly TextureFormat RgbaAstc4x4x4Srgb =
        Astc3D("RGBA_ASTC_4X4X4_SRGB", TextureValueKind.Srgb, 4, 4, 4, 8);

    public static readonly TextureFormat RgbaAstc4x4x4Float =
        Astc3D("RGBA_ASTC_4X4X4_FLOAT", TextureValueKind.Float, 4, 4, 4, 16);

    public static readonly TextureFormat RgbaAstc5x4x4UNorm =
        Astc3D("RGBA_ASTC_5X4X4_UNORM", TextureValueKind.UNorm, 5, 4, 4, 8);

    public static readonly TextureFormat RgbaAstc5x4x4Srgb =
        Astc3D("RGBA_ASTC_5X4X4_SRGB", TextureValueKind.Srgb, 5, 4, 4, 8);

    public static readonly TextureFormat RgbaAstc5x4x4Float =
        Astc3D("RGBA_ASTC_5X4X4_FLOAT", TextureValueKind.Float, 5, 4, 4, 16);

    public static readonly TextureFormat RgbaAstc5x5x4UNorm =
        Astc3D("RGBA_ASTC_5X5X4_UNORM", TextureValueKind.UNorm, 5, 5, 4, 8);

    public static readonly TextureFormat RgbaAstc5x5x4Srgb =
        Astc3D("RGBA_ASTC_5X5X4_SRGB", TextureValueKind.Srgb, 5, 5, 4, 8);

    public static readonly TextureFormat RgbaAstc5x5x4Float =
        Astc3D("RGBA_ASTC_5X5X4_FLOAT", TextureValueKind.Float, 5, 5, 4, 16);

    public static readonly TextureFormat RgbaAstc5x5x5UNorm =
        Astc3D("RGBA_ASTC_5X5X5_UNORM", TextureValueKind.UNorm, 5, 5, 5, 8);

    public static readonly TextureFormat RgbaAstc5x5x5Srgb =
        Astc3D("RGBA_ASTC_5X5X5_SRGB", TextureValueKind.Srgb, 5, 5, 5, 8);

    public static readonly TextureFormat RgbaAstc5x5x5Float =
        Astc3D("RGBA_ASTC_5X5X5_FLOAT", TextureValueKind.Float, 5, 5, 5, 16);

    public static readonly TextureFormat RgbaAstc6x5x5UNorm =
        Astc3D("RGBA_ASTC_6X5X5_UNORM", TextureValueKind.UNorm, 6, 5, 5, 8);

    public static readonly TextureFormat RgbaAstc6x5x5Srgb =
        Astc3D("RGBA_ASTC_6X5X5_SRGB", TextureValueKind.Srgb, 6, 5, 5, 8);

    public static readonly TextureFormat RgbaAstc6x5x5Float =
        Astc3D("RGBA_ASTC_6X5X5_FLOAT", TextureValueKind.Float, 6, 5, 5, 16);

    public static readonly TextureFormat RgbaAstc6x6x5UNorm =
        Astc3D("RGBA_ASTC_6X6X5_UNORM", TextureValueKind.UNorm, 6, 6, 5, 8);

    public static readonly TextureFormat RgbaAstc6x6x5Srgb =
        Astc3D("RGBA_ASTC_6X6X5_SRGB", TextureValueKind.Srgb, 6, 6, 5, 8);

    public static readonly TextureFormat RgbaAstc6x6x5Float =
        Astc3D("RGBA_ASTC_6X6X5_FLOAT", TextureValueKind.Float, 6, 6, 5, 16);

    public static readonly TextureFormat RgbaAstc6x6x6UNorm =
        Astc3D("RGBA_ASTC_6X6X6_UNORM", TextureValueKind.UNorm, 6, 6, 6, 8);

    public static readonly TextureFormat RgbaAstc6x6x6Srgb =
        Astc3D("RGBA_ASTC_6X6X6_SRGB", TextureValueKind.Srgb, 6, 6, 6, 8);

    public static readonly TextureFormat RgbaAstc6x6x6Float =
        Astc3D("RGBA_ASTC_6X6X6_FLOAT", TextureValueKind.Float, 6, 6, 6, 16);

    private static TextureFormat Dxt5Swizzled(string name, int redBits, int greenBits, int blueBits) =>
        TextureFormat.BlockCompressed(name, blueBits == 0 ? TextureComponents.Rg : TextureComponents.Rgb,
            TextureValueKind.UNorm, redBits, greenBits, blueBits, 0, 4, 4, 128);

    private static TextureFormat Astc(string name, TextureValueKind valueKind, int blockWidth, int blockHeight, int bitsPerChannel) =>
        TextureFormat.BlockCompressed(
            name,
            TextureComponents.Rgba,
            valueKind,
            bitsPerChannel,
            bitsPerChannel,
            bitsPerChannel,
            bitsPerChannel,
            blockWidth,
            blockHeight,
            128);

    private static TextureFormat Astc3D(string name, TextureValueKind valueKind, int blockWidth, int blockHeight, int blockDepth, int bitsPerChannel) =>
        TextureFormat.BlockCompressed(
            name,
            TextureComponents.Rgba,
            valueKind,
            bitsPerChannel,
            bitsPerChannel,
            bitsPerChannel,
            bitsPerChannel,
            blockWidth,
            blockHeight,
            blockDepth,
            128);
}
