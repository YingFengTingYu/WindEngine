// ASTC block layouts follow Binomial's Basis Universal ETC1S transcoder,
// Copyright (C) 2019-2026 Binomial LLC. Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
// This is a modified C# implementation using the engine's endpoint/selector fitting.

using System.Buffers.Binary;
using WindEngine.Textures.Formats;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    private static void ReadCodebookChannel(ReadOnlySpan<byte> block, int component, Span<int> values)
    {
        int shift = BclCompat.ReadAt(block,3) >> 5;
        int center = Expand5(BclCompat.ReadAt(block,component) >> 3);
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
        int endpoint = (BclCompat.ReadAt(input,component) & 0xF8) | (BclCompat.ReadAt(input,3) >> 5);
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
                    var modifiers = EtcTables.EacModifiers.Slice(table * 8, 8);
                    // ETC1S values are offsets from one base. Include the native
                    // source base and two fitted bases to account for clamped palettes.
                    int mid = sum / count;
                    int centerFit = (min + max - scale * (BclCompat.ReadAt(modifiers,3) + BclCompat.ReadAt(modifiers,7))) / 2;
                    for (int candidate = 0; candidate < 3; candidate++)
                    {
                        int a = candidate == 0 ? center :
                            Math.Clamp((candidate == 1 ? mid : centerFit) / 8, 0, 255);
                        for (int i = 0; i < 8; i++)
                            palette[i] = Math.Clamp((a << 3) + 4 + BclCompat.ReadAt(modifiers,i) * scale, 0, 2047);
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
                int distance = Math.Abs(BclCompat.ReadAt(values,code) - BclCompat.ReadAt(palette,p));
                if (distance < best) { best = distance; closest = p; }
            }
            total += best * best;
            map |= closest << (3 * code);
        }
        return total;
    }
}
