// UASTC decoding is adapted from TextureCompressor.
//
// MIT License
// Copyright (c) 2026 YingFengTingYu
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

// ASTC block packing is adapted from Basis Universal.
//
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
//
// This file is a modified C# port of the UASTC-to-ASTC transcoder. Basis Universal
// and its specifications are provided "as is", without warranty of any kind.

using System.Buffers.Binary;

namespace WindEngine.Textures.Basis.Shared;

internal static class AstcBlockPacker
{
    private const int TotalAstcRanges = 21;
    internal readonly record struct AstcIntegerSequenceRange(byte Bits, byte Trits, byte Quints);

    internal static readonly AstcIntegerSequenceRange[] AstcIntegerSequenceRanges =
    [
        // KDF 1.4 Table 172: ASTC color unquantization parameters, reduced to #bits/#trits/#quints.
        new(1, 0, 0), new(0, 1, 0), new(2, 0, 0), new(0, 0, 1), new(1, 1, 0),
    new(3, 0, 0), new(1, 0, 1), new(2, 1, 0), new(4, 0, 0), new(2, 0, 1),
    new(3, 1, 0), new(5, 0, 0), new(3, 0, 1), new(4, 1, 0), new(6, 0, 0),
    new(4, 0, 1), new(5, 1, 0), new(7, 0, 0), new(5, 0, 1), new(6, 1, 0),
    new(8, 0, 0)
    ];

    private static readonly string[] AstcEndpointUnquantizationBLayoutByRange =
    [
        // KDF 1.4 Table 172: ASTC endpoint unquantization B bit layout.
        "", "", "", "", "000000000", "", "000000000", "b000b0bb0", "", "b0000bb00",
    "cb000cbcb", "", "cb0000cbc", "dcb000dcb", "", "dcb0000dc", "edcb000ed",
    "", "edcb0000e", "fedcb000f", ""
    ];

    private static ReadOnlySpan<int> AstcEndpointUnquantizationCByRange =>
    [
        // KDF 1.4 Table 172: ASTC endpoint unquantization C value.
        0, 0, 0, 0, 204, 0, 113, 93, 0, 54, 44, 0, 26, 22, 0, 13, 11, 0, 6, 5, 0
    ];

    internal static readonly byte[,] EndpointUnquantizationTable = CreateEndpointUnquantizationTable();

    private static int GetAstcLevelCount(int range) =>
        (1 + (2 * AstcIntegerSequenceRanges[range].Trits) + (4 * AstcIntegerSequenceRanges[range].Quints)) << AstcIntegerSequenceRanges[range].Bits;

    private static byte[,] CreateEndpointUnquantizationTable()
    {
        var result = new byte[TotalAstcRanges, 256];
        Span<int> values = stackalloc int[256];
        for (var range = 0; range < TotalAstcRanges; range++)
        {
            if (!IsValidEndpointRange(range))
            {
                continue;
            }

            var levels = GetAstcLevelCount(range);
            for (var i = 0; i < levels; i++)
            {
                values[i] = (UnquantAstcEndpointValue(i, range) << 8) | i;
            }

            values[..levels].Sort();
            for (var i = 0; i < levels; i++)
            {
                var packed = values[i];
                var order = packed & 0xff;
                var unquantized = packed >> 8;
                result[range, order] = checked((byte)unquantized);
            }
        }

        return result;
    }

    private static bool IsValidEndpointRange(int range) =>
        (AstcIntegerSequenceRanges[range].Trits == 0 && AstcIntegerSequenceRanges[range].Quints == 0)
        || BclCompat.ReadAt(AstcEndpointUnquantizationCByRange,range) != 0;

    private static int UnquantAstcEndpointValue(int packedValue, int range)
    {
        var bits = AstcIntegerSequenceRanges[range].Bits;
        var trits = AstcIntegerSequenceRanges[range].Trits;
        var quints = AstcIntegerSequenceRanges[range].Quints;
        return trits == 0 && quints == 0
            ? UnquantizeAstcEndpointValueFromTable172(packedValue, 0, 0, range)
            : trits != 0
                ? UnquantizeAstcEndpointValueFromTable172(packedValue & ((1 << bits) - 1), packedValue >> bits, 0, range)
                : UnquantizeAstcEndpointValueFromTable172(packedValue & ((1 << bits) - 1), 0, packedValue >> bits, range);
    }

    private static int UnquantizeAstcEndpointValueFromTable172(int packedBits, int packedTrits, int packedQuints, int range)
    {
        var bits = AstcIntegerSequenceRanges[range].Bits;
        var trits = AstcIntegerSequenceRanges[range].Trits;
        var quints = AstcIntegerSequenceRanges[range].Quints;
        if (trits == 0 && quints == 0)
        {
            var value = 0;
            var bitsLeft = 8;
            while (bitsLeft > 0)
            {
                var v = packedBits;
                var count = Math.Min(bitsLeft, bits);
                if (count < bits)
                {
                    v >>= bits - count;
                }

                value |= v << (bitsLeft - count);
                bitsLeft -= count;
            }

            return value;
        }

        var a = (packedBits & 1) != 0 ? 511 : 0;
        var c = BclCompat.ReadAt(AstcEndpointUnquantizationCByRange,range);
        var d = trits != 0 ? packedTrits : packedQuints;
        var b = 0;
        var bString = AstcEndpointUnquantizationBLayoutByRange[range];
        for (var i = 0; i < 9; i++)
        {
            b <<= 1;
            var ch = bString[i];
            if (ch != '0')
            {
                b |= (packedBits >> (ch - 'a')) & 1;
            }
        }

        var valueWithA = ((d * c) + b) ^ a;
        return (a & 0x80) | (valueWithA >> 2);
    }

