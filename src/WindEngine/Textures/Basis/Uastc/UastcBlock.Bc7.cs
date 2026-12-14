// BC7 transcoding is a modified C# port of Basis Universal.
//
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Pixels;
using static WindEngine.Textures.Basis.Shared.AstcBlockPacker;

namespace WindEngine.Textures.Basis.Uastc
{
    internal static partial class UastcBlock
    {
        private static readonly Bc7EndpointMatch[] BasisBc7Mode6SolidEndpointTable =
            CreateBasisBc7Mode6SolidEndpointTable();
        private static readonly Bc7EndpointMatch[] BasisBc7Mode5SolidEndpointTable =
            CreateBasisBc7Mode5SolidEndpointTable();

        private static partial void TranscodeBlockToBc7(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            if (!TryUnpackBasisBlock(source, out BasisUastcBlock block))
            {
                throw new InvalidDataException("Invalid UASTC block.");
            }

            Bc7Result result = default;
            result.IndexSelector = 0;
            if (!TryTranscodeBasisBc7(block, ref result))
            {
                throw new InvalidDataException($"Unsupported UASTC mode {block.Mode} for BC7 transcoding.");
            }

            PackBasisBc7(result, destination);
        }

        private static bool TryTranscodeBasisBc7(in BasisUastcBlock block, ref Bc7Result result)
        {
            int mode = block.Mode;
            int endpointRange = mode == SolidColorMode ? 0 : GetAstcEndpointQuantizationRange(mode);
            int componentCount = mode == SolidColorMode ? 4 : GetEndpointComponentCount(mode);
            switch (mode)
            {
            case 0:
            case 5:
            case 10:
            case 12:
            case 14:
            case 15:
            case 18:
                result.Mode = 6;
                Span<float> low = stackalloc float[4];
                Span<float> high = stackalloc float[4];
                GetBasisBc7EndpointFloats(block, endpointRange, componentCount, 0, low, high);
                DetermineBasisBc7UniquePBits(
                    componentCount == 2 ? 4 : componentCount,
                    7,
                    low,
                    high,
                    out result.Low[0],
                    out result.High[0],
                    out byte lowPBit,
                    out byte highPBit);
                if (componentCount == 3)
                {
                    result.Low[0].Alpha = 127;
                    result.High[0].Alpha = 127;
                }

                result.PBits[0] = lowPBit;
                result.PBits[1] = highPBit;
                ReadOnlySpan<byte> selectorTranslation = mode switch
                {
                    18 => BasisBc7FiveToFourSelectors,
                    14 => BasisBc7TwoToFourSelectors,
                    5 or 12 => BasisBc7ThreeToFourSelectors,
                    _ => default
                };
                for (int i = 0; i < BasisBlockPixelCount; i++)
                {
                    result.Selectors[i] = selectorTranslation.IsEmpty
                        ? block.Weights[i]
                        : BclCompat.ReadAt(selectorTranslation,block.Weights[i]);
                }

                SetBasisBc7SinglePartition(ref result);
                return true;

            case 1:
                result.Mode = 3;
                Span<float> mode1Low = stackalloc float[4]
                {
                        block.Endpoints[0] / 255.0f,
                        block.Endpoints[2] / 255.0f,
                        block.Endpoints[4] / 255.0f,
                        1.0f
                    };
                Span<float> mode1High = stackalloc float[4]
                {
                        block.Endpoints[1] / 255.0f,
                        block.Endpoints[3] / 255.0f,
                        block.Endpoints[5] / 255.0f,
                        1.0f
                    };
                DetermineBasisBc7UniquePBits(
                    3,
                    7,
                    mode1Low,
                    mode1High,
                    out Bc7Color mode1Minimum,
                    out Bc7Color mode1Maximum,
                    out byte mode1LowPBit,
                    out byte mode1HighPBit);
                for (int subset = 0; subset < 2; subset++)
                {
                    result.Low[subset] = mode1Minimum;
                    result.High[subset] = mode1Maximum;
                    result.PBits[subset * 2] = mode1LowPBit;
                    result.PBits[subset * 2 + 1] = mode1HighPBit;
                }

                block.Weights[..BasisBlockPixelCount].CopyTo(result.Selectors.AsSpan());
                BasisBc7Partition2Mode0Pattern.CopyTo(result.PartitionPattern.AsSpan());
                return true;

            case 2:
                result.Mode = 1;
                result.Partition = BclCompat.ReadAt(BasisBc7CommonPartition2Ids,block.CommonPattern);
                bool mode2Invert = BclCompat.ReadAt(BasisBc7CommonPartition2Invert,block.CommonPattern) != 0;
                Span<float> mode2SubsetLow = stackalloc float[4];
                Span<float> mode2SubsetHigh = stackalloc float[4];
                for (int subset = 0; subset < 2; subset++)
                {
                    mode2SubsetLow.Clear();
                    mode2SubsetHigh.Clear();
                    mode2SubsetLow[3] = 1;
                    mode2SubsetHigh[3] = 1;
                    for (int component = 0; component < 3; component++)
                    {
                        int value = block.Endpoints[component * 2 + subset * 6];
                        mode2SubsetLow[component] = ((value << 4) | value) / 255.0f;
                        value = block.Endpoints[component * 2 + subset * 6 + 1];
                        mode2SubsetHigh[component] = ((value << 4) | value) / 255.0f;
                    }

                    DetermineBasisBc7SharedPBits(
                        3,
                        6,
                        mode2SubsetLow,
                        mode2SubsetHigh,
                        out Bc7Color minimum,
                        out Bc7Color maximum,
                        out byte sharedPBit);
                    int bc7Subset = mode2Invert ? 1 - subset : subset;
                    result.Low[bc7Subset] = minimum;
                    result.High[bc7Subset] = maximum;
                    result.PBits[bc7Subset * 2] = sharedPBit;
                }

                block.Weights[..BasisBlockPixelCount].CopyTo(result.Selectors.AsSpan());
                SetBasisBc7PartitionFromUastc(block, ref result, mode2Invert, default);
                return true;

            case 3:
                result.Mode = 2;
                result.Partition = BclCompat.ReadAt(BasisBc7CommonPartition3Ids,block.CommonPattern);
                ReadOnlySpan<byte> permutation = GetBasisBc7PartitionPermutation(
                    BclCompat.ReadAt(BasisBc7CommonPartition3Permutations,block.CommonPattern));
                for (int subset = 0; subset < 3; subset++)
                {
                    int bc7Subset = BclCompat.ReadAt(permutation,subset);
                    for (int component = 0; component < 3; component++)
                    {
                        int lowValue = EndpointUnquantizationTable[
                            endpointRange,
                            block.Endpoints[component * 2 + subset * 6]];
                        int highValue = EndpointUnquantizationTable[
                            endpointRange,
                            block.Endpoints[component * 2 + subset * 6 + 1]];
                        result.Low[bc7Subset][component] = checked((byte)((lowValue * 31 + 127) / 255));
                        result.High[bc7Subset][component] = checked((byte)((highValue * 31 + 127) / 255));
                    }
                }

                block.Weights[..BasisBlockPixelCount].CopyTo(result.Selectors.AsSpan());
                SetBasisBc7PartitionFromUastc(block, ref result, false, permutation);
                return true;

            case 4:
                result.Mode = 3;
                result.Partition = BclCompat.ReadAt(BasisBc7CommonPartition2Ids,block.CommonPattern);
                bool mode4Invert = BclCompat.ReadAt(BasisBc7CommonPartition2Invert,block.CommonPattern) != 0;
                Span<float> mode4SubsetLow = stackalloc float[4];
                Span<float> mode4SubsetHigh = stackalloc float[4];
                for (int subset = 0; subset < 2; subset++)
                {
                    mode4SubsetLow.Clear();
                    mode4SubsetHigh.Clear();
                    mode4SubsetLow[3] = 1;
                    mode4SubsetHigh[3] = 1;
                    for (int component = 0; component < 3; component++)
                    {
                        mode4SubsetLow[component] = EndpointUnquantizationTable[
                            endpointRange,
                            block.Endpoints[component * 2 + subset * 6]] / 255.0f;
                        mode4SubsetHigh[component] = EndpointUnquantizationTable[
                            endpointRange,
                            block.Endpoints[component * 2 + subset * 6 + 1]] / 255.0f;
                    }

                    DetermineBasisBc7UniquePBits(
                        3,
                        7,
                        mode4SubsetLow,
                        mode4SubsetHigh,
                        out Bc7Color minimum,
                        out Bc7Color maximum,
                        out byte minimumPBit,
                        out byte maximumPBit);
                    int bc7Subset = mode4Invert ? 1 - subset : subset;
                    minimum.Alpha = 127;
                    maximum.Alpha = 127;
                    result.Low[bc7Subset] = minimum;
                    result.High[bc7Subset] = maximum;
                    result.PBits[bc7Subset * 2] = minimumPBit;
                    result.PBits[bc7Subset * 2 + 1] = maximumPBit;
                }

                block.Weights[..BasisBlockPixelCount].CopyTo(result.Selectors.AsSpan());
                SetBasisBc7PartitionFromUastc(block, ref result, mode4Invert, default);
                return true;

            case 6:
            case 11:
            case 13:
            case 17:
                result.Mode = 5;
                result.Rotation = (block.ColorComponentSelector + 1) & 3;
                if (componentCount == 2)
                {
                    int lowLuminance = EndpointUnquantizationTable[endpointRange, block.Endpoints[0]];
                    int highLuminance = EndpointUnquantizationTable[endpointRange, block.Endpoints[1]];
                    byte lowColor = checked((byte)((lowLuminance * 127 + 127) / 255));
                    byte highColor = checked((byte)((highLuminance * 127 + 127) / 255));
                    result.Low[0] = new Bc7Color(lowColor, lowColor, lowColor,
                        EndpointUnquantizationTable[endpointRange, block.Endpoints[2]]);
                    result.High[0] = new Bc7Color(highColor, highColor, highColor,
                        EndpointUnquantizationTable[endpointRange, block.Endpoints[3]]);
                }
                else
                {
                    for (int astcComponent = 0; astcComponent < 4; astcComponent++)
                    {
                        int bc7Component = astcComponent;
                        if (astcComponent == block.ColorComponentSelector)
                        {
                            bc7Component = 3;
                        }
                        else if (astcComponent == 3)
                        {
                            bc7Component = block.ColorComponentSelector;
                        }

                        int lowValue = 255;
                        int highValue = 255;
                        if (astcComponent < componentCount)
                        {
                            lowValue = EndpointUnquantizationTable[endpointRange, block.Endpoints[astcComponent * 2]];
                            highValue = EndpointUnquantizationTable[endpointRange, block.Endpoints[astcComponent * 2 + 1]];
                        }

                        if (bc7Component < 3)
                        {
                            lowValue = (lowValue * 127 + 127) / 255;
                            highValue = (highValue * 127 + 127) / 255;
                        }

                        result.Low[0][bc7Component] = checked((byte)lowValue);
                        result.High[0][bc7Component] = checked((byte)highValue);
                    }
                }

                for (int i = 0; i < BasisBlockPixelCount; i++)
                {
                    result.Selectors[i] = mode == 13
                        ? checked((byte)(block.Weights[i * 2] != 0 ? 3 : 0))
                        : block.Weights[i * 2];
                    result.AlphaSelectors[i] = mode == 13
                        ? checked((byte)(block.Weights[i * 2 + 1] != 0 ? 3 : 0))
                        : block.Weights[i * 2 + 1];
                }

                SetBasisBc7SinglePartition(ref result);
                return true;

            case 7:
                result.Mode = 2;
                result.Partition = BclCompat.ReadAt(BasisBc7Mode7Partition3Ids,block.CommonPattern);
                int conversion = BclCompat.ReadAt(BasisBc7Mode7PartitionConversion,block.CommonPattern);
                for (int bc7Subset = 0; bc7Subset < 3; bc7Subset++)
                {
                    int astcSubset = ConvertBasisBc7Partition3To2(bc7Subset, conversion);
                    for (int component = 0; component < 3; component++)
                    {
                        int lowValue = EndpointUnquantizationTable[
                            endpointRange,
                            block.Endpoints[component * 2 + astcSubset * 6]];
                        int highValue = EndpointUnquantizationTable[
                            endpointRange,
                            block.Endpoints[component * 2 + astcSubset * 6 + 1]];
                        result.Low[bc7Subset][component] = checked((byte)((lowValue * 31 + 127) / 255));
                        result.High[bc7Subset][component] = checked((byte)((highValue * 31 + 127) / 255));
                    }
                }

                block.Weights[..BasisBlockPixelCount].CopyTo(result.Selectors.AsSpan());
                GetBasisBc7Mode7PartitionPattern(block.CommonPattern).CopyTo(result.PartitionPattern.AsSpan());
                return true;

            case SolidColorMode:
                EncodeBasisBc7Solid(block.SolidColor, ref result);
                SetBasisBc7SinglePartition(ref result);
                return true;

            case 9:
            case 16:
                result.Mode = 7;
                result.Partition = BclCompat.ReadAt(BasisBc7CommonPartition2Ids,block.CommonPattern);
                bool mode9Invert = BclCompat.ReadAt(BasisBc7CommonPartition2Invert,block.CommonPattern) != 0;
                Span<float> mode9SubsetLow = stackalloc float[4];
                Span<float> mode9SubsetHigh = stackalloc float[4];
                for (int astcSubset = 0; astcSubset < 2; astcSubset++)
                {
                    GetBasisBc7EndpointFloats(
                        block,
                        endpointRange,
                        componentCount,
                        astcSubset,
                        mode9SubsetLow,
                        mode9SubsetHigh);
                    DetermineBasisBc7UniquePBits(
                        4,
                        5,
                        mode9SubsetLow,
                        mode9SubsetHigh,
                        out Bc7Color minimum,
                        out Bc7Color maximum,
                        out byte minimumPBit,
                        out byte maximumPBit);
                    int bc7Subset = mode9Invert ? 1 - astcSubset : astcSubset;
                    result.Low[bc7Subset] = minimum;
                    result.High[bc7Subset] = maximum;
                    result.PBits[bc7Subset * 2] = minimumPBit;
                    result.PBits[bc7Subset * 2 + 1] = maximumPBit;
                }

                block.Weights[..BasisBlockPixelCount].CopyTo(result.Selectors.AsSpan());
                SetBasisBc7PartitionFromUastc(block, ref result, mode9Invert, default);
                return true;
            }

            return false;
        }

        private static void GetBasisBc7EndpointFloats(
            in BasisUastcBlock block,
            int endpointRange,
            int componentCount,
            int subset,
            Span<float> low,
            Span<float> high)
        {
            if (componentCount == 2)
            {
                int offset = subset * 4;
                float lowLuminance = EndpointUnquantizationTable[endpointRange, block.Endpoints[offset]] / 255.0f;
                float highLuminance = EndpointUnquantizationTable[endpointRange, block.Endpoints[offset + 1]] / 255.0f;
                low[0] = low[1] = low[2] = lowLuminance;
                high[0] = high[1] = high[2] = highLuminance;
                low[3] = EndpointUnquantizationTable[endpointRange, block.Endpoints[offset + 2]] / 255.0f;
                high[3] = EndpointUnquantizationTable[endpointRange, block.Endpoints[offset + 3]] / 255.0f;
                return;
            }

            int endpointOffset = subset * componentCount * 2;
            low[0] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset]] / 255.0f;
            low[1] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 2]] / 255.0f;
            low[2] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 4]] / 255.0f;
            high[0] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 1]] / 255.0f;
            high[1] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 3]] / 255.0f;
            high[2] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 5]] / 255.0f;
            if (componentCount == 4)
            {
                low[3] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 6]] / 255.0f;
                high[3] = EndpointUnquantizationTable[endpointRange, block.Endpoints[endpointOffset + 7]] / 255.0f;
            }
            else
            {
                low[3] = 1.0f;
                high[3] = 1.0f;
            }
        }

        private static void DetermineBasisBc7SharedPBits(
            int componentCount,
            int componentBits,
            ReadOnlySpan<float> low,
            ReadOnlySpan<float> high,
            out Bc7Color bestLow,
            out Bc7Color bestHigh,
            out byte bestPBit)
        {
            int totalBits = componentBits + 1;
            int maximum = (1 << totalBits) - 1;
            float scale = maximum;
            float bestError = float.MaxValue;
            bestLow = default;
            bestHigh = default;
            bestPBit = 0;
            for (byte pBit = 0; pBit < 2; pBit++)
            {
                Bc7Color candidateLow = default;
                Bc7Color candidateHigh = default;
                Bc7Color expandedLow = default;
                Bc7Color expandedHigh = default;
                for (int component = 0; component < 4; component++)
                {
                    int lowValue = Math.Clamp(
                        checked((int)((BclCompat.ReadAt(low,component) * scale - pBit) / 2.0f + 0.5f)) * 2 + pBit,
                        pBit,
                        maximum - 1 + pBit);
                    int highValue = Math.Clamp(
                        checked((int)((BclCompat.ReadAt(high,component) * scale - pBit) / 2.0f + 0.5f)) * 2 + pBit,
                        pBit,
                        maximum - 1 + pBit);
                    candidateLow[component] = checked((byte)(lowValue >> 1));
                    candidateHigh[component] = checked((byte)(highValue >> 1));
                    expandedLow[component] = ExpandBasisBc7Endpoint(lowValue, totalBits);
                    expandedHigh[component] = ExpandBasisBc7Endpoint(highValue, totalBits);
                }

                float error = 0;
                for (int component = 0; component < componentCount; component++)
                {
                    float lowDelta = expandedLow[component] / 255.0f - BclCompat.ReadAt(low,component);
                    float highDelta = expandedHigh[component] / 255.0f - BclCompat.ReadAt(high,component);
                    error += lowDelta * lowDelta + highDelta * highDelta;
                }

                if (error < bestError)
                {
                    bestError = error;
                    bestLow = candidateLow;
                    bestHigh = candidateHigh;
                    bestPBit = pBit;
                }
            }
        }

        private static void DetermineBasisBc7UniquePBits(
            int componentCount,
            int componentBits,
            ReadOnlySpan<float> low,
            ReadOnlySpan<float> high,
            out Bc7Color bestLow,
            out Bc7Color bestHigh,
            out byte bestLowPBit,
            out byte bestHighPBit)
        {
            int totalBits = componentBits + 1;
            int maximum = (1 << totalBits) - 1;
            float scale = maximum;
            float bestLowError = float.MaxValue;
            float bestHighError = float.MaxValue;
            bestLow = default;
            bestHigh = default;
            bestLowPBit = 0;
            bestHighPBit = 0;
            for (byte pBit = 0; pBit < 2; pBit++)
            {
                Bc7Color candidateLow = default;
                Bc7Color candidateHigh = default;
                Bc7Color expandedLow = default;
                Bc7Color expandedHigh = default;
                for (int component = 0; component < 4; component++)
                {
                    int lowValue = Math.Clamp(
                        checked((int)((BclCompat.ReadAt(low,component) * scale - pBit) / 2.0f + 0.5f)) * 2 + pBit,
                        pBit,
                        maximum - 1 + pBit);
                    int highValue = Math.Clamp(
                        checked((int)((BclCompat.ReadAt(high,component) * scale - pBit) / 2.0f + 0.5f)) * 2 + pBit,
                        pBit,
                        maximum - 1 + pBit);
                    candidateLow[component] = checked((byte)(lowValue >> 1));
                    candidateHigh[component] = checked((byte)(highValue >> 1));
                    expandedLow[component] = ExpandBasisBc7Endpoint(lowValue, totalBits);
                    expandedHigh[component] = ExpandBasisBc7Endpoint(highValue, totalBits);
                }

                float lowError = 0;
                float highError = 0;
                for (int component = 0; component < componentCount; component++)
                {
                    float lowDelta = expandedLow[component] - BclCompat.ReadAt(low,component) * 255.0f;
                    float highDelta = expandedHigh[component] - BclCompat.ReadAt(high,component) * 255.0f;
                    lowError += lowDelta * lowDelta;
                    highError += highDelta * highDelta;
                }

                if (lowError < bestLowError)
                {
                    bestLowError = lowError;
                    bestLow = candidateLow;
                    bestLowPBit = pBit;
                }

                if (highError < bestHighError)
                {
                    bestHighError = highError;
                    bestHigh = candidateHigh;
                    bestHighPBit = pBit;
                }
            }
        }

        private static byte ExpandBasisBc7Endpoint(int value, int bits)
        {
            int expanded = value << (8 - bits);
            expanded |= expanded >> bits;
            return checked((byte)expanded);
        }

        private static void EncodeBasisBc7Solid(Rgba8 color, ref Bc7Result result)
        {
            Span<byte> components = stackalloc byte[4] { color.Red, color.Green, color.Blue, color.Alpha };
            Span<Bc7EndpointMatch> mode6P0 = stackalloc Bc7EndpointMatch[4];
            Span<Bc7EndpointMatch> mode6P1 = stackalloc Bc7EndpointMatch[4];
            int error0 = 0;
            int error1 = 0;
            for (int component = 0; component < 4; component++)
            {
                mode6P0[component] = BasisBc7Mode6SolidEndpointTable[components[component] * 2];
                mode6P1[component] = BasisBc7Mode6SolidEndpointTable[components[component] * 2 + 1];
                error0 += mode6P0[component].Error;
                error1 += mode6P1[component].Error;
            }

            if (error0 > 0 && error1 > 0)
            {
                result.Mode = 5;
                for (int component = 0; component < 3; component++)
                {
                    Bc7EndpointMatch match = BasisBc7Mode5SolidEndpointTable[components[component]];
                    result.Low[0][component] = match.Low;
                    result.High[0][component] = match.High;
                }

                result.Low[0].Alpha = color.Alpha;
                result.High[0].Alpha = color.Alpha;
                result.Selectors[..BasisBlockPixelCount].Fill(1);
            }
            else
            {
                result.Mode = 6;
                int pBit = error1 < error0 ? 1 : 0;
                for (int component = 0; component < 4; component++)
                {
                    Bc7EndpointMatch match = pBit == 0 ? mode6P0[component] : mode6P1[component];
                    result.Low[0][component] = match.Low;
                    result.High[0][component] = match.High;
                }

                result.PBits[0] = checked((byte)pBit);
                result.PBits[1] = checked((byte)pBit);
                result.Selectors[..BasisBlockPixelCount].Fill(5);
            }
        }

        private static Bc7EndpointMatch[] CreateBasisBc7Mode6SolidEndpointTable()
        {
            Bc7EndpointMatch[] result = new Bc7EndpointMatch[256 * 2];
            for (int color = 0; color < 256; color++)
            {
                result[color * 2] = FindBasisBc7Mode6SolidEndpoints(color, 0);
                result[color * 2 + 1] = FindBasisBc7Mode6SolidEndpoints(color, 1);
            }

            return result;
        }

        private static Bc7EndpointMatch[] CreateBasisBc7Mode5SolidEndpointTable()
        {
            Bc7EndpointMatch[] result = new Bc7EndpointMatch[256];
            for (int color = 0; color < result.Length; color++)
            {
                result[color] = FindBasisBc7Mode5SolidEndpoints(color);
            }

            return result;
        }

        private static Bc7EndpointMatch FindBasisBc7Mode6SolidEndpoints(int color, int pBit)
        {
            int bestError = ushort.MaxValue;
            byte bestLow = 0;
            byte bestHigh = 0;
            const int weight = 21;
            for (int low = 0; low < 128; low++)
            {
                int expandedLow = low << 1 | pBit;
                for (int high = 0; high < 128; high++)
                {
                    int expandedHigh = high << 1 | pBit;
                    int interpolated = (expandedLow * (64 - weight) + expandedHigh * weight + 32) >> 6;
                    int delta = interpolated - color;
                    int error = delta * delta;
                    if (error < bestError)
                    {
                        bestError = error;
                        bestLow = checked((byte)low);
                        bestHigh = checked((byte)high);
                    }
                }
            }

            return new Bc7EndpointMatch(checked((ushort)bestError), bestLow, bestHigh);
        }

        private static Bc7EndpointMatch FindBasisBc7Mode5SolidEndpoints(int color)
        {
            int bestError = ushort.MaxValue;
            byte bestLow = 0;
            byte bestHigh = 0;
            const int weight = 21;
            for (int low = 0; low < 128; low++)
            {
                int expandedLow = low << 1 | low >> 6;
                for (int high = 0; high < 128; high++)
                {
                    int expandedHigh = high << 1 | high >> 6;
                    int interpolated = (expandedLow * (64 - weight) + expandedHigh * weight + 32) >> 6;
                    int delta = interpolated - color;
                    int error = delta * delta;
                    if (error < bestError)
                    {
                        bestError = error;
                        bestLow = checked((byte)low);
                        bestHigh = checked((byte)high);
                    }
                }
            }

            return new Bc7EndpointMatch(checked((ushort)bestError), bestLow, bestHigh);
        }

        private static void SetBasisBc7SinglePartition(ref Bc7Result result)
        {
            result.PartitionPattern[..BasisBlockPixelCount].Clear();
        }

        private static void SetBasisBc7PartitionFromUastc(
            in BasisUastcBlock block,
            ref Bc7Result result,
            bool invert,
            ReadOnlySpan<byte> permutation)
        {
            ReadOnlySpan<byte> sourcePattern = GetPartitionPattern(block.Mode, block.CommonPattern);
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                int subset = BclCompat.ReadAt(sourcePattern,i);
                if (!permutation.IsEmpty)
                {
                    subset = BclCompat.ReadAt(permutation,subset);
                }
                else if (invert)
                {
                    subset = 1 - subset;
                }

                result.PartitionPattern[i] = checked((byte)subset);
            }
        }

        private static int ConvertBasisBc7Partition3To2(int partition, int conversion)
        {
            switch (conversion >> 1)
            {
            case 0:
                partition = partition <= 1 ? 0 : 1;
                break;
            case 1:
                partition = partition == 0 ? 0 : 1;
                break;
            case 2:
                partition = partition is 0 or 2 ? 0 : 1;
                break;
            }

            return (conversion & 1) != 0 ? 1 - partition : partition;
        }

        private static void PackBasisBc7(in Bc7Result source, Span<byte> destination)
        {
            Bc7Result result = source;
            int subsetCount = BclCompat.ReadAt(BasisBc7SubsetCounts,result.Mode);
            Span<int> anchors = stackalloc int[3] { -1, -1, -1 };
            for (int subset = 0; subset < subsetCount; subset++)
            {
                int anchor = subset == 0
                    ? 0
                    : subsetCount == 3
                        ? subset == 1
                            ? BclCompat.ReadAt(BasisBc7ThirdSubsetAnchor1,result.Partition)
                            : BclCompat.ReadAt(BasisBc7ThirdSubsetAnchor2,result.Partition)
                        : BclCompat.ReadAt(BasisBc7SecondSubsetAnchor,result.Partition);
                anchors[subset] = anchor;
                int colorIndexBits = GetBasisBc7ColorIndexSize(result.Mode, result.IndexSelector);
                int colorIndexCount = 1 << colorIndexBits;
                if ((result.Selectors[anchor] & (colorIndexCount >> 1)) != 0)
                {
                    for (int i = 0; i < BasisBlockPixelCount; i++)
                    {
                        if (result.PartitionPattern[i] == subset)
                        {
                            result.Selectors[i] = checked((byte)(colorIndexCount - 1 - result.Selectors[i]));
                        }
                    }

                    if (BasisBc7HasSeparateAlphaSelectors(result.Mode))
                    {
                        for (int component = 0; component < 3; component++)
                        {
                            (result.Low[subset][component], result.High[subset][component]) =
                                (result.High[subset][component], result.Low[subset][component]);
                        }
                    }
                    else
                    {
                        (result.Low[subset], result.High[subset]) = (result.High[subset], result.Low[subset]);
                    }

                    if (BclCompat.ReadAt(BasisBc7ModeHasSharedPBits,result.Mode) == 0)
                    {
                        (result.PBits[subset * 2], result.PBits[subset * 2 + 1]) =
                            (result.PBits[subset * 2 + 1], result.PBits[subset * 2]);
                    }
                }

                if (BasisBc7HasSeparateAlphaSelectors(result.Mode))
                {
                    int alphaIndexBits = GetBasisBc7AlphaIndexSize(result.Mode, result.IndexSelector);
                    int alphaIndexCount = 1 << alphaIndexBits;
                    if ((result.AlphaSelectors[anchor] & (alphaIndexCount >> 1)) != 0)
                    {
                        for (int i = 0; i < BasisBlockPixelCount; i++)
                        {
                            if (result.PartitionPattern[i] == subset)
                            {
                                result.AlphaSelectors[i] = checked((byte)(alphaIndexCount - 1 - result.AlphaSelectors[i]));
                            }
                        }

                        (result.Low[subset].Alpha, result.High[subset].Alpha) =
                            (result.High[subset].Alpha, result.Low[subset].Alpha);
                    }
                }
            }

            destination[..16].Clear();
            int bitOffset = 0;
            SetBasisBc7Bits(destination, ref bitOffset, 1 << result.Mode, result.Mode + 1);
            if (result.Mode is 4 or 5)
            {
                SetBasisBc7Bits(destination, ref bitOffset, result.Rotation, 2);
            }

            if (result.Mode == 4)
            {
                SetBasisBc7Bits(destination, ref bitOffset, result.IndexSelector, 1);
            }

            int partitionBits = BclCompat.ReadAt(BasisBc7PartitionBits,result.Mode);
            if (partitionBits != 0)
            {
                SetBasisBc7Bits(destination, ref bitOffset, result.Partition, partitionBits);
            }

            int componentCount = result.Mode >= 4 ? 4 : 3;
            for (int component = 0; component < componentCount; component++)
            {
                int precision = component == 3
                    ? BclCompat.ReadAt(BasisBc7AlphaPrecision,result.Mode)
                    : BclCompat.ReadAt(BasisBc7ColorPrecision,result.Mode);
                for (int subset = 0; subset < subsetCount; subset++)
                {
                    SetBasisBc7Bits(destination, ref bitOffset, result.Low[subset][component], precision);
                    SetBasisBc7Bits(destination, ref bitOffset, result.High[subset][component], precision);
                }
            }

            if (BclCompat.ReadAt(BasisBc7ModeHasPBits,result.Mode) != 0)
            {
                for (int subset = 0; subset < subsetCount; subset++)
                {
                    SetBasisBc7Bits(destination, ref bitOffset, result.PBits[subset * 2], 1);
                    if (BclCompat.ReadAt(BasisBc7ModeHasSharedPBits,result.Mode) == 0)
                    {
                        SetBasisBc7Bits(destination, ref bitOffset, result.PBits[subset * 2 + 1], 1);
                    }
                }
            }

            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                int bits = result.IndexSelector != 0
                    ? GetBasisBc7AlphaIndexSize(result.Mode, result.IndexSelector)
                    : GetBasisBc7ColorIndexSize(result.Mode, result.IndexSelector);
                if (i == anchors[0] || i == anchors[1] || i == anchors[2])
                {
                    bits--;
                }

                int selector = result.IndexSelector != 0 ? result.AlphaSelectors[i] : result.Selectors[i];
                SetBasisBc7Bits(destination, ref bitOffset, selector, bits);
            }

            if (BasisBc7HasSeparateAlphaSelectors(result.Mode))
            {
                for (int i = 0; i < BasisBlockPixelCount; i++)
                {
                    int bits = result.IndexSelector != 0
                        ? GetBasisBc7ColorIndexSize(result.Mode, result.IndexSelector)
                        : GetBasisBc7AlphaIndexSize(result.Mode, result.IndexSelector);
                    if (i == anchors[0] || i == anchors[1] || i == anchors[2])
                    {
                        bits--;
                    }

                    int selector = result.IndexSelector != 0 ? result.Selectors[i] : result.AlphaSelectors[i];
                    SetBasisBc7Bits(destination, ref bitOffset, selector, bits);
                }
            }

            if (bitOffset != 128)
            {
                throw new InvalidDataException("The BC7 block did not consume exactly 128 bits.");
            }
        }

        private static void SetBasisBc7Bits(Span<byte> destination, ref int bitOffset, int value, int bitCount)
        {
            while (bitCount > 0)
            {
                int writeCount = Math.Min(8 - (bitOffset & 7), bitCount);
                destination[bitOffset >> 3] |= checked((byte)((value << (bitOffset & 7)) & byte.MaxValue));
                value >>= writeCount;
                bitCount -= writeCount;
                bitOffset += writeCount;
            }
        }

        private static bool BasisBc7HasSeparateAlphaSelectors(int mode) => mode is 4 or 5;
        private static int GetBasisBc7ColorIndexSize(int mode, int indexSelector) =>
            BclCompat.ReadAt(BasisBc7ColorIndexBits,mode) + indexSelector;
        private static int GetBasisBc7AlphaIndexSize(int mode, int indexSelector) =>
            BclCompat.ReadAt(BasisBc7AlphaIndexBits,mode) - indexSelector;

        private static ReadOnlySpan<byte> GetBasisBc7PartitionPermutation(int index) =>
            index switch
            {
                0 => [0, 1, 2],
                1 => [1, 2, 0],
                2 => [2, 0, 1],
                3 => [2, 1, 0],
                4 => [0, 2, 1],
                5 => [1, 0, 2],
                _ => throw new InvalidDataException("Invalid BC7 partition permutation.")
            };

        private static ReadOnlySpan<byte> GetBasisBc7Mode7PartitionPattern(int commonPattern) =>
            BasisBc7Mode7Partition3Patterns.AsSpan(commonPattern * 16, 16);

