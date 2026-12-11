using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Assets.Decoding.Bitmaps;
using WindEngine.Assets.Decoding.Codecs;
using WindEngine.Assets.Decoding.Colors;
using WindEngine.Assets.Decoding.Formats;

namespace WindEngine.Assets;

public interface IAssetTextureDriver
{
    /// <summary>True when CreateAssetTexture consumes or copies the input before returning.
    /// Drivers that retain the read-only memory receive an independently owned buffer.</summary>
    bool ConsumesUploadBeforeReturn => false;
    int MaxAssetTextureWidth => 4096;
    int MaxAssetTextureHeight => 4096;
    // Immutable textures may have GPU encodings that cannot be read or edited as RGBA.
    bool NeedsAssetPixelSource(string encoding) => encoding is not ("rgba8888" or "bgra8888");
    /// <summary>Tests the exact input layout. Packed 4444 and 565 names list components from the high to low bits of a little-endian word.</summary>
    bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips);
    DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data);
}

internal static class AssetTextureCodec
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
        "pvrtc2-4" or "pvrtc2-4-rgb" => TextureFormats.RgbaPvrtcII4BppUNorm,
        "uastc" => TextureFormats.RgbaBasisUastcLdr4x4UNorm,
        "etc1s" => TextureFormats.RgbaBasisEtc1sUNorm,
        _ when TryAstc(encoding, out int index, out bool hdr) => hdr ? Astc[index].Hdr : Astc[index].Ldr,
        _ => throw new NotSupportedException($"Unknown asset texture encoding '{encoding}'.")
    };

    internal static int Pitch(string encoding, int width)
    {
        if (encoding is "rgba8888" or "bgra8888") return checked(width*4);
        if (encoding is "argb1555" or "argb4444" or "bgra4444" or "bgr565") return checked(width*2);
        if (encoding == "etc1s" || IsPvrtc1(encoding)) return 0;
        var format = Format(encoding);
        return checked((width + format.BlockWidth - 1) / format.BlockWidth * format.BytesPerBlock);
    }

    internal static int ByteCount(string encoding, int width, int height) =>
        IsPixelLayout(encoding) ? checked(Pitch(encoding, width) * height) : Format(encoding).GetByteCount(width, height);

    private static bool IsPixelLayout(string encoding) => AssetTextureUpload.IsPixelLayout(encoding);

    // A supercompressed UASTC chain reuses the largest encoded mip and one Zstd context.
    internal sealed class UastcScratch(int size) : IDisposable
    {
        private readonly byte[] bytes = GC.AllocateUninitializedArray<byte>(size);
        private readonly ZstdSharp.Decompressor decoder = new();
        internal ReadOnlySpan<byte> Expand(ReadOnlySpan<byte> input, int length)
        {
            if (decoder.Unwrap(input, bytes.AsSpan(0, length)) != length)
                throw new InvalidDataException("Invalid compressed UASTC mip.");
            return bytes.AsSpan(0, length);
        }
        public void Dispose() => decoder.Dispose();
    }

    internal static UastcScratch ScratchFor(ResourcePayload source)
    {
        if (source.Texture.Encoding != "uastc" || BasisContainer.Supercompression(source.Bytes.Span) != 2) return null;
        var first = source.Texture.Mips[0];
        return new UastcScratch(checked(((first.Width + 3) / 4) * ((first.Height + 3) / 4) * 16));
    }

    /// <summary>Decode a mip to tightly packed R, G, B, A bytes, independent of host endianness.</summary>
    internal static void Decode(string encoding, ReadOnlySpan<byte> payload, AssetMip mip,
        int level, Span<byte> output, UastcScratch scratch = null)
    {
        output = output[..checked(mip.Width * mip.Height * 4)];
        var pixels = payload.Slice(checked((int)mip.Offset), mip.Length);
        if (encoding == "etc1s")
        {
            Etc1sTranscoder.DecodeMip(payload, pixels, mip, level, output);
            return;
        }
        int length = ByteCount(encoding, mip.Width, mip.Height);
        if (encoding == "uastc" && BasisContainer.Supercompression(payload) == 2)
        {
            using var local = scratch == null ? new UastcScratch(length) : null;
            UastcBlock.DecodeRgba((scratch ?? local).Expand(pixels, length), mip.Width, mip.Height, output);
            return;
        }
        if (pixels.Length != length) throw new InvalidDataException("Invalid encoded mip length.");
        if (encoding == "uastc")
        {
            UastcBlock.DecodeRgba(pixels, mip.Width, mip.Height, output);
            return;
        }
        if (encoding is "rgba8888" or "bgra8888")
        {
            pixels.CopyTo(output);
            if (encoding == "bgra8888") AssetTextureUpload.SwapRedBlue(output);
            return;
        }
        if (encoding is "rgba4444" or "rgba5551" or "rgb565")
        {
            AssetTextureUpload.DecodePackedPixels(encoding, pixels, output);
            return;
        }

        if (AssetAdditionalTextureDecode.TryDecode(encoding, pixels, mip, output)) return;
        var format = Format(encoding);
        var view = new BitmapView<Rgba8UNorm>(MemoryMarshal.Cast<byte, Rgba8UNorm>(output), mip.Width, mip.Height);
        int pitch = format.GetRowByteCount(mip.Width);
        switch (encoding)
        {
            case "bc1": case "bc2": case "bc3":
                new S3tcTextureCoder(format).Decode(pixels, view, pitch);
                break;
            case "bc6h-ufloat": case "bc6h-sfloat": case "bc7":
                new BptcTextureCoder(format).Decode(pixels, view, pitch);
                break;
            case "etc1": case "etc2-rgb": case "etc2-rgba1": case "etc2-rgba":
                new EtcTextureCoder(format).Decode(pixels, view, pitch);
                break;
            case "atc-rgb": case "atc-rgba-explicit": case "atc-rgba-interpolated":
                new AtcTextureCoder(format).Decode(pixels, view, pitch);
                break;
            case "pvrtc1-2-rgb": case "pvrtc1-2-rgba": case "pvrtc1-4-rgb": case "pvrtc1-4":
            case "pvrtc2-2": case "pvrtc2-4": case "pvrtc2-4-rgb":
                new PvrtcTextureCoder(format).Decode(pixels, view);
                if (encoding == "pvrtc2-4-rgb")
                    for (int i = 3; i < output.Length; i += 4) output[i] = 255;
                break;
            default:
                if (!TryAstc(encoding, out _, out _))
                    throw new NotSupportedException($"Unsupported texture encoding '{encoding}'.");
                new AstcTextureCoder(format).Decode(pixels, view, pitch);
                break;
        }
    }

    internal static byte ExpandNibble(int value)
    {
        int nibble = value & 15;
        return (byte)((nibble << 4) | nibble);
    }
}