    internal static void PackAstcSolidBlock(
        Span<byte> destination,
        byte red,
        byte green,
        byte blue,
        byte alpha)
    {
        destination[0] = 0xfc;
        destination[1] = 0xfd;
        destination[2] = 0xff;
        destination[3] = 0xff;
        destination[4] = 0xff;
        destination[5] = 0xff;
        destination[6] = 0xff;
        destination[7] = 0xff;

        int bitPosition = 64;
        SetAstcBits(destination, ref bitPosition, (uint)(red | red << 8), 16);
        SetAstcBits(destination, ref bitPosition, (uint)(green | green << 8), 16);
        SetAstcBits(destination, ref bitPosition, (uint)(blue | blue << 8), 16);
        SetAstcBits(destination, ref bitPosition, (uint)(alpha | alpha << 8), 16);
    }

    internal static void PackAstcIntegerSequence(
        Span<byte> destination,
        ReadOnlySpan<byte> values,
        int bitPosition,
        int valueCount,
        int range)
    {
        AstcIntegerSequenceRange sequence = AstcIntegerSequenceRanges[range];
        int groupSize = sequence.Trits != 0
            ? 5
            : sequence.Quints != 0
                ? 3
                : 0;
        if (groupSize == 0)
        {
            for (int i = 0; i < valueCount; i++)
            {
                SetAstcBits(destination, ref bitPosition, BclCompat.ReadAt(values,i), sequence.Bits);
            }

            return;
        }

        int totalGroups = (valueCount + groupSize - 1) / groupSize;
        Span<byte> group = stackalloc byte[5];
        for (int groupIndex = 0; groupIndex < totalGroups; groupIndex++)
        {
            group.Clear();
            int groupOffset = groupIndex * groupSize;
            int copyCount = Math.Min(groupSize, valueCount - groupOffset);
            values.Slice(groupOffset, copyCount).CopyTo(group);
            if (groupSize == 5)
            {
                EncodeAstcTrits(destination, group, ref bitPosition, sequence.Bits);
            }
            else
            {
                EncodeAstcQuints(destination, group, ref bitPosition, sequence.Bits);
            }
        }
    }

    private static void EncodeAstcTrits(
        Span<byte> destination,
        ReadOnlySpan<byte> values,
        ref int bitPosition,
        int packedBitCount)
    {
        int trits = 0;
        Span<int> bits = stackalloc int[5];
        int bitMask = (1 << packedBitCount) - 1;
        ReadOnlySpan<int> multipliers = [1, 3, 9, 27, 81];
        for (int i = 0; i < 5; i++)
        {
            trits += (BclCompat.ReadAt(values,i) >> packedBitCount) * BclCompat.ReadAt(multipliers,i);
            bits[i] = BclCompat.ReadAt(values,i) & bitMask;
        }

        int encodedTrits = BclCompat.ReadAt(AstcTritEncode,trits);
        uint first = checked((uint)(
            bits[0]
            | ExtractAstcBits(encodedTrits, 0, 1) << packedBitCount
            | bits[1] << (2 + packedBitCount)));
        SetAstcBits(destination, ref bitPosition, first, packedBitCount * 2 + 2);

        uint second = checked((uint)(
            ExtractAstcBits(encodedTrits, 2, 3)
            | bits[2] << 2
            | ExtractAstcBits(encodedTrits, 4, 4) << (2 + packedBitCount)
            | bits[3] << (3 + packedBitCount)
            | ExtractAstcBits(encodedTrits, 5, 6) << (3 + packedBitCount * 2)
            | bits[4] << (5 + packedBitCount * 2)
            | ExtractAstcBits(encodedTrits, 7, 7) << (5 + packedBitCount * 3)));
        SetAstcBits(destination, ref bitPosition, second, packedBitCount * 3 + 6);
    }

    private static void EncodeAstcQuints(
        Span<byte> destination,
        ReadOnlySpan<byte> values,
        ref int bitPosition,
        int packedBitCount)
    {
        int quints = 0;
        Span<int> bits = stackalloc int[3];
        int bitMask = (1 << packedBitCount) - 1;
        ReadOnlySpan<int> multipliers = [1, 5, 25];
        for (int i = 0; i < 3; i++)
        {
            quints += (BclCompat.ReadAt(values,i) >> packedBitCount) * BclCompat.ReadAt(multipliers,i);
            bits[i] = BclCompat.ReadAt(values,i) & bitMask;
        }

        int encodedQuints = BclCompat.ReadAt(AstcQuintEncode,quints);
        uint packed = checked((uint)(
            bits[0]
            | ExtractAstcBits(encodedQuints, 0, 2) << packedBitCount
            | bits[1] << (3 + packedBitCount)
            | ExtractAstcBits(encodedQuints, 3, 4) << (3 + packedBitCount * 2)
            | bits[2] << (5 + packedBitCount * 2)
            | ExtractAstcBits(encodedQuints, 5, 6) << (5 + packedBitCount * 3)));
        SetAstcBits(destination, ref bitPosition, packed, 7 + packedBitCount * 3);
    }

