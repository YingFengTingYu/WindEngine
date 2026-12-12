using System.Runtime.InteropServices;
using WindEngine.Textures.Basis;
using WindEngine.Textures.Decoding.Bitmaps;
using WindEngine.Textures.Decoding.Codecs;
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;

namespace WindEngine.Textures;

internal static class TextureDecoder
{
    /// <summary>Decode a mip to tightly packed R, G, B, A bytes, independent of host endianness.</summary>
    internal static void Decode(string encoding, ReadOnlySpan<byte> payload, AssetMip mip,
        int level, Span<byte> output)
    {
        output = output[..checked(mip.Width * mip.Height * 4)];
        var pixels = payload.Slice(checked((int)mip.Offset), mip.Length);
        if (encoding == "etc1s")
        {
            Etc1sTranscoder.DecodeMip(payload, pixels, mip, level, output);
            return;
        }
        if (encoding == "uastc")
        {
            using var reader = new UastcMipReader(payload);
            UastcBlock.DecodeRgba(reader.Read(payload, mip), mip.Width, mip.Height, output);
            return;
        }
        int length = TextureLayout.ByteCount(encoding, mip.Width, mip.Height);
        if (pixels.Length != length) throw new InvalidDataException("Invalid encoded mip length.");
        if (encoding is "rgba8888" or "bgra8888")
        {
            pixels.CopyTo(output);
            if (encoding == "bgra8888") PixelConverter.SwapRedBlue(output);
            return;
        }
        if (encoding is "rgba4444" or "rgba5551" or "rgb565")
        {
            PixelConverter.DecodePackedPixels(encoding, pixels, output);
            return;
        }

        if (ChannelBlockDecoder.TryDecode(encoding, pixels, mip, output)) return;
        var format = TextureFormatInfo.Format(encoding);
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
            case "pvrtc2-2": case "pvrtc2-4":
                new PvrtcTextureCoder(format).Decode(pixels, view);
                break;
            default:
                if (!TextureFormatInfo.TryAstc(encoding, out _, out _))
                    throw new NotSupportedException($"Unsupported texture encoding '{encoding}'.");
                new AstcTextureCoder(format).Decode(pixels, view, pitch);
                break;
        }
    }
}
