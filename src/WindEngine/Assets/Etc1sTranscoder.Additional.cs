// ASTC block layouts follow Binomial's Basis Universal ETC1S transcoder,
// Copyright (C) 2019-2026 Binomial LLC. Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
// This is a modified C# implementation using the engine's endpoint/selector fitting.

using System.Buffers.Binary;

namespace WindEngine.Assets;

internal static partial class Etc1sTranscoder
{
    private const ulong OpaqueEtc1Block = 0x00000000_02F8F8F8;

    private static void TranscodeAdditional(string target, BasisEtc1sBitstreamDecoder decoder,
        BasisContainer.Etc1sPayload payload, int columns, int rows, Span<byte> destination)
    {
        int stride = target is "bc1" or "bc4" or "eac-r11" ? 8 : 16;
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
                case "bc1":
                    TranscodeBc3Color(dst);
                    break;
                case "bc4":
                case "bc5":
                    if (stride == 16) TranscodeBc4Plane(alpha, dst[8..], 1);
                    TranscodeBc4Plane(dst[..8], dst[..8], 0);
                    break;
                case "eac-r11":
                case "eac-rg11":
                    if (stride == 16) TranscodeEac11Plane(alpha, dst[8..], 1);
                    TranscodeEac11Plane(dst[..8], dst[..8], 0);
                    break;
                case "bc7":
                    TranscodeEtc1sBc7(dst[..8], alpha, dst);
                    break;
                case "astc4x4":
                    TranscodeEtc1sAstc(dst[..8], alpha, dst);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported ETC1S target: {target}.");
            }
        }
    }

    private static void ReadCodebookChannel(ReadOnlySpan<byte> block, int component, Span<int> values)
    {
        int shift = block[3] >> 5;
        int center = Expand5(block[component] >> 3);
        for (int i = 0; i < 4; i++)
            values[i] = Math.Clamp(center + Modifier(shift, i), 0, 255);
    }

    private static void TranscodeBc4Plane(ReadOnlySpan<byte> input, Span<byte> dst, int component)
    {
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(input[4..]);
        int mask = SelectorMask(bits);
        Span<int> values = stackalloc int[4], palette = stackalloc int[8];
        ReadCodebookChannel(input, component, values);
        int min = 255, max = 0, innerMin = 255, innerMax = 0;
        for (int i = 0; i < 4; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            int value = values[i];
            min = Math.Min(min, value);
            max = Math.Max(max, value);
            if (value is > 0 and < 255)
            {
                innerMin = Math.Min(innerMin, value);
                innerMax = Math.Max(innerMax, value);
            }
        }
        if (min == max)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(dst, (byte)min);
            return;
        }

        int best = int.MaxValue, bestMap = 0, endpoints = 0;
        for (int mode = 0; mode < 2; mode++)
        {
            if (mode == 1 && min != 0 && max != 255) break;
            int a = mode == 0 ? max : innerMin <= innerMax ? innerMin : 0;
            int b = mode == 0 ? min : innerMin <= innerMax ? innerMax : 0;
            palette[0] = a; palette[1] = b;
            int steps = mode == 0 ? 7 : 5;
            for (int j = 1; j < steps; j++) palette[j + 1] = ((steps - j) * a + j * b) / steps;
            if (mode == 1) { palette[6] = 0; palette[7] = 255; }
            int error = FitPlaneMap(values, palette, mask, out int map);
            if (error < best)
            {
                best = error; bestMap = map; endpoints = a | (b << 8);
            }
        }

        ulong packed = (uint)endpoints;
        for (int pixel = 0; pixel < 16; pixel++)
            packed |= (ulong)((bestMap >> (3 * ReadSelector(bits, pixel))) & 7) << (16 + 3 * pixel);
        BinaryPrimitives.WriteUInt64LittleEndian(dst, packed);
    }

    private static readonly int[] Eac11PlaneEntries = new int[256 * 16];

    private static void TranscodeEac11Plane(ReadOnlySpan<byte> input, Span<byte> dst, int component)
    {
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(input[4..]);
        int mask = SelectorMask(bits);
        int endpoint = (input[component] & 0xF8) | (input[3] >> 5);
        ref int cached = ref Eac11PlaneEntries[(endpoint << 4) | mask];
        int entry = System.Threading.Volatile.Read(ref cached);
        if (entry == 0)
        {
            Span<int> values = stackalloc int[4], palette = stackalloc int[8];
            ReadCodebookChannel(input, component, values);
            int sum = 0, count = 0, min = 2047, max = 0;
            for (int i = 0; i < 4; i++)
            {
                int value = values[i] = (values[i] << 3) | (values[i] >> 5);
                if ((mask & (1 << i)) == 0) continue;
                min = Math.Min(min, value); max = Math.Max(max, value);
                sum += value;
                count++;
            }

            if (min == max)
            {
                // Table 13 has a zero modifier at selector 4. Endpoints 0 and 255
                // use the clamped extremes so that an opaque G stays exactly one.
                entry = min == 0 ? 0x1000_1D00 : max == 2047 ? 0x1FFF_1DFF :
                    0x1924_1D00 | (min >> 3);
            }
            else
            {
                int best = int.MaxValue;
                int center = Expand5(endpoint >> 3);
                for (int table = 0; table < 16; table++)
                for (int multiplier = 0; multiplier < 16; multiplier++)
                {
                    int scale = multiplier == 0 ? 1 : multiplier * 8;
                    var modifiers = EacModifiers.Slice(table * 8, 8);
                    // ETC1S values are offsets from one base. Include the native
                    // source base and two fitted bases to account for clamped palettes.
                    int mid = sum / count;
                    int centerFit = (min + max - scale * (modifiers[3] + modifiers[7])) / 2;
                    for (int candidate = 0; candidate < 3; candidate++)
                    {
                        int a = candidate == 0 ? center :
                            Math.Clamp((candidate == 1 ? mid : centerFit) / 8, 0, 255);
                        for (int i = 0; i < 8; i++)
                            palette[i] = Math.Clamp((a << 3) + 4 + modifiers[i] * scale, 0, 2047);
                        int error = FitPlaneMap(values, palette, mask, out int map);
                        if (error >= best) continue;
                        best = error;
                        entry = 0x1000_0000 | (map << 16) | (multiplier << 12) | (table << 8) | a;
                    }
                }
            }
            // Each cache entry is a deterministic function of the ETC1S endpoint and the used-selector mask.
            System.Threading.Volatile.Write(ref cached, entry);
        }

        ulong encoded = (ulong)(entry & 255) << 56 | (ulong)((entry >> 8) & 255) << 48;
        for (int i = 0; i < 16; i++)
        {
            int selector = (int)((bits >> i & 1) | ((bits >> (16 + i) & 1) << 1));
            encoded |= (ulong)((entry >> (16 + 3 * selector)) & 7) << (45 - 3 * i);
        }
        BinaryPrimitives.WriteUInt64BigEndian(dst, encoded);
    }

    private static int FitPlaneMap(ReadOnlySpan<int> values, ReadOnlySpan<int> palette, int mask, out int map)
    {
        int total = 0;
        map = 0;
        for (int code = 0; code < 4; code++)
        {
            if ((mask & (1 << code)) == 0) continue;
            int closest = 0, best = int.MaxValue;
            for (int p = 0; p < palette.Length; p++)
            {
                int distance = Math.Abs(values[code] - palette[p]);
                if (distance < best) { best = distance; closest = p; }
            }
            total += best * best;
            map |= closest << (3 * code);
        }
        return total;
    }

    private static void TranscodeEtc1sBc7(ReadOnlySpan<byte> color, ReadOnlySpan<byte> alpha, Span<byte> dst)
    {
        uint colorBits = BinaryPrimitives.ReadUInt32BigEndian(color[4..]);
        uint alphaBits = BinaryPrimitives.ReadUInt32BigEndian(alpha[4..]);
        Span<byte> endpoints = stackalloc byte[8];
        int rgbMap = FitFourSelectors(color, SelectorMask(colorBits), 3, FitRange.Bc7Rgb, endpoints);
        int alphaMap = FitFourSelectors(alpha, SelectorMask(alphaBits), 1, FitRange.Byte, endpoints[6..], 1);
        bool invertRgb = ((rgbMap >> (2 * ReadSelector(colorBits, 0))) & 2) != 0;
        bool invertAlpha = ((alphaMap >> (2 * ReadSelector(alphaBits, 0))) & 2) != 0;
        if (invertRgb) ReverseEndpoints(endpoints[..6]);
        if (invertAlpha) ReverseEndpoints(endpoints[6..]);

        dst.Clear();
        dst[0] = 1 << 5; // Mode 5, rotation 0, independent RGB and alpha weight planes.
        int bit = 8;
        for (int i = 0; i < 8; i++) WriteLittleBits(dst, ref bit, endpoints[i], i < 6 ? 7 : 8);
        WriteBc7Plane(dst, ref bit, colorBits, rgbMap, invertRgb);
        WriteBc7Plane(dst, ref bit, alphaBits, alphaMap, invertAlpha);
    }

    private static void WriteBc7Plane(Span<byte> dst, ref int bit, uint bits, int map, bool invert)
    {
        int xor = invert ? 3 : 0;
        for (int p = 0; p < 16; p++)
        {
            int value = (map >> (2 * ReadSelector(bits, p))) & 3;
            WriteLittleBits(dst, ref bit, value ^ xor, p == 0 ? 1 : 2);
        }
    }

    private static void TranscodeEtc1sAstc(ReadOnlySpan<byte> color, ReadOnlySpan<byte> alpha, Span<byte> dst)
    {
        uint colorBits = BinaryPrimitives.ReadUInt32BigEndian(color[4..]);
        uint alphaBits = BinaryPrimitives.ReadUInt32BigEndian(alpha[4..]);
        int rgbMask = SelectorMask(colorBits), aMask = SelectorMask(alphaBits);
        int numRgb = System.Numerics.BitOperations.PopCount((uint)rgbMask);
        int numAlpha = System.Numerics.BitOperations.PopCount((uint)aMask);
        bool solid = numRgb == 1 && numAlpha == 1;
        bool binary = numRgb <= 2 && numAlpha <= 2;
        int constantAlpha = numAlpha != 1 ? -1 : Math.Clamp(Expand5(alpha[1] >> 3) +
            Modifier(alpha[3] >> 5, ReadSelector(alphaBits, 0)), 0, 255);
        // A single-plane RGB block omits alpha, so use it only for fully opaque blocks.
        bool dualPlane = constantAlpha != 255 || binary;
        FitRange range = !binary && dualPlane ? FitRange.Astc48 : FitRange.Byte;
        Span<byte> endpoints = stackalloc byte[8];
        int rgbMap = FitFourSelectors(color, rgbMask, 3, range, endpoints);
        int alphaMap = FitFourSelectors(alpha, aMask, 1, range, endpoints[6..], 1);
        if (solid)
        {
            UastcBlock.PackEtc1sAstcSolid(dst, endpoints);
            return;
        }
        // The ASTC RGB-direct decoder interprets descending RGB endpoints as blue-contracted.
        int first = DecodeEndpoint(range, endpoints[0]) + DecodeEndpoint(range, endpoints[2]) + DecodeEndpoint(range, endpoints[4]);
        int second = DecodeEndpoint(range, endpoints[1]) + DecodeEndpoint(range, endpoints[3]) + DecodeEndpoint(range, endpoints[5]);
        if (first > second)
        {
            ReverseEndpoints(endpoints[..6]);
            rgbMap ^= 255;
        }

        Span<byte> weights = stackalloc byte[32];
        int stride = dualPlane ? 2 : 1;
        for (int p = 0; p < 16; p++)
        {
            int rgb = (rgbMap >> (2 * ReadSelector(colorBits, p))) & 3;
            weights[p * stride] = (byte)(binary ? rgb / 3 : rgb);
            if (dualPlane)
            {
                int a = (alphaMap >> (2 * ReadSelector(alphaBits, p))) & 3;
                weights[p * stride + 1] = (byte)(binary ? a / 3 : a);
            }
        }
        UastcBlock.PackEtc1sAstcWeights(dst, endpoints, weights[..(stride * 16)], binary, dualPlane);
    }

    private enum FitRange { Byte, Astc48, Bc7Rgb }

    // A codebook entry contributes at most four colors, so fit all monotone
    // two-bit selector mappings over those values, never a reconstructed pixel block.
    private static int FitFourSelectors(ReadOnlySpan<byte> block, int mask, int components,
        FitRange range, Span<byte> dst, int firstComponent = 0)
    {
        ReadOnlySpan<int> orderedCodes = [3, 2, 0, 1];
        ReadOnlySpan<int> weights = [0, 21, 43, 64];
        Span<int> used = stackalloc int[4], palette = stackalloc int[12];
        int count = 0;
        foreach (int code in orderedCodes)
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
            fitWeights[1] = weights[i];
            if (count == 4) fitWeights[2] = weights[j];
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
        FitRange.Astc48 => UastcBlock.UnquantizeEtc1sAstc48(value),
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
                int error = Math.Abs(value - UastcBlock.UnquantizeEtc1sAstc48(code));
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

internal static partial class UastcBlock
{
    // Reuse the ASTC format's existing BISE writer and unquantization table.
    internal static int UnquantizeEtc1sAstc48(int value) => EndpointUnquantizationTable[13, value];

    internal static void PackEtc1sAstcSolid(Span<byte> dst, ReadOnlySpan<byte> endpoints)
    {
        dst.Clear();
        PackAstcSolidBlock(dst, endpoints[0], endpoints[2], endpoints[4], endpoints[6]);
    }

    internal static void PackEtc1sAstcWeights(Span<byte> dst, ReadOnlySpan<byte> endpoints,
        ReadOnlySpan<byte> weights, bool binary, bool dualPlane)
    {
        dst.Clear();
        // A 4x4 weight grid with one or two planes. CEM 8 is RGB, CEM 12 is RGBA.
        int mode = binary ? 0x441 : dualPlane ? 0x442 : 0x042;
        int bit = 0;
        SetAstcBits(dst, ref bit, (uint)mode, 11);
        SetAstcBits(dst, ref bit, 0, 2); // one partition
        SetAstcBits(dst, ref bit, dualPlane ? 12U : 8U, 4);
        int count = dualPlane ? 8 : 6;
        int endpointRange = !binary && dualPlane ? 13 : 20;
        PackAstcIntegerSequence(dst, endpoints, bit, count, endpointRange);
        int bitsPerWeight = binary ? 1 : 2;
        if (dualPlane)
        {
            bit = 128 - weights.Length * bitsPerWeight - 2;
            SetAstcBits(dst, ref bit, 3, 2); // separate alpha weights
        }
        for (int i = 0; i < weights.Length; i++)
        {
            int weight = weights[i];
            if (!binary) weight = (weight & 1) << 1 | weight >> 1;
            bit = 128 - (i + 1) * bitsPerWeight;
            SetAstcBits(dst, ref bit, (uint)weight, bitsPerWeight);
        }
    }
}
