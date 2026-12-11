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

using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace WindEngine.Assets
{
    internal static partial class UastcBlock
    {
        private const int BytesPerBlock = 16;
        private const int UastcEndpointValueCount = 18;
        private const int UastcWeightValueCount = 32;
        private const int TritQuintValueCount = 8;
        private const int EndpointColorCount = 6;
        private const int RgbaComponentCount = 4;
        private const int BlockColorCount = 96;
        private const int AstcEndpointOrderValueCount = 256;

        private static Rgba32 Interpolate(Rgba32 low, Rgba32 high, uint weight)
        {
            return new Rgba32(
                Interpolate(low.Red, high.Red, weight),
                Interpolate(low.Green, high.Green, weight),
                Interpolate(low.Blue, high.Blue, weight),
                Interpolate(low.Alpha, high.Alpha, weight));
        }

        private static byte Interpolate(byte low, byte high, uint weight)
        {
            uint l = (uint)((low << 8) | low);
            uint h = (uint)((high << 8) | high);
            uint value = ((l * (64 - weight)) + (h * weight) + 32) >> 6;
            return checked((byte)(value >> 8));
        }

        private struct Rgba32
        {
            public Rgba32(byte red, byte green, byte blue, byte alpha = byte.MaxValue)
            {
                Red = red;
                Green = green;
                Blue = blue;
                Alpha = alpha;
            }

            public byte Red;
            public byte Green;
            public byte Blue;
            public byte Alpha;
        }

        [InlineArray(UastcEndpointValueCount)]
        private struct UastcEndpointValueBlock
        {
            private byte element0;
        }

        [InlineArray(UastcWeightValueCount)]
        private struct UastcWeightValueBlock
        {
            private byte element0;
        }

        [InlineArray(TritQuintValueCount)]
        private struct TritQuintValueBlock
        {
            private uint element0;
        }

        [InlineArray(EndpointColorCount)]
        private struct UastcEndpointColorBlock
        {
            private Rgba32 element0;
        }

        [InlineArray(RgbaComponentCount)]
        private struct RgbaComponentBlock
        {
            private byte element0;
        }

        [InlineArray(BlockColorCount)]
        private struct UastcBlockColorBlock
        {
            private Rgba32 element0;
        }

        [InlineArray(AstcEndpointOrderValueCount)]
        private struct AstcEndpointOrderValueBlock
        {
            private int element0;
        }

        private const int ReservedModeIndex = 19;
        private const int SolidColorMode = 8;
        private const int TotalAstcRanges = 21;
        private const int PatternTexelCount = 16;
        private const int PatternAnchorStride = 3;
        private const int Pattern2Count = 30;
        private const int Pattern3Count = 11;
        private const int Mode7Partition2Count = 19;

        internal static void DecodeRgba(ReadOnlySpan<byte> source, int width, int height, Span<byte> destination)
        {
            Span<Rgba32> decoded = stackalloc Rgba32[16];
            int offset = 0;
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4)
                {
                    DecodeBlock(source.Slice(offset, BytesPerBlock), decoded);
                    offset += BytesPerBlock;
                    int copyWidth = Math.Min(4, width - x);
                    for (int row = 0; row < Math.Min(4, height - y); row++)
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(decoded.Slice(row * 4, copyWidth))
                            .CopyTo(destination[(((y + row) * width + x) * 4)..]);
                }
        }

        private static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba32> destination)
        {
            if (source.Length < BytesPerBlock)
            {
                throw new InvalidDataException("UASTC LDR 4x4 block payload must be 16 bytes.");
            }

            if (destination.Length < PatternTexelCount)
            {
                throw new ArgumentException("Destination span must contain at least 16 pixels.", nameof(destination));
            }

            if (!TryDecodeModeIndex(source, out var mode, out var bitOffset) || mode == ReservedModeIndex)
            {
                FillErrorColor(destination);
                return;
            }

            if (mode == SolidColorMode)
            {
                var color = new Rgba32(
                    checked((byte)ReadBits(source, ref bitOffset, 8)),
                    checked((byte)ReadBits(source, ref bitOffset, 8)),
                    checked((byte)ReadBits(source, ref bitOffset, 8)),
                    checked((byte)ReadBits(source, ref bitOffset, 8)));
                destination[..PatternTexelCount].Fill(color);
                return;
            }

            bitOffset += GetHintBitCountBeforePartitionOrEndpoints(mode);

            var subsets = 1;
            var commonPattern = 0;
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

            var totalPlanes = 1;
            var colorComponentSelector = 0;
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

            var endpointsStorage = new UastcEndpointValueBlock();
            var weightsStorage = new UastcWeightValueBlock();
            Span<byte> endpoints = endpointsStorage;
            Span<byte> weights = weightsStorage;
            UnpackEndpointAndWeightBits(source, ref bitOffset, mode, subsets, commonPattern, totalPlanes, endpoints, weights);
            UnpackPixels(mode, commonPattern, colorComponentSelector, endpoints, weights, destination);
        }

        private static void UnpackEndpointAndWeightBits(
            ReadOnlySpan<byte> source,
            ref int bitOffset,
            int mode,
            int subsets,
            int commonPattern,
            int totalPlanes,
            Span<byte> endpoints,
            Span<byte> weights)
        {
            var totalComponents = GetEndpointComponentCount(mode);
            var totalValues = checked(totalComponents * 2 * subsets);
            var endpointRange = GetAstcEndpointQuantizationRange(mode);
            var endpointBits = AstcIntegerSequenceRanges[endpointRange].Bits;
            var endpointTrits = AstcIntegerSequenceRanges[endpointRange].Trits;
            var endpointQuints = AstcIntegerSequenceRanges[endpointRange].Quints;

            var tqValuesStorage = new TritQuintValueBlock();
            Span<uint> tqValues = tqValuesStorage;
            var totalTqValues = 0;
            var bundleSize = 0;
            var multiplier = 0;
            if (endpointTrits != 0)
            {
                totalTqValues = (totalValues + 4) / 5;
                bundleSize = 5;
                multiplier = 3;
            }
            else if (endpointQuints != 0)
            {
                totalTqValues = (totalValues + 2) / 3;
                bundleSize = 3;
                multiplier = 5;
            }

            for (var i = 0; i < totalTqValues; i++)
            {
                var bitCount = endpointTrits != 0 ? 8 : 7;
                if (i == totalTqValues - 1)
                {
                    var remaining = totalValues - ((totalTqValues - 1) * bundleSize);
                    bitCount = endpointTrits != 0
                        ? remaining switch
                        {
                            1 => 2,
                            2 => 4,
                            3 => 5,
                            4 => 7,
                            _ => bitCount
                        }
                        : remaining switch
                        {
                            1 => 3,
                            2 => 5,
                            _ => bitCount
                        };
                }

                tqValues[i] = ReadBits(source, ref bitOffset, bitCount);
            }

            uint accum = 0;
            var accumRemaining = 0;
            var nextTqIndex = 0;
            for (var i = 0; i < totalValues; i++)
            {
                var value = ReadBits(source, ref bitOffset, endpointBits);
                if (totalTqValues != 0)
                {
                    if (accumRemaining == 0)
                    {
                        accum = tqValues[nextTqIndex++];
                        accumRemaining = bundleSize;
                    }

                    var extra = accum % (uint)multiplier;
                    accum /= (uint)multiplier;
                    accumRemaining--;
                    value |= extra << endpointBits;
                }

                endpoints[i] = checked((byte)value);
            }

            var weightBits = GetWeightBitCount(mode);
            if (mode == 18)
            {
                for (var i = 0; i < PatternTexelCount; i++)
                {
                    weights[i] = checked((byte)ReadBits(source, ref bitOffset, i == 0 ? weightBits - 1 : weightBits));
                }

                return;
            }

            if (totalPlanes == 2)
            {
                weights[0] = checked((byte)ReadBits(source, ref bitOffset, weightBits - 1));
                weights[1] = checked((byte)ReadBits(source, ref bitOffset, weightBits - 1));
                for (var i = 2; i < PatternTexelCount * 2; i++)
                {
                    weights[i] = checked((byte)ReadBits(source, ref bitOffset, weightBits));
                }

                return;
            }

            if (subsets == 1)
            {
                weights[0] = checked((byte)ReadBits(source, ref bitOffset, weightBits - 1));
                for (var i = 1; i < PatternTexelCount; i++)
                {
                    weights[i] = checked((byte)ReadBits(source, ref bitOffset, weightBits));
                }

                return;
            }

            var anchors = GetAnchorIndices(mode, commonPattern);
            for (var i = 0; i < PatternTexelCount; i++)
            {
                var isAnchor = i == anchors[0] || i == anchors[1] || i == anchors[2];
                weights[i] = checked((byte)ReadBits(source, ref bitOffset, isAnchor ? weightBits - 1 : weightBits));
            }
        }

        private static void UnpackPixels(
            int mode,
            int commonPattern,
            int colorComponentSelector,
            ReadOnlySpan<byte> endpointIndices,
            ReadOnlySpan<byte> weights,
            Span<Rgba32> destination)
        {
            var totalSubsets = GetSubsetCount(mode);
            var totalComponents = Math.Min(4, GetEndpointComponentCount(mode));
            var endpointRange = GetAstcEndpointQuantizationRange(mode);
            var totalPlanes = GetPlaneCount(mode);
            var weightBits = GetWeightBitCount(mode);
            var weightLevels = 1 << weightBits;

            var endpointColorsStorage = new UastcEndpointColorBlock();
            Span<Rgba32> endpointColors = endpointColorsStorage;
            for (var subset = 0; subset < totalSubsets; subset++)
            {
                if (totalComponents == 2)
                {
                    var lowLuma = EndpointUnquantizationTable[endpointRange, endpointIndices[(subset * totalComponents * 2) + 0]];
                    var highLuma = EndpointUnquantizationTable[endpointRange, endpointIndices[(subset * totalComponents * 2) + 1]];
                    var lowAlpha = EndpointUnquantizationTable[endpointRange, endpointIndices[(subset * totalComponents * 2) + 2]];
                    var highAlpha = EndpointUnquantizationTable[endpointRange, endpointIndices[(subset * totalComponents * 2) + 3]];
                    endpointColors[(subset * 2) + 0] = new Rgba32(lowLuma, lowLuma, lowLuma, lowAlpha);
                    endpointColors[(subset * 2) + 1] = new Rgba32(highLuma, highLuma, highLuma, highAlpha);
                }
                else
                {
                    var lowStorage = new RgbaComponentBlock();
                    var highStorage = new RgbaComponentBlock();
                    Span<byte> low = lowStorage;
                    Span<byte> high = highStorage;
                    low.Fill(255);
                    high.Fill(255);
                    for (var component = 0; component < totalComponents; component++)
                    {
                        low[component] = EndpointUnquantizationTable[endpointRange, endpointIndices[(subset * totalComponents * 2) + (component * 2) + 0]];
                        high[component] = EndpointUnquantizationTable[endpointRange, endpointIndices[(subset * totalComponents * 2) + (component * 2) + 1]];
                    }

                    endpointColors[(subset * 2) + 0] = new Rgba32(low[0], low[1], low[2], low[3]);
                    endpointColors[(subset * 2) + 1] = new Rgba32(high[0], high[1], high[2], high[3]);
                }
            }

            var blockColorsStorage = new UastcBlockColorBlock();
            Span<Rgba32> blockColors = blockColorsStorage;
            for (var subset = 0; subset < totalSubsets; subset++)
            {
                var low = endpointColors[(subset * 2) + 0];
                var high = endpointColors[(subset * 2) + 1];
                for (var weight = 0; weight < weightLevels; weight++)
                {
                    blockColors[(subset * 32) + weight] = new Rgba32(
                        Interpolate(low.Red, high.Red, GetWeight(weightBits, weight)),
                        Interpolate(low.Green, high.Green, GetWeight(weightBits, weight)),
                        Interpolate(low.Blue, high.Blue, GetWeight(weightBits, weight)),
                        Interpolate(low.Alpha, high.Alpha, GetWeight(weightBits, weight)));
                }
            }

            var partitionPattern = totalSubsets >= 2
                ? GetPartitionPattern(mode, commonPattern)
                : ZeroPattern;

            if (totalPlanes == 1)
            {
                for (var i = 0; i < PatternTexelCount; i++)
                {
                    var subset = totalSubsets == 1 ? 0 : partitionPattern[i];
                    destination[i] = blockColors[(subset * 32) + weights[i]];
                }

                return;
            }

            for (var i = 0; i < PatternTexelCount; i++)
            {
                var weight0 = weights[i * 2];
                var weight1 = weights[(i * 2) + 1];
                var color0 = blockColors[weight0];
                var color1 = blockColors[weight1];
                destination[i] = colorComponentSelector switch
                {
                    0 => new Rgba32(color1.Red, color0.Green, color0.Blue, color0.Alpha),
                    1 => new Rgba32(color0.Red, color1.Green, color0.Blue, color0.Alpha),
                    2 => new Rgba32(color0.Red, color0.Green, color1.Blue, color0.Alpha),
                    3 => new Rgba32(color0.Red, color0.Green, color0.Blue, color1.Alpha),
                    _ => throw new InvalidDataException("UASTC LDR 4x4 block has an invalid dual-plane component selector.")
                };
            }
        }

        private static bool TryDecodeModeIndex(ReadOnlySpan<byte> source, out int mode, out int bitOffset)
        {
            var encodedPrefix = source[0] & 0x7f;
            foreach (var encoding in ModeIndexEncodings)
            {
                var mask = (1 << encoding.BitLength) - 1;
                if ((encodedPrefix & mask) == encoding.ModeValue)
                {
                    mode = encoding.ModeIndex;
                    bitOffset = encoding.BitLength;
                    return true;
                }
            }

            mode = ReservedModeIndex;
            bitOffset = 0;
            return false;
        }

        private static void FillErrorColor(Span<Rgba32> destination) =>
            destination[..PatternTexelCount].Fill(new Rgba32(255, 0, 255, 255));

        private static int GetHintBitCountBeforePartitionOrEndpoints(int mode) =>
            (HasBc1H0(mode) ? 1 : 0)
            + (HasBc1H1(mode) ? 1 : 0)
            + (IsInterpolatedMode(mode) ? 1 : 0) // ETC1F
            + (IsInterpolatedMode(mode) ? 1 : 0) // ETC1D
            + (IsInterpolatedMode(mode) ? 3 : 0) // ETCI0
            + (IsInterpolatedMode(mode) ? 3 : 0) // ETCI1
            + (HasEtcBaseColorIndex(mode) ? 5 : 0)
            + (HasEtc2Hints(mode) ? 4 : 0) // ETC2T
            + (HasEtc2Hints(mode) ? 4 : 0); // ETC2M

        private static bool IsInterpolatedMode(int mode) => mode is >= 0 and <= 7 or >= 9 and <= 18;

        private static bool HasBc1H0(int mode) => IsInterpolatedMode(mode);

        private static bool HasBc1H1(int mode) => mode is >= 0 and <= 7 or 9 or >= 13 and <= 18;

        private static bool HasEtcBaseColorIndex(int mode) => mode is >= 0 and <= 9 or >= 13 and <= 18;

        private static bool HasEtc2Hints(int mode) => mode is >= 9 and <= 17;

        private static int GetSubsetCount(int mode) =>
            mode switch
            {
                3 => 3,
                2 or 4 or 7 or 9 or 16 => 2,
                SolidColorMode => 0,
                _ => 1
            };

        private static int GetPlaneCount(int mode) =>
            mode switch
            {
                6 or 11 or 13 or 17 => 2,
                SolidColorMode => 0,
                _ => 1
            };

        private static int GetEndpointComponentCount(int mode) =>
            mode switch
            {
                SolidColorMode => 4,
                >= 15 and <= 17 => 2,
                >= 9 and <= 14 => 4,
                _ => 3
            };

        private static int GetEndpointBitCount(int mode) =>
            mode switch
            {
                0 or 12 => 6,
                1 or 5 or 13 or 14 or 15 or 16 or 17 => 8,
                2 or 9 or 10 or 11 => 4,
                3 => 2,
                4 or 7 => 3,
                6 or 18 => 5,
                _ => throw new InvalidDataException("UASTC LDR 4x4 block has an invalid endpoint bit count.")
            };

        private static int GetWeightBitCount(int mode) =>
            mode switch
            {
                13 => 1,
                1 or 3 or 4 or 6 or 7 or 9 or 11 or 14 or 16 or 17 => 2,
                2 or 5 or 12 => 3,
                0 or 10 or 15 => 4,
                18 => 5,
                _ => throw new InvalidDataException("UASTC LDR 4x4 block has an invalid weight bit count.")
            };

        private static int GetAstcEndpointQuantizationRange(int mode)
        {
            var bits = GetEndpointBitCount(mode);
            var trits = mode is 0 or 3 or 10 or 11 or 12 ? 1 : 0;
            var quints = mode is 4 or 6 or 7 ? 1 : 0;
            for (var range = 0; range < AstcIntegerSequenceRanges.Length; range++)
            {
                var candidate = AstcIntegerSequenceRanges[range];
                if (candidate.Bits == bits && candidate.Trits == trits && candidate.Quints == quints)
                {
                    return range;
                }
            }

            throw new InvalidDataException("UASTC LDR 4x4 block maps to an unsupported ASTC endpoint quantization range.");
        }

        private static uint ReadBits(ReadOnlySpan<byte> source, ref int bitOffset, int bitCount)
        {
            if ((uint)bitCount > 32)
            {
                throw new ArgumentOutOfRangeException(nameof(bitCount));
            }

            if (bitCount == 0)
            {
                return 0;
            }

            if (bitOffset < 0 || bitOffset + bitCount > source.Length * 8)
            {
                throw new InvalidDataException("UASTC LDR 4x4 block ended before all expected bits could be read.");
            }

            uint result = 0;
            for (var i = 0; i < bitCount; i++)
            {
                var absoluteBit = bitOffset + i;
                var bit = (source[absoluteBit >> 3] >> (absoluteBit & 7)) & 1;
                result |= (uint)(bit << i);
            }

            bitOffset += bitCount;
            return result;
        }

        private static void ValidateCommonPattern(int mode, int commonPattern)
        {
            var limit = mode switch
            {
                3 => Pattern3Count,
                7 => Mode7Partition2Count,
                2 or 4 or 9 or 16 => Pattern2Count,
                _ => 1
            };

            if ((uint)commonPattern >= (uint)limit)
            {
                throw new InvalidDataException("UASTC LDR 4x4 block has an invalid common partition pattern.");
            }
        }

        private static ReadOnlySpan<byte> GetPartitionPattern(int mode, int commonPattern) =>
            mode switch
            {
                3 => UastcPartitionPatterns3Subset.AsSpan(commonPattern * PatternTexelCount, PatternTexelCount),
                7 => UastcPartitionPatternsMode7.AsSpan(commonPattern * PatternTexelCount, PatternTexelCount),
                _ => UastcPartitionPatterns2Subset.AsSpan(commonPattern * PatternTexelCount, PatternTexelCount)
            };

        private static ReadOnlySpan<byte> GetAnchorIndices(int mode, int commonPattern) =>
            mode switch
            {
                3 => UastcAnchorIndices3Subset.Slice(commonPattern * PatternAnchorStride, PatternAnchorStride),
                7 => UastcAnchorIndicesMode7.Slice(commonPattern * PatternAnchorStride, PatternAnchorStride),
                _ => UastcAnchorIndices2Subset.Slice(commonPattern * PatternAnchorStride, PatternAnchorStride)
            };

        private static int GetAstcLevelCount(int range) =>
            (1 + (2 * AstcIntegerSequenceRanges[range].Trits) + (4 * AstcIntegerSequenceRanges[range].Quints)) << AstcIntegerSequenceRanges[range].Bits;

        private static byte[,] CreateEndpointUnquantizationTable()
        {
            var result = new byte[TotalAstcRanges, 256];
            var valuesStorage = new AstcEndpointOrderValueBlock();
            Span<int> values = valuesStorage;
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
            || AstcEndpointUnquantizationCByRange[range] != 0;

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
            var c = AstcEndpointUnquantizationCByRange[range];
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

        private static uint GetWeight(int weightBits, int index) =>
            weightBits switch
            {
                1 => Bc7Weights1[index],
                2 => Bc7Weights2[index],
                3 => Bc7Weights3[index],
                4 => AstcWeights4[index],
                5 => AstcWeights5[index],
                _ => throw new InvalidDataException("UASTC LDR 4x4 block has an invalid weight bit count.")
            };

        private static readonly UastcModeIndexEncoding[] ModeIndexEncodings =
        [
            // KDF 1.4 Table 199: UASTC Mode Index encoding. Values are matched LSB-first.
            new(0x00, 2, 11),
        new(0x02, 3, 10),
        new(0x06, 3, 12),
        new(0x01, 4, 0),
        new(0x09, 4, 18),
        new(0x03, 5, 3),
        new(0x07, 5, 7),
        new(0x0b, 5, 5),
        new(0x0d, 5, 14),
        new(0x0f, 5, 9),
        new(0x13, 5, 4),
        new(0x17, 5, 8),
        new(0x1b, 5, 6),
        new(0x1d, 5, 2),
        new(0x1f, 5, 13),
        new(0x15, 6, 16),
        new(0x25, 6, 17),
        new(0x35, 6, 1),
        new(0x05, 7, 15),
        new(0x45, 7, ReservedModeIndex)
        ];

        private static readonly AstcIntegerSequenceRange[] AstcIntegerSequenceRanges =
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

        private static readonly byte[,] EndpointUnquantizationTable = CreateEndpointUnquantizationTable();

        private readonly record struct UastcModeIndexEncoding(int ModeValue, int BitLength, int ModeIndex);

        private readonly record struct AstcIntegerSequenceRange(byte Bits, byte Trits, byte Quints);

        private static ReadOnlySpan<uint> Bc7Weights1 => [0, 64];
        private static ReadOnlySpan<uint> Bc7Weights2 => [0, 21, 43, 64];
        private static ReadOnlySpan<uint> Bc7Weights3 => [0, 9, 18, 27, 37, 46, 55, 64];
        private static ReadOnlySpan<uint> AstcWeights4 => [0, 4, 8, 12, 17, 21, 25, 29, 35, 39, 43, 47, 52, 56, 60, 64];
        private static ReadOnlySpan<uint> AstcWeights5 => [0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 34, 36, 38, 40, 42, 44, 46, 48, 50, 52, 54, 56, 58, 60, 62, 64];

        private static ReadOnlySpan<byte> ZeroPattern => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        private static readonly byte[] UastcPartitionPatterns2Subset =
        [
            // KDF 1.4 Table 225: UASTC 2-subset partition table for modes 2, 4, 9, and 16.
            0,0,1,1,0,0,1,1,0,0,1,1,0,0,1,1, 0,0,0,1,0,0,0,1,0,0,0,1,0,0,0,1,
        1,0,0,0,1,0,0,0,1,0,0,0,1,0,0,0, 0,0,0,1,0,0,1,1,0,0,1,1,0,1,1,1,
        1,1,1,1,1,1,1,0,1,1,1,0,1,1,0,0, 0,0,1,1,0,1,1,1,0,1,1,1,1,1,1,1,
        1,1,1,0,1,1,0,0,1,0,0,0,0,0,0,0, 1,1,1,1,1,1,1,0,1,1,0,0,1,0,0,0,
        0,0,0,0,0,0,0,0,0,0,0,1,0,0,1,1, 1,1,0,0,1,0,0,0,0,0,0,0,0,0,0,0,
        0,0,0,0,0,0,0,1,0,1,1,1,1,1,1,1, 1,1,1,1,1,1,1,1,1,1,1,0,1,0,0,0,
        1,1,1,0,1,0,0,0,0,0,0,0,0,0,0,0, 1,1,1,1,1,1,1,1,0,0,0,0,0,0,0,0,
        0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,1, 1,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,
        1,0,0,0,1,1,1,0,1,1,1,1,1,1,1,1, 1,1,1,1,1,1,1,1,0,1,1,1,0,0,0,1,
        0,1,1,1,0,0,1,1,0,0,0,1,0,0,0,0, 0,0,1,1,0,0,0,1,0,0,0,0,0,0,0,0,
        0,0,0,0,1,0,0,0,1,1,0,0,1,1,1,0, 1,1,1,1,1,1,1,1,0,1,1,1,0,0,1,1,
        1,0,0,0,1,1,0,0,1,1,0,0,1,1,1,0, 0,0,1,1,0,0,0,1,0,0,0,1,0,0,0,0,
        1,1,1,1,0,1,1,1,0,1,1,1,0,0,1,1, 0,1,1,0,0,1,1,0,0,1,1,0,0,1,1,0,
        1,1,1,1,0,0,0,0,0,0,0,0,1,1,1,1, 1,0,1,0,1,0,1,0,1,0,1,0,1,0,1,0,
        1,1,1,1,0,0,0,0,1,1,1,1,0,0,0,0, 1,0,0,1,0,0,1,1,0,1,1,0,1,1,0,0
        ];

        private static readonly byte[] UastcPartitionPatterns3Subset =
        [
            // KDF 1.4 Table 226: UASTC 3-subset partition table for mode 3.
            0,0,0,0,0,0,0,0,1,1,2,2,1,1,2,2, 1,1,1,1,1,1,1,1,0,0,0,0,2,2,2,2,
        1,1,1,1,0,0,0,0,0,0,0,0,2,2,2,2, 1,1,1,1,2,2,2,2,0,0,0,0,0,0,0,0,
        1,1,2,0,1,1,2,0,1,1,2,0,1,1,2,0, 0,1,1,2,0,1,1,2,0,1,1,2,0,1,1,2,
        0,2,1,1,0,2,1,1,0,2,1,1,0,2,1,1, 2,0,0,0,2,0,0,0,2,1,1,1,2,1,1,1,
        2,0,1,2,2,0,1,2,2,0,1,2,2,0,1,2, 1,1,1,1,0,0,0,0,2,2,2,2,1,1,1,1,
        0,0,2,2,0,0,1,1,0,0,1,1,0,0,2,2
        ];

        private static readonly byte[] UastcPartitionPatternsMode7 =
        [
            // KDF 1.4 Table 224: UASTC 2-subset partition table for mode 7.
            0,0,0,0,1,1,1,1,0,0,0,0,0,0,0,0, 0,0,1,0,0,0,1,0,0,0,1,0,0,0,1,0,
        1,1,0,0,1,1,0,0,1,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,1,0,0,1,1,0,0,1,1,
        1,1,1,1,1,1,1,1,0,0,0,0,1,1,1,1, 0,1,0,0,0,1,0,0,0,1,0,0,0,1,0,0,
        0,0,0,1,0,0,1,1,1,1,1,1,1,1,1,1, 0,1,1,1,0,0,1,1,0,0,1,1,0,0,1,1,
        1,1,0,0,0,0,0,0,0,0,1,1,1,1,0,0, 0,1,1,1,0,1,1,1,0,0,0,0,0,0,0,0,
        0,0,0,0,0,0,0,0,1,1,1,0,1,1,1,0, 1,1,0,0,0,0,0,0,0,0,0,0,1,1,0,0,
        0,1,1,1,0,0,1,1,0,0,0,0,0,0,0,0, 0,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,
        1,1,1,1,1,1,1,1,1,1,1,1,0,1,1,0, 1,1,0,0,1,1,0,0,1,1,0,0,1,0,0,0,
        1,1,1,1,1,1,1,1,1,0,0,0,1,0,0,0, 0,0,1,1,0,1,1,0,1,1,0,0,1,0,0,0,
        1,1,1,1,0,1,1,1,0,0,0,0,0,0,0,0
        ];

        private static ReadOnlySpan<byte> UastcAnchorIndices2Subset =>
        [
            // KDF 1.4 Table 206: UASTC anchor indices for modes 2, 4, 9, and 16.
            0,2,0, 0,3,0, 1,0,0, 0,3,0, 7,0,0, 0,2,0, 3,0,0, 7,0,0,
        0,11,0, 2,0,0, 0,7,0, 11,0,0, 3,0,0, 8,0,0, 0,4,0, 12,0,0,
        1,0,0, 8,0,0, 0,1,0, 0,2,0, 0,4,0, 8,0,0, 1,0,0, 0,2,0,
        4,0,0, 0,1,0, 4,0,0, 1,0,0, 4,0,0, 1,0,0
        ];

        private static ReadOnlySpan<byte> UastcAnchorIndices3Subset =>
        [
            // KDF 1.4 Table 207: UASTC anchor indices for mode 3.
            0,8,10, 8,0,12, 4,0,12, 8,0,4, 3,0,2, 0,1,3, 0,2,1, 1,9,0, 1,2,0, 4,0,8, 0,6,2
        ];

        private static ReadOnlySpan<byte> UastcAnchorIndicesMode7 =>
        [
            // KDF 1.4 Table 208: UASTC anchor indices for mode 7.
            0,4,0, 0,2,0, 2,0,0, 0,7,0, 8,0,0, 0,1,0, 0,3,0, 0,1,0, 2,0,0, 0,1,0,
        0,8,0, 2,0,0, 0,1,0, 0,7,0, 12,0,0, 2,0,0, 9,0,0, 0,2,0, 4,0,0
        ];
    }
}