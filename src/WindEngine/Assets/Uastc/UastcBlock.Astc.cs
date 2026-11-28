// ASTC block packing is adapted from Basis Universal.
//
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
//
// This file is a modified C# port of the UASTC-to-ASTC transcoder. Basis Universal
// and its specifications are provided "as is", without warranty of any kind.

using System;
using System.IO;

namespace WindEngine.Assets
{
    internal static partial class UastcBlock
    {
        private const int AstcBlockModeBitCount = 11;
        private const int AstcPartitionCountBitCount = 2;
        private const int AstcColorEndpointModeBitCount = 4;
        private const int AstcPartitionSeedBitCount = 10;
        private const int AstcColorComponentSelectorBitCount = 2;

        private static void TranscodeBlockToAstc(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            destination.Clear();
            if (!TryDecodeModeIndex(source, out int mode, out int bitOffset) || mode == ReservedModeIndex)
            {
                throw new InvalidDataException("UASTC LDR 4x4 block uses the reserved mode index.");
            }

            if (mode == SolidColorMode)
            {
                byte red = checked((byte)ReadBits(source, ref bitOffset, 8));
                byte green = checked((byte)ReadBits(source, ref bitOffset, 8));
                byte blue = checked((byte)ReadBits(source, ref bitOffset, 8));
                byte alpha = checked((byte)ReadBits(source, ref bitOffset, 8));
                PackAstcSolidBlock(destination, red, green, blue, alpha);
                return;
            }

            bitOffset += GetHintBitCountBeforePartitionOrEndpoints(mode);

            int subsets = 1;
            int commonPattern = 0;
            switch (mode)
            {
            case 2:
            case 4:
            case 7:
            case 9:
            case 16:
                commonPattern = checked((int)ReadBits(source, ref bitOffset, 5));
                subsets = 2;
                break;
            case 3:
                commonPattern = checked((int)ReadBits(source, ref bitOffset, 4));
                subsets = 3;
                break;
            }

            ValidateCommonPattern(mode, commonPattern);

            int totalPlanes = 1;
            int colorComponentSelector = 0;
            switch (mode)
            {
            case 6:
            case 11:
            case 13:
                colorComponentSelector = checked((int)ReadBits(source, ref bitOffset, 2));
                totalPlanes = 2;
                break;
            case 17:
                colorComponentSelector = 3;
                totalPlanes = 2;
                break;
            }

            UastcEndpointValueBlock endpointsStorage = new();
            UastcWeightValueBlock weightsStorage = new();
            Span<byte> endpoints = endpointsStorage;
            Span<byte> weights = weightsStorage;
            UnpackEndpointAndWeightBits(
                source,
                ref bitOffset,
                mode,
                subsets,
                commonPattern,
                totalPlanes,
                endpoints,
                weights);

            UndoAstcBlueContraction(mode, subsets, commonPattern, totalPlanes, endpoints, weights);
            PackAstcBlock(
                destination,
                mode,
                subsets,
                GetAstcPartitionSeed(mode, commonPattern),
                colorComponentSelector,
                endpoints,
                weights);
        }

        private static void UndoAstcBlueContraction(
            int mode,
            int subsets,
            int commonPattern,
            int totalPlanes,
            Span<byte> endpoints,
            Span<byte> weights)
        {
            int totalComponents = GetEndpointComponentCount(mode);
            if (totalComponents < 3)
            {
                return;
            }

            int endpointRange = GetAstcEndpointQuantizationRange(mode);
            Span<bool> invertSubset = stackalloc bool[3];
            invertSubset.Clear();
            bool anyInverted = false;
            for (int subset = 0; subset < subsets; subset++)
            {
                int endpointOffset = subset * totalComponents * 2;
                int lowSum = EndpointUnquantizationTable[endpointRange, endpoints[endpointOffset]]
                    + EndpointUnquantizationTable[endpointRange, endpoints[endpointOffset + 2]]
                    + EndpointUnquantizationTable[endpointRange, endpoints[endpointOffset + 4]];
                int highSum = EndpointUnquantizationTable[endpointRange, endpoints[endpointOffset + 1]]
                    + EndpointUnquantizationTable[endpointRange, endpoints[endpointOffset + 3]]
                    + EndpointUnquantizationTable[endpointRange, endpoints[endpointOffset + 5]];
                if (highSum >= lowSum)
                {
                    continue;
                }

                for (int component = 0; component < totalComponents; component++)
                {
                    int lowIndex = endpointOffset + component * 2;
                    (endpoints[lowIndex], endpoints[lowIndex + 1]) =
                        (endpoints[lowIndex + 1], endpoints[lowIndex]);
                }

                invertSubset[subset] = true;
                anyInverted = true;
            }

            if (!anyInverted)
            {
                return;
            }

            ReadOnlySpan<byte> partitionPattern = subsets >= 2
                ? GetPartitionPattern(mode, commonPattern)
                : ZeroPattern;
            int weightMask = (1 << GetWeightBitCount(mode)) - 1;
            for (int texel = 0; texel < PatternTexelCount; texel++)
            {
                if (!invertSubset[partitionPattern[texel]])
                {
                    continue;
                }

                int weightOffset = texel * totalPlanes;
                weights[weightOffset] = checked((byte)(weightMask - weights[weightOffset]));
                if (totalPlanes == 2)
                {
                    weights[weightOffset + 1] = checked((byte)(weightMask - weights[weightOffset + 1]));
                }
            }
        }