#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Bc7Color3
        {
            private Bc7Color element0, element1, element2;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<Bc7Color> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 3);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<Bc7Color> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 3);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref Bc7Color this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<Bc7Color> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(3)]
        private struct Bc7Color3
        {
            private Bc7Color element0;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public Span<Bc7Color> AsSpan() => this;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly ReadOnlySpan<Bc7Color> AsReadOnlySpan() => this;
        }
#endif

#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Bc7Byte16
        {
            private byte element0, element1, element2, element3, element4, element5, element6, element7;
            private byte element8, element9, element10, element11, element12, element13, element14, element15;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 16);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<byte> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 16);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref byte this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(16)]
        private struct Bc7Byte16
        {
            private byte element0;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public Span<byte> AsSpan() => this;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly ReadOnlySpan<byte> AsReadOnlySpan() => this;
        }
#endif

#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Bc7Byte6
        {
            private byte element0, element1, element2, element3, element4, element5;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 6);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<byte> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 6);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref byte this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(6)]
        private struct Bc7Byte6
        {
            private byte element0;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public Span<byte> AsSpan() => this;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly ReadOnlySpan<byte> AsReadOnlySpan() => this;
        }
#endif

        private struct Bc7Result
        {
            public int Mode;
            public int Partition;
            public Bc7Byte16 Selectors;
            public Bc7Byte16 AlphaSelectors;
            public Bc7Color3 Low;
            public Bc7Color3 High;
            public Bc7Byte6 PBits;
            public int IndexSelector;
            public int Rotation;
            public Bc7Byte16 PartitionPattern;
        }

        private struct Bc7Color
        {
            public Bc7Color(int red, int green, int blue, int alpha)
            {
                Red = checked((byte)red);
                Green = checked((byte)green);
                Blue = checked((byte)blue);
                Alpha = checked((byte)alpha);
            }

            public byte Red;
            public byte Green;
            public byte Blue;
            public byte Alpha;

            public byte this[int index]
            {
                readonly get => index switch
                {
                    0 => Red,
                    1 => Green,
                    2 => Blue,
                    _ => Alpha
                };
                set
                {
                    if (index == 0)
                    {
                        Red = value;
                    }
                    else if (index == 1)
                    {
                        Green = value;
                    }
                    else if (index == 2)
                    {
                        Blue = value;
                    }
                    else
                    {
                        Alpha = value;
                    }
                }
            }
        }

        private readonly record struct Bc7EndpointMatch(ushort Error, byte Low, byte High);

        private static ReadOnlySpan<byte> BasisBc7FiveToFourSelectors =>
            [0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 6, 7, 8, 9, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14, 15, 15];
        private static ReadOnlySpan<byte> BasisBc7TwoToFourSelectors => [0, 5, 10, 15];
        private static ReadOnlySpan<byte> BasisBc7ThreeToFourSelectors => [0, 2, 4, 6, 9, 11, 13, 15];

        private static ReadOnlySpan<byte> BasisBc7Partition2Mode0Pattern =>
            [0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1];

        private static ReadOnlySpan<byte> BasisBc7CommonPartition2Ids =>
            [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 29, 32, 33, 52];
        private static ReadOnlySpan<byte> BasisBc7CommonPartition2Invert =>
            [0, 0, 1, 0, 1, 0, 1, 1, 0, 1, 0, 1, 1, 1, 0, 1, 1, 1, 0, 0, 0, 1, 1, 0, 1, 0, 1, 1, 1, 1];
        private static ReadOnlySpan<byte> BasisBc7CommonPartition3Ids => [4, 8, 9, 10, 11, 12, 13, 20, 35, 36, 57];
        private static ReadOnlySpan<byte> BasisBc7CommonPartition3Permutations => [0, 5, 5, 2, 2, 0, 4, 1, 1, 5, 0];
        private static ReadOnlySpan<byte> BasisBc7Mode7Partition3Ids => [10, 11, 0, 2, 8, 13, 1, 33, 40, 20, 21, 58, 3, 32, 59, 34, 20, 14, 31];
        private static ReadOnlySpan<byte> BasisBc7Mode7PartitionConversion => [4, 4, 3, 4, 5, 4, 2, 2, 3, 4, 0, 3, 0, 2, 1, 3, 1, 4, 3];

        private static ReadOnlySpan<byte> BasisBc7SubsetCounts => [3, 2, 3, 2, 1, 1, 1, 2];
        private static ReadOnlySpan<byte> BasisBc7PartitionBits => [4, 6, 6, 6, 0, 0, 0, 6];
        private static ReadOnlySpan<byte> BasisBc7ColorIndexBits => [3, 3, 2, 2, 2, 2, 4, 2];
        private static ReadOnlySpan<byte> BasisBc7AlphaIndexBits => [0, 0, 0, 0, 3, 2, 4, 2];
        private static ReadOnlySpan<byte> BasisBc7ModeHasPBits => [1, 1, 0, 1, 0, 0, 1, 1];
        private static ReadOnlySpan<byte> BasisBc7ModeHasSharedPBits => [0, 1, 0, 0, 0, 0, 0, 0];
        private static ReadOnlySpan<byte> BasisBc7ColorPrecision => [4, 6, 5, 7, 5, 7, 7, 5];
        private static ReadOnlySpan<byte> BasisBc7AlphaPrecision => [0, 0, 0, 0, 6, 8, 7, 5];

        private static ReadOnlySpan<byte> BasisBc7SecondSubsetAnchor =>
            [15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2, 15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15];
        private static ReadOnlySpan<byte> BasisBc7ThirdSubsetAnchor1 =>
            [3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15, 8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3];
        private static ReadOnlySpan<byte> BasisBc7ThirdSubsetAnchor2 =>
            [15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8, 15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8];

        private static readonly byte[] BasisBc7Mode7Partition3Patterns =
        [
            0,0,0,0,1,1,1,1,2,2,2,2,2,2,2,2,
            0,0,1,2,0,0,1,2,0,0,1,2,0,0,1,2,
            0,0,1,1,0,0,1,1,0,2,2,1,2,2,2,2,
            0,0,0,0,2,0,0,1,2,2,1,1,2,2,1,1,
            0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,
            0,1,2,2,0,1,2,2,0,1,2,2,0,1,2,2,
            0,0,0,1,0,0,1,1,2,2,1,1,2,2,2,1,
            0,2,2,2,0,0,2,2,0,0,1,2,0,0,1,1,
            0,0,1,1,1,1,2,2,2,2,0,0,0,0,1,1,
            0,1,1,1,0,1,1,1,0,2,2,2,0,2,2,2,
            0,0,0,1,0,0,0,1,2,2,2,1,2,2,2,1,
            0,0,2,2,1,1,2,2,1,1,2,2,0,0,2,2,
            0,2,2,2,0,0,2,2,0,0,1,1,0,1,1,1,
            0,0,0,0,0,0,0,2,1,1,2,2,1,2,2,2,
            0,0,0,0,0,0,0,0,0,0,0,0,2,1,1,2,
            0,0,1,1,0,0,1,2,0,0,2,2,0,2,2,2,
            0,1,1,1,0,1,1,1,0,2,2,2,0,2,2,2,
            0,0,1,1,0,1,1,2,1,1,2,2,1,2,2,2,
            0,0,0,0,2,0,0,0,2,2,1,1,2,2,2,1
        ];
    }
}
