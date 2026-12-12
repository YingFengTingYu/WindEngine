using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Textures.Basis.Etc1s;
using WindEngine.Textures.Basis.Uastc;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class TextureDecoder
{
    /// <summary>Decode one mip to tightly packed R, G, B, A bytes in storage color space.</summary>
    internal static void Decode(string encoding, ReadOnlySpan<byte> payload, AssetMip mip,
        int level, Span<byte> output)
    {
        int width = mip.Width, height = mip.Height;
        if (width <= 0 || height <= 0 || mip.Offset < 0 || mip.Length <= 0 || mip.Offset > payload.Length - mip.Length)
            throw new InvalidDataException("Invalid texture mip range.");
        output = output[..checked(width * height * 4)];
        if (encoding == "uastc")
        {
            using var reader = new UastcMipReader(payload);
            UastcBlock.DecodeRgba(reader.Read(payload, mip), width, height, output);
            return;
        }

        var source = payload.Slice((int)mip.Offset, mip.Length);
        if (encoding == "etc1s")
        {
            if (mip.RowPitch != 0) throw new InvalidDataException("Invalid ETC1S pitch.");
            Etc1sTranscoder.DecodeMip(payload, source, mip, level, output);
            return;
        }

        var format = TextureFormatInfo.Get(encoding);
        if ((mip.RowPitch, mip.Length) != format.Measure(width, height))
            throw new InvalidDataException("Invalid encoded mip pitch or length.");

        if (format.Twiddled || format.Encoding == BlockEncoding.Pvrtc2)
        {
            PvrtcDecoder.Decode(source, width, height, format, MemoryMarshal.Cast<byte, Rgba8>(output));
            return;
        }
        DecodeRows(encoding, format, source, width, height, mip.RowPitch, output);
    }

    // Locked device memory may have padding between rows. Bundle mips always have exact pitch.
    internal static void DecodePitched(string encoding, ReadOnlySpan<byte> source, int width, int height,
        int pitch, Span<byte> output)
    {
        var format = TextureFormatInfo.Get(encoding);
        if (format.Twiddled || format.Encoding is BlockEncoding.Pvrtc2 or BlockEncoding.Uastc)
            throw new NotSupportedException($"Unsupported pitched texture '{encoding}'.");
        int rowBytes = format.Measure(width, height).Pitch;
        if (pitch < rowBytes || source.Length < checked((format.Rows(height) - 1) * pitch + rowBytes))
            throw new InvalidDataException("Invalid device texture pitch or length.");
        DecodeRows(encoding, format, source, width, height, pitch, output[..checked(width * height * 4)]);
    }

    private static void DecodeRows(string encoding, TextureFormatInfo format, ReadOnlySpan<byte> source,
        int width, int height, int pitch, Span<byte> output)
    {
        if (format.Encoding == BlockEncoding.Pixels)
        {
            int rowBytes = width * format.BytesPerBlock;
            for (int y = 0; y < height; y++)
            {
                var row = source.Slice(y * pitch, rowBytes);
                var dest = output.Slice(y * width * 4, width * 4);
                if (format.BytesPerBlock == 4) row.CopyTo(dest);
                else PixelConverter.DecodePackedPixels(encoding, row, dest);
            }
            if (encoding == "bgra8888") PixelConverter.SwapRedBlue(output);
            return;
        }

        int bw = format.BlockWidth, bh = format.BlockHeight, stride = format.BytesPerBlock;
        Span<Rgba8> block = stackalloc Rgba8[bw * bh];
        for (int y = 0, start = 0; y < height; y += bh, start += pitch)
        for (int x = 0, offset = start; x < width; x += bw, offset += stride)
        {
            DecodeBlock(format, source.Slice(offset, stride), block);
            PixelBlock.Store(block, bw, x, y, width, height, output);
        }
    }

    private static void DecodeBlock(TextureFormatInfo format, ReadOnlySpan<byte> source, Span<Rgba8> block)
    {
        switch (format.Encoding)
        {
            case BlockEncoding.Bc1:
            case BlockEncoding.Bc2:
            case BlockEncoding.Bc3:
                S3tcDecoder.DecodeColor(source[^8..], format.Encoding != BlockEncoding.Bc1, block);
                if (format.Encoding == BlockEncoding.Bc2) AlphaBlock.DecodeExplicit(source, block);
                if (format.Encoding == BlockEncoding.Bc3) AlphaBlock.DecodeInterpolated(source, block, rounded: false);
                break;
            case BlockEncoding.Bc4:
            case BlockEncoding.Bc5:
                ChannelBlockDecoder.DecodeBc(source, block);
                break;
            case BlockEncoding.Bc6HUFloat:
            case BlockEncoding.Bc6HSFloat:
                BptcDecoder.DecodeBc6HBlock(source, format.Encoding == BlockEncoding.Bc6HSFloat, block);
                break;
            case BlockEncoding.Bc7:
                BptcDecoder.DecodeBc7Block(source, block);
                break;
            case BlockEncoding.Etc1:
                EtcDecoder.DecodeEtc1(BinaryPrimitives.ReadUInt32BigEndian(source), BinaryPrimitives.ReadUInt32BigEndian(source[4..]), block);
                break;
            case BlockEncoding.Etc2:
            case BlockEncoding.Etc2Punchthrough:
            case BlockEncoding.Etc2Rgba:
                EtcDecoder.DecodeEtc2(source[^8..], format.Encoding == BlockEncoding.Etc2Punchthrough, block);
                if (format.Encoding == BlockEncoding.Etc2Rgba) EtcDecoder.DecodeEtc2AlphaBlock(source, block);
                break;
            case BlockEncoding.EacR:
            case BlockEncoding.EacRg:
                ChannelBlockDecoder.DecodeEac(source, block);
                break;
            case BlockEncoding.Atc:
            case BlockEncoding.AtcExplicit:
            case BlockEncoding.AtcInterpolated:
                AtcDecoder.DecodeColor(source[^8..], block);
                if (format.Encoding == BlockEncoding.AtcExplicit) AlphaBlock.DecodeExplicit(source, block);
                if (format.Encoding == BlockEncoding.AtcInterpolated) AlphaBlock.DecodeInterpolated(source, block, rounded: true);
                break;
            case BlockEncoding.Fxt1:
                Fxt1Decoder.Decode(source, block);
                break;
            case BlockEncoding.Astc:
            case BlockEncoding.AstcHdr:
                AstcDecoder.DecodeBlock(source, format.BlockWidth, format.BlockHeight, format.Encoding == BlockEncoding.AstcHdr, block);
                break;
            default:
                throw new NotSupportedException($"Unsupported block encoding '{format.Encoding}'.");
        }
    }
}