        private static void PackAstcSolidBlock(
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

        private static void PackAstcBlock(
            Span<byte> destination,
            int mode,
            int subsets,
            int partitionSeed,
            int colorComponentSelector,
            ReadOnlySpan<byte> endpoints,
            ReadOnlySpan<byte> weights)
        {
            int astcBlockMode = UastcAstcBlockModes[mode];
            destination[0] = (byte)astcBlockMode;
            destination[1] = (byte)(astcBlockMode >> 8);

            int bitPosition = AstcBlockModeBitCount;
            SetAstcBits(destination, ref bitPosition, checked((uint)(subsets - 1)), AstcPartitionCountBitCount);

            int colorEndpointMode = UastcAstcColorEndpointModes[mode];
            if (subsets == 1)
            {
                SetAstcBits(destination, ref bitPosition, checked((uint)colorEndpointMode), AstcColorEndpointModeBitCount);
            }
            else
            {
                SetAstcBits(destination, ref bitPosition, checked((uint)partitionSeed), AstcPartitionSeedBitCount);
                SetAstcBits(
                    destination,
                    ref bitPosition,
                    checked((uint)((colorEndpointMode << 2) & 63)),
                    AstcColorEndpointModeBitCount + 2);
            }

            int totalPlanes = GetPlaneCount(mode);
            int totalWeights = totalPlanes == 2 ? PatternTexelCount * 2 : PatternTexelCount;
            int weightRange = UastcAstcWeightRanges[mode];
            AstcIntegerSequenceRange weightSequence = AstcIntegerSequenceRanges[weightRange];
            if (weightSequence.Trits != 0 || weightSequence.Quints != 0)
            {
                throw new InvalidDataException("UASTC maps to an unsupported ASTC weight sequence.");
            }

            int bitsPerWeight = weightSequence.Bits;
            if (totalPlanes == 2)
            {
                int totalWeightBits = totalWeights * bitsPerWeight;
                int selectorBitPosition = 128 - totalWeightBits - AstcColorComponentSelectorBitCount;
                SetAstcBits(
                    destination,
                    ref selectorBitPosition,
                    checked((uint)colorComponentSelector),
                    AstcColorComponentSelectorBitCount);
            }

            int endpointPairCount = (1 + (colorEndpointMode >> 2)) * subsets;
            PackAstcIntegerSequence(
                destination,
                endpoints,
                bitPosition,
                endpointPairCount * 2,
                GetAstcEndpointQuantizationRange(mode));

            for (int i = 0; i < totalWeights; i++)
            {
                int weightBitPosition = 128 - bitsPerWeight - i * bitsPerWeight;
                uint reversedWeight = ReverseLowBits(weights[i], bitsPerWeight);
                SetAstcBits(destination, ref weightBitPosition, reversedWeight, bitsPerWeight);
            }
        }

        private static void PackAstcIntegerSequence(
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
                    SetAstcBits(destination, ref bitPosition, values[i], sequence.Bits);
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
                trits += (values[i] >> packedBitCount) * multipliers[i];
                bits[i] = values[i] & bitMask;
            }

            int encodedTrits = AstcTritEncode[trits];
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
                quints += (values[i] >> packedBitCount) * multipliers[i];
                bits[i] = values[i] & bitMask;
            }

            int encodedQuints = AstcQuintEncode[quints];
            uint packed = checked((uint)(
                bits[0]
                | ExtractAstcBits(encodedQuints, 0, 2) << packedBitCount
                | bits[1] << (3 + packedBitCount)
                | ExtractAstcBits(encodedQuints, 3, 4) << (3 + packedBitCount * 2)
                | bits[2] << (5 + packedBitCount * 2)
                | ExtractAstcBits(encodedQuints, 5, 6) << (5 + packedBitCount * 3)));
            SetAstcBits(destination, ref bitPosition, packed, 7 + packedBitCount * 3);
        }

        private static void SetAstcBits(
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

        private static uint ReverseLowBits(int value, int bitCount)
        {
            uint result = 0;
            for (int bit = 0; bit < bitCount; bit++)
            {
                result = (result << 1) | (uint)((value >> bit) & 1);
            }

            return result;
        }

        private static int GetAstcPartitionSeed(int mode, int commonPattern) =>
            mode switch
            {
                2 or 4 or 9 or 16 => AstcPartitionSeeds2[commonPattern],
                3 => AstcPartitionSeeds3[commonPattern],
                7 => AstcPartitionSeedsMode7[commonPattern],
                _ => 0
            };

        private static ReadOnlySpan<ushort> AstcPartitionSeeds2 =>
        [
            28, 20, 16, 29, 91, 9, 107, 72, 149, 204, 50, 114, 496, 17, 78,
            39, 252, 828, 43, 156, 116, 210, 476, 273, 684, 359, 246, 195, 694, 524
        ];

        private static ReadOnlySpan<ushort> AstcPartitionSeeds3 =>
            [260, 74, 32, 156, 183, 15, 745, 0, 335, 902, 254];

        private static ReadOnlySpan<ushort> AstcPartitionSeedsMode7 =>
            [36, 48, 61, 137, 161, 183, 226, 281, 302, 307, 479, 495, 593, 594, 605, 799, 812, 988, 993];

        private static ReadOnlySpan<ushort> UastcAstcBlockModes =>
        [
            0x242, 0x42, 0x53, 0x42, 0x42, 0x53, 0x442, 0x42, 0, 0x42,
            0x242, 0x442, 0x53, 0x441, 0x42, 0x242, 0x42, 0x442, 0x253
        ];

        private static ReadOnlySpan<byte> UastcAstcWeightRanges =>
            [8, 2, 5, 2, 2, 5, 2, 2, 0, 2, 8, 2, 5, 0, 2, 8, 2, 2, 11];

        private static ReadOnlySpan<byte> UastcAstcColorEndpointModes =>
            [8, 8, 8, 8, 8, 8, 8, 8, 0, 12, 12, 12, 12, 12, 12, 4, 4, 4, 8];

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
    }
}