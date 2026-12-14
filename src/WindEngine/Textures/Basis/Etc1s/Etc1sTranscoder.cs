// BasisLZ entropy decoder adapted from TextureCompressor (MIT, YingFengTingYu).
using System.Buffers.Binary;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    internal static void Transcode(BasisTarget target, BasisSource source, AssetMip[] levels, Span<byte> output)
    {
        var decoder = new BasisEtc1sBitstreamDecoder();
        var alphaTable = target == BasisTarget.Etc2 ? new EacEntry[256] : null;
        var container = source.Bytes;
        Span<byte> alpha = stackalloc byte[8];
        for (int i = 0; i < levels.Length; i++)
        {
            var input = source.Texture.Mips[i];
            var payload = BasisContainer.Etc1s(container, container.Slice((int)input.Offset, input.Length), i);
            if (i == 0) Initialize(decoder, payload);
            var level = levels[i];
            var dest = output.Slice((int)level.Offset, level.Length);
            int columns = (level.Width + 3) / 4, rows = (level.Height + 3) / 4;
            if (target == BasisTarget.Etc1)
            {
                decoder.Unpack(payload.RgbSliceData, columns, rows, dest, 8, 0);
                continue;
            }
            if (target == BasisTarget.Rgba32)
            {
                DecodePixels(decoder, payload, level, dest);
                continue;
            }

            if (target is BasisTarget.Pvrtc2 or BasisTarget.AtcRgb or BasisTarget.AtcRgba or BasisTarget.Fxt1)
            {
                TranscodePalette(target, source.Texture.Alpha == "opaque", decoder, payload, columns, rows, dest);
                continue;
            }
            if (target is not (BasisTarget.Bc3 or BasisTarget.Etc2))
            {
                TranscodeBlocks(target, decoder, payload, columns, rows, dest);
                continue;
            }

            // Unpack the codebook entries into 8-byte slots. BC3 remaps the
            // four palette colors and selectors without materializing RGBA pixels.
            decoder.Unpack(payload.RgbSliceData, columns, rows, dest, 16, 8);
            if (target == BasisTarget.Bc3)
            {
                TranscodeBc3Alpha(decoder, payload, columns, rows, dest);
                for (int at = 8; at < dest.Length; at += 16)
                    TranscodeBc3Color(dest.Slice(at, 8));
                continue;
            }
            if (payload.AlphaSliceData.IsEmpty)
            {
                for (int at = 0; at < dest.Length; at += 16)
                {
                    dest.Slice(at, 8).Clear();
                    dest[at] = 255;
                }
                continue;
            }
            decoder.Unpack(payload.AlphaSliceData, columns, rows, dest, 16, 0);
            for (int at = 0; at < dest.Length; at += 16)
            {
                var block = dest.Slice(at, 8);
                block.CopyTo(alpha);
                TranscodeAlpha(alpha, block, alphaTable);
            }
        }
    }

    internal static void DecodeMip(ReadOnlySpan<byte> container, ReadOnlySpan<byte> bytes, AssetMip mip,
        int level, Span<byte> output)
    {
        var payload = BasisContainer.Etc1s(container, bytes, level);
        var decoder = new BasisEtc1sBitstreamDecoder();
        Initialize(decoder, payload);
        DecodePixels(decoder, payload, mip, output);
    }

    private static void Initialize(BasisEtc1sBitstreamDecoder decoder, BasisContainer.Etc1sPayload payload)
    {
        decoder.DecodePalettes(payload.EndpointCount, payload.EndpointData, payload.SelectorCount, payload.SelectorData);
        decoder.DecodeTables(payload.TablesData);
    }

    private static void DecodePixels(BasisEtc1sBitstreamDecoder decoder, BasisContainer.Etc1sPayload payload,
        AssetMip level, Span<byte> dest)
    {
        int columns = (level.Width + 3) / 4, rows = (level.Height + 3) / 4;
        var rgb = decoder.OpenSlice(payload.RgbSliceData, columns, rows);
        bool hasAlpha = !payload.AlphaSliceData.IsEmpty;
        var alpha = hasAlpha ? decoder.OpenSlice(payload.AlphaSliceData, columns, rows) : default;
        Span<Rgba8> block = stackalloc Rgba8[16], alphaBlock = stackalloc Rgba8[16];
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            rgb.ReadBlock(x, y, out uint high, out uint low);
            EtcDecoder.DecodeEtc1(high, low, block);
            if (hasAlpha)
            {
                alpha.ReadBlock(x, y, out high, out low);
                EtcDecoder.DecodeEtc1(high, low, alphaBlock);
                for (int i = 0; i < 16; i++) block[i].Alpha = alphaBlock[i].Green;
            }
            PixelBlock.Store(block, 4, x * 4, y * 4, level.Width, level.Height, dest);
        }
    }

    private readonly record struct EacEntry(byte Base, byte ScaleTable, ushort Map);

    private static void TranscodeAlpha(ReadOnlySpan<byte> input, Span<byte> output, EacEntry[] cache)
    {
        int green = BclCompat.ReadAt(input,1) >> 3, intensity = BclCompat.ReadAt(input,3) >> 5, key = green * 8 + intensity;
        ref var entry = ref cache[key];
        if (entry.ScaleTable == 0)
        {
            int center = (green << 3) | (green >> 2), best = int.MaxValue;
            // Only four palette values occur in an ETC1S endpoint.
            for (int table = 0; table < 16; table++)
                for (int scale = 1; scale <= 15; scale++)
                {
                    int error = 0, map = 0;
                    for (int code = 0; code < 4; code++)
                    {
                        int selector = code < 2 ? code+2 : 3-code;
                        int value = Math.Clamp(center + BclCompat.ReadAt(EtcTables.Modifiers,intensity*4+selector),0,255);
                        int distance = int.MaxValue, closest = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            int d = Math.Abs(Math.Clamp(center+BclCompat.ReadAt(EtcTables.EacModifiers,table*8+k)*scale,0,255)-value);
                            if (d < distance) { distance = d; closest = k; }
                        }
                        error += distance*distance;
                        map |= closest << (code*3);
                    }
                    if (error < best) { best = error; entry = new((byte)center,(byte)(scale*16+table),(ushort)map); }
                }
        }
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(input[4..]);
        ulong encoded = (ulong)entry.Base << 56 | (ulong)entry.ScaleTable << 48;
        for (int i = 0; i < 16; i++)
        {
            int code = (int)((bits >> i & 1) | ((bits >> (16+i) & 1) << 1));
            encoded |= (ulong)((entry.Map >> (3*code)) & 7) << (45-3*i);
        }
        BinaryPrimitives.WriteUInt64BigEndian(output, encoded);
    }
}
