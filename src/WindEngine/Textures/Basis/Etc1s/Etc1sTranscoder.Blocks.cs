// ASTC block layouts follow Binomial's Basis Universal ETC1S transcoder,
// Copyright (C) 2019-2026 Binomial LLC. Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
// This is a modified C# implementation using the engine's endpoint/selector fitting.

using System.Buffers.Binary;
using WindEngine.Textures.Basis.Shared;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    private const ulong OpaqueEtc1Block = 0x00000000_02F8F8F8;

    private static void TranscodeBlocks(BasisTarget target, BasisEtc1sBitstreamDecoder decoder,
        BasisContainer.Etc1sPayload payload, int columns, int rows, Span<byte> destination)
    {
        int stride = target is BasisTarget.Bc1 or BasisTarget.Bc4 or BasisTarget.EacR11 ? 8 : 16;
        if (destination.Length != checked(columns * rows * stride))
            throw new InvalidDataException("Invalid ETC1S target mip size.");

        bool hasAlpha = stride == 16 && !payload.AlphaSliceData.IsEmpty;
        decoder.Unpack(payload.RgbSliceData, columns, rows, destination, stride, 0);
        if (hasAlpha)
            decoder.Unpack(payload.AlphaSliceData, columns, rows, destination, stride, 8);

        Span<byte> opaque = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(opaque, OpaqueEtc1Block);
        for (int at = 0; at < destination.Length; at += stride)
        {
            var dst = destination.Slice(at, stride);
            ReadOnlySpan<byte> alpha = hasAlpha ? dst[8..] : opaque;
            switch (target)
            {
                case BasisTarget.Bc1:
                    TranscodeBc3Color(dst);
                    break;
                case BasisTarget.Bc4:
                case BasisTarget.Bc5:
                    if (stride == 16) TranscodeBc4Plane(alpha, dst[8..], 1);
                    TranscodeBc4Plane(dst[..8], dst[..8], 0);
                    break;
                case BasisTarget.EacR11:
                case BasisTarget.EacRg11:
                    if (stride == 16) TranscodeEac11Plane(alpha, dst[8..], 1);
                    TranscodeEac11Plane(dst[..8], dst[..8], 0);
                    break;
                case BasisTarget.Bc7:
                    TranscodeEtc1sBc7(dst[..8], alpha, dst);
                    break;
                case BasisTarget.Astc:
                    TranscodeEtc1sAstc(dst[..8], alpha, dst);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported ETC1S target: {target}.");
            }
        }
    }

    private static int FitFourSelectors(ReadOnlySpan<byte> block, int mask, int components,
        FitRange range, Span<byte> dst, int firstComponent = 0)
    {
        ReadOnlySpan<int> orderedCodes = [3, 2, 0, 1];
        ReadOnlySpan<int> weights = [0, 21, 43, 64];
        Span<int> used = stackalloc int[4], palette = stackalloc int[12];
        int count = 0;
        foreach (int code in BclCompat.ReadOnlyItems(orderedCodes))
            if ((mask & (1 << code)) != 0) used[count++] = code;
        for (int c = 0; c < components; c++)
            ReadCodebookChannel(block, c + firstComponent, palette.Slice(c * 4, 4));

        if (count <= 2)
        {
            for (int c = 0; c < components; c++)
            {
                dst[c * 2] = QuantizeEndpoint(range, palette[c * 4 + used[0]]);
                dst[c * 2 + 1] = QuantizeEndpoint(range, palette[c * 4 + used[count - 1]]);
            }
            return count == 1 ? 0 : 3 << (2 * used[1]);
        }

        Span<int> fitWeights = stackalloc int[4];
        Span<byte> q = stackalloc byte[8];
        int best = int.MaxValue, map = 0;
        for (int i = 0; i < 4; i++)
        for (int j = i; j < 4; j++)
        {
            if (count == 3 && j != i) continue;
            fitWeights[0] = 0;
            fitWeights[1] = BclCompat.ReadAt(weights,i);
            if (count == 4) fitWeights[2] = BclCompat.ReadAt(weights,j);
            fitWeights[count - 1] = 64;
            int sw = 0, sw2 = 0;
            for (int k = 0; k < count; k++) { sw += fitWeights[k]; sw2 += fitWeights[k] * fitWeights[k]; }
            int divisor = count * sw2 - sw * sw;

            int error = 0;
            for (int c = 0; c < components; c++)
            {
                int sv = 0, swv = 0;
                var values = palette.Slice(c * 4, 4);
                for (int k = 0; k < count; k++) { sv += values[used[k]]; swv += fitWeights[k] * values[used[k]]; }
                int slope = count * swv - sw * sv;
                int lo = (sv * sw2 - sw * swv + divisor / 2) / divisor;
                int hi = (sv * sw2 - sw * swv + 64 * slope + divisor / 2) / divisor;
                q[c * 2] = QuantizeEndpoint(range, Math.Clamp(lo, 0, 255));
                q[c * 2 + 1] = QuantizeEndpoint(range, Math.Clamp(hi, 0, 255));
                lo = DecodeEndpoint(range, q[c * 2]); hi = DecodeEndpoint(range, q[c * 2 + 1]);
                for (int k = 0; k < count; k++)
                {
                    int value = ((64 - fitWeights[k]) * lo + fitWeights[k] * hi + 32) >> 6;
                    int diff = value - values[used[k]];
                    error += diff * diff;
                }
            }
            if (error >= best) continue;
            best = error;
            q[..(components * 2)].CopyTo(dst);
            map = (i << (2 * used[1])) | (3 << (2 * used[count - 1]));
            if (count == 4) map |= j << (2 * used[2]);
        }
        return map;
    }

    private static byte QuantizeEndpoint(FitRange range, int value) => range switch
    {
        FitRange.Bc7Rgb => (byte)(value >> 1),
        FitRange.Astc48 => Astc48Quantized[value],
        _ => (byte)value,
    };

    private static int DecodeEndpoint(FitRange range, int value) => range switch
    {
        FitRange.Bc7Rgb => value << 1 | value >> 6,
        FitRange.Astc48 => AstcBlockPacker.UnquantizeEtc1sAstc48(value),
        _ => value,
    };

    private static readonly byte[] Astc48Quantized = CreateAstc48Quantized();

    private static byte[] CreateAstc48Quantized()
    {
        var table = new byte[256];
        for (int value = 0; value < 256; value++)
        {
            int best = int.MaxValue;
            for (int code = 0; code < 48; code++)
            {
                int error = Math.Abs(value - AstcBlockPacker.UnquantizeEtc1sAstc48(code));
                if (error < best) { best = error; table[value] = (byte)code; }
            }
        }
        return table;
    }

    private static void ReverseEndpoints(Span<byte> pairs)
    {
        for (int i = 0; i < pairs.Length; i += 2)
            (pairs[i], pairs[i + 1]) = (pairs[i + 1], pairs[i]);
    }

    private static void WriteLittleBits(Span<byte> dst, ref int at, int value, int count)
    {
        for (int i = 0; i < count; i++, at++)
            dst[at >> 3] |= (byte)(((value >> i) & 1) << (at & 7));
    }
}
