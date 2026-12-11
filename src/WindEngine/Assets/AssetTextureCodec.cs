using System.Buffers.Binary;
using System.Runtime.InteropServices;
using TextureCompressor.Bitmaps;
using TextureCompressor.Codecs;
using TextureCompressor.Colors;
using TextureCompressor.Formats;
using TextureCompressor.Registry;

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

    internal static TextureFormat Format(string encoding) => encoding switch
    {
        "rgba8888" => TextureFormats.Rgba8UNorm,
        "rgba4444" => TextureFormats.Rgba4UNorm,
        "rgba5551" => TextureFormats.Rgb5A1UNorm,
        "rgb565" => TextureFormats.Rgb565UNorm,
        "bc1" => TextureFormats.Bc1Rgba,
        "bc2" => TextureFormats.Bc2Rgba,
        "bc3" => TextureFormats.Bc3Rgba,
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

    internal static int Pitch(string encoding, int width)
    {
        if (encoding is "rgba8888" or "bgra8888") return checked(width*4);
        if (encoding is "argb1555" or "argb4444" or "bgra4444" or "bgr565") return checked(width*2);
        if (encoding == "etc1s" || IsPvrtc1(encoding)) return 0;
        var format = Format(encoding);
        return checked((width + format.BlockWidth - 1) / format.BlockWidth * format.BytesPerBlock);
    }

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

    internal static void Decode(string encoding, bool compact, ReadOnlySpan<byte> payload, AssetMip mip,
        int level, Span<byte> target, UastcScratch scratch = null)
    {
        if (compact)
        {
            Decode<Packed4444>(encoding, payload, mip, level, target, scratch);
            // Packed4444 stores a native ushort. Keep the derived cache in the same byte layout as bundle pixels.
            if (!BitConverter.IsLittleEndian)
            {
                var words = MemoryMarshal.Cast<byte, ushort>(target[..checked(mip.Width * mip.Height * 2)]);
                BinaryPrimitives.ReverseEndianness(words, words);
            }
        }
        else Decode<Rgba8UNorm>(encoding, payload, mip, level, target, scratch);
    }

    private static void Decode<T>(string encoding, ReadOnlySpan<byte> payload, AssetMip mip, int level,
        Span<byte> output, UastcScratch scratch) where T : unmanaged, IPixel<T>
    {
        var dest = new BitmapView<T>(MemoryMarshal.Cast<byte,T>(output), mip.Width, mip.Height);
        var coder = TextureCoderManager.Global.GetCoder(Format(encoding));
        var pixels = payload.Slice(checked((int)mip.Offset), mip.Length);
        if (encoding == "etc1s")
        {
            ((IBasisEtc1sTextureCoder)coder).Decode(BasisContainer.Etc1s(payload, pixels, level), dest);
            return;
        }
        int length = coder.GetEncodedByteCount(mip.Width, mip.Height);
        if (encoding == "uastc" && BasisContainer.Supercompression(payload) == 2)
        {
            using var local = scratch == null ? new UastcScratch(length) : null;
            coder.Decode((scratch ?? local).Expand(pixels, length), dest);
            return;
        }
        if (pixels.Length != length) throw new InvalidDataException("Invalid encoded mip length.");
        coder.Decode(pixels, dest);
    }

    internal static byte ExpandNibble(int value)
    {
        int nibble = value & 15;
        return (byte)((nibble << 4) | nibble);
    }

    private readonly record struct Packed4444(ushort Value) : IPixel<Packed4444>
    {
        public static Packed4444 FromRgba8UNorm(Rgba8UNorm p) => new((ushort)((p.Red >> 4) << 12 | (p.Green >> 4) << 8 | (p.Blue >> 4) << 4 | p.Alpha >> 4));
        public static Rgba8UNorm ToRgba8UNorm(Packed4444 p) => new(
            ExpandNibble(p.Value >> 12), ExpandNibble(p.Value >> 8),
            ExpandNibble(p.Value >> 4), ExpandNibble(p.Value));
    }
}