    internal static void SetAstcBits(
        Span<byte> destination,
        ref int bitPosition,
        uint value,
        int bitCount)
    {
        while (bitCount > 0)
        {
            int bitsToWrite = Math.Min(bitCount, 8 - (bitPosition & 7));
            uint mask = (1u << bitsToWrite) - 1u;
            destination[bitPosition >> 3] |= checked((byte)((value & mask) << (bitPosition & 7)));
            bitPosition += bitsToWrite;
            bitCount -= bitsToWrite;
            value >>= bitsToWrite;
        }
    }

    private static int ExtractAstcBits(int value, int low, int high) =>
        (value >> low) & ((1 << (high - low + 1)) - 1);

    private static ReadOnlySpan<byte> AstcTritEncode =>
    [
        0, 1, 2, 4, 5, 6, 8, 9, 10, 16, 17, 18, 20, 21, 22, 24, 25, 26,
        3, 7, 11, 19, 23, 27, 12, 13, 14, 32, 33, 34, 36, 37, 38, 40, 41, 42,
        48, 49, 50, 52, 53, 54, 56, 57, 58, 35, 39, 43, 51, 55, 59, 44, 45, 46,
        64, 65, 66, 68, 69, 70, 72, 73, 74, 80, 81, 82, 84, 85, 86, 88, 89, 90,
        67, 71, 75, 83, 87, 91, 76, 77, 78, 128, 129, 130, 132, 133, 134, 136,
        137, 138, 144, 145, 146, 148, 149, 150, 152, 153, 154, 131, 135, 139, 147,
        151, 155, 140, 141, 142, 160, 161, 162, 164, 165, 166, 168, 169, 170, 176,
        177, 178, 180, 181, 182, 184, 185, 186, 163, 167, 171, 179, 183, 187, 172,
        173, 174, 192, 193, 194, 196, 197, 198, 200, 201, 202, 208, 209, 210, 212,
        213, 214, 216, 217, 218, 195, 199, 203, 211, 215, 219, 204, 205, 206, 96,
        97, 98, 100, 101, 102, 104, 105, 106, 112, 113, 114, 116, 117, 118, 120,
        121, 122, 99, 103, 107, 115, 119, 123, 108, 109, 110, 224, 225, 226, 228,
        229, 230, 232, 233, 234, 240, 241, 242, 244, 245, 246, 248, 249, 250, 227,
        231, 235, 243, 247, 251, 236, 237, 238, 28, 29, 30, 60, 61, 62, 92, 93,
        94, 156, 157, 158, 188, 189, 190, 220, 221, 222, 31, 63, 95, 159, 191,
        223, 124, 125, 126
    ];

    private static ReadOnlySpan<byte> AstcQuintEncode =>
    [
        0, 1, 2, 3, 4, 8, 9, 10, 11, 12, 16, 17, 18, 19, 20, 24, 25, 26, 27,
        28, 5, 13, 21, 29, 6, 32, 33, 34, 35, 36, 40, 41, 42, 43, 44, 48, 49,
        50, 51, 52, 56, 57, 58, 59, 60, 37, 45, 53, 61, 14, 64, 65, 66, 67, 68,
        72, 73, 74, 75, 76, 80, 81, 82, 83, 84, 88, 89, 90, 91, 92, 69, 77, 85,
        93, 22, 96, 97, 98, 99, 100, 104, 105, 106, 107, 108, 112, 113, 114, 115,
        116, 120, 121, 122, 123, 124, 101, 109, 117, 125, 30, 102, 103, 70, 71,
        38, 110, 111, 78, 79, 46, 118, 119, 86, 87, 54, 126, 127, 94, 95, 62,
        39, 47, 55, 63, 31
    ];

    // Reuse the ASTC format's existing BISE writer and unquantization table.
    internal static int UnquantizeEtc1sAstc48(int value) => EndpointUnquantizationTable[13, value];

    internal static void PackEtc1sAstcSolid(Span<byte> dst, ReadOnlySpan<byte> endpoints)
    {
        dst.Clear();
        PackAstcSolidBlock(dst, BclCompat.ReadAt(endpoints,0), BclCompat.ReadAt(endpoints,2), BclCompat.ReadAt(endpoints,4), BclCompat.ReadAt(endpoints,6));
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
            int weight = BclCompat.ReadAt(weights,i);
            if (!binary) weight = (weight & 1) << 1 | weight >> 1;
            bit = 128 - (i + 1) * bitsPerWeight;
            SetAstcBits(dst, ref bit, (uint)weight, bitsPerWeight);
        }
    }
}
