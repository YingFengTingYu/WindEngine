// BasisLZ entropy decoder adapted from TextureCompressor (MIT, YingFengTingYu).
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Textures.Decoding.Bitmaps;
using WindEngine.Textures.Decoding.Codecs;
using WindEngine.Textures.Decoding.Colors;

namespace WindEngine.Textures.Basis;

internal static partial class Etc1sTranscoder
{
    internal static void Transcode(BasisTarget target, BasisSource source, AssetMip[] levels, Span<byte> output)
    {
        var decoder = new BasisEtc1sBitstreamDecoder();
        var alphaTable = target == BasisTarget.Etc2 ? new EacEntry[256] : null;
        var container = source.Bytes;
        byte[] scratch = null;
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
                DecodePixels(decoder, payload, level, dest, ref scratch);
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
        byte[] scratch = null;
        DecodePixels(decoder, payload, mip, output, ref scratch);
    }

    private static void Initialize(BasisEtc1sBitstreamDecoder decoder, BasisContainer.Etc1sPayload payload)
    {
        decoder.DecodePalettes(payload.EndpointCount, payload.EndpointData, payload.SelectorCount, payload.SelectorData);
        decoder.DecodeTables(payload.TablesData);
    }

    private static void DecodePixels(BasisEtc1sBitstreamDecoder decoder, BasisContainer.Etc1sPayload payload,
        AssetMip level, Span<byte> dest, ref byte[] scratch)
    {
        int columns = (level.Width + 3) / 4, rows = (level.Height + 3) / 4;
        int stride = payload.AlphaSliceData.IsEmpty ? 8 : 16;
        int size = checked(columns * rows * stride);
        if (scratch == null || scratch.Length < size) scratch = GC.AllocateUninitializedArray<byte>(size);
        var blocks = scratch.AsSpan(0, size);
        decoder.Unpack(payload.RgbSliceData, columns, rows, blocks, stride, 0);
        if (stride == 16) decoder.Unpack(payload.AlphaSliceData, columns, rows, blocks, stride, 8);
        var etc = new EtcTextureCoder(TextureFormatInfo.Format("etc1"));
        Span<Rgba8UNorm> rgb = stackalloc Rgba8UNorm[16], alpha = stackalloc Rgba8UNorm[16];
        var rgbView = new BitmapView<Rgba8UNorm>(rgb, 4, 4);
        var alphaView = new BitmapView<Rgba8UNorm>(alpha, 4, 4);
        for (int y = 0; y < level.Height; y += 4)
            for (int x = 0; x < level.Width; x += 4)
            {
                int index = (y / 4 * columns + x / 4) * stride;
                etc.Decode(blocks.Slice(index, 8), rgbView, 8);
                if (stride == 16)
                {
                    etc.Decode(blocks.Slice(index + 8, 8), alphaView, 8);
                    for (int i = 0; i < 16; i++) rgb[i].Alpha = alpha[i].Green;
                }
                int rowBytes = Math.Min(4, level.Width - x) * 4;
                for (int row = 0; row < Math.Min(4, level.Height - y); row++)
                    MemoryMarshal.AsBytes(rgb.Slice(row * 4, 4))[..rowBytes]
                        .CopyTo(dest[(((y + row) * level.Width + x) * 4)..]);
            }
    }

    private readonly record struct EacEntry(byte Base, byte ScaleTable, ushort Map);
    private static ReadOnlySpan<int> EacModifiers =>
    [
        -3, -6, -9, -15, 2, 5, 8, 14,
        -3, -7, -10, -13, 2, 6, 9, 12,
        -2, -5, -8, -13, 1, 4, 7, 12,
        -2, -4, -6, -13, 1, 3, 5, 12,
        -3, -6, -8, -12, 2, 5, 7, 11,
        -3, -7, -9, -11, 2, 6, 8, 10,
        -4, -7, -8, -11, 3, 6, 7, 10,
        -3, -5, -8, -11, 2, 4, 7, 10,
        -2, -6, -8, -10, 1, 5, 7, 9,
        -2, -5, -8, -10, 1, 4, 7, 9,
        -2, -4, -8, -10, 1, 3, 7, 9,
        -2, -5, -7, -10, 1, 4, 6, 9,
        -3, -4, -7, -10, 2, 3, 6, 9,
        -1, -2, -3, -10, 0, 1, 2, 9,
        -4, -6, -8, -9, 3, 5, 7, 8,
        -3, -5, -7, -9, 2, 4, 6, 8
    ];
    private static ReadOnlySpan<int> EtcModifiers =>
        [-8,-2,2,8,-17,-5,5,17,-29,-9,9,29,-42,-13,13,42,-60,-18,18,60,-80,-24,24,80,-106,-33,33,106,-183,-47,47,183];

    private static void TranscodeAlpha(ReadOnlySpan<byte> input, Span<byte> output, EacEntry[] cache)
    {
        int green = input[1] >> 3, intensity = input[3] >> 5, key = green * 8 + intensity;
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
                        int value = Math.Clamp(center + EtcModifiers[intensity*4+selector],0,255);
                        int distance = int.MaxValue, closest = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            int d = Math.Abs(Math.Clamp(center+EacModifiers[table*8+k]*scale,0,255)-value);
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
