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

using static WindEngine.Textures.Basis.Shared.AstcBlockPacker;

namespace WindEngine.Textures.Basis.Uastc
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
            Span<byte> endpoints = endpointsStorage.AsSpan();
            Span<byte> weights = weightsStorage.AsSpan();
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
                if (!invertSubset[BclCompat.ReadAt(partitionPattern,texel)])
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

        private static void PackAstcBlock(
            Span<byte> destination,
            int mode,
            int subsets,
            int partitionSeed,
            int colorComponentSelector,
            ReadOnlySpan<byte> endpoints,
            ReadOnlySpan<byte> weights)
        {
            int astcBlockMode = BclCompat.ReadAt(UastcAstcBlockModes,mode);
            destination[0] = (byte)astcBlockMode;
            destination[1] = (byte)(astcBlockMode >> 8);

            int bitPosition = AstcBlockModeBitCount;
            SetAstcBits(destination, ref bitPosition, checked((uint)(subsets - 1)), AstcPartitionCountBitCount);

            int colorEndpointMode = BclCompat.ReadAt(UastcAstcColorEndpointModes,mode);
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
            int weightRange = BclCompat.ReadAt(UastcAstcWeightRanges,mode);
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
                uint reversedWeight = ReverseLowBits(BclCompat.ReadAt(weights,i), bitsPerWeight);
                SetAstcBits(destination, ref weightBitPosition, reversedWeight, bitsPerWeight);
            }
        }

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
                2 or 4 or 9 or 16 => BclCompat.ReadAt(AstcPartitionSeeds2,commonPattern),
                3 => BclCompat.ReadAt(AstcPartitionSeeds3,commonPattern),
                7 => BclCompat.ReadAt(AstcPartitionSeedsMode7,commonPattern),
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
    }
}
