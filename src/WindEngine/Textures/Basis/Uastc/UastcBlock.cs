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
using WindEngine.Textures.Pixels;
using static WindEngine.Textures.Basis.Shared.AstcBlockPacker;

namespace WindEngine.Textures.Basis.Uastc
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

        private static Rgba8 Interpolate(Rgba8 low, Rgba8 high, uint weight)
        {
            return new Rgba8(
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

#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct UastcEndpointValueBlock
        {
            private byte element0, element1, element2, element3, element4, element5, element6, element7;
            private byte element8, element9, element10, element11, element12, element13, element14, element15;
            private byte element16, element17;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, UastcEndpointValueCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<byte> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), UastcEndpointValueCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref byte this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(UastcEndpointValueCount)]
        private struct UastcEndpointValueBlock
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
        private struct UastcWeightValueBlock
        {
            private byte element0, element1, element2, element3, element4, element5, element6, element7;
            private byte element8, element9, element10, element11, element12, element13, element14, element15;
            private byte element16, element17, element18, element19, element20, element21, element22, element23;
            private byte element24, element25, element26, element27, element28, element29, element30, element31;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, UastcWeightValueCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<byte> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), UastcWeightValueCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref byte this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(UastcWeightValueCount)]
        private struct UastcWeightValueBlock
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
        private struct TritQuintValueBlock
        {
            private uint element0, element1, element2, element3, element4, element5, element6, element7;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<uint> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, TritQuintValueCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<uint> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), TritQuintValueCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref uint this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<uint> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(TritQuintValueCount)]
        private struct TritQuintValueBlock
        {
            private uint element0;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public Span<uint> AsSpan() => this;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly ReadOnlySpan<uint> AsReadOnlySpan() => this;
        }
#endif

#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct UastcEndpointColorBlock
        {
            private Rgba8 element0, element1, element2, element3, element4, element5;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<Rgba8> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, EndpointColorCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<Rgba8> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), EndpointColorCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref Rgba8 this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<Rgba8> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(EndpointColorCount)]
        private struct UastcEndpointColorBlock
        {
            private Rgba8 element0;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public Span<Rgba8> AsSpan() => this;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly ReadOnlySpan<Rgba8> AsReadOnlySpan() => this;
        }
#endif

#if NETSTANDARD2_1
        [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RgbaComponentBlock
        {
            private byte element0, element1, element2, element3;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, RgbaComponentCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<byte> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), RgbaComponentCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref byte this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<byte> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(RgbaComponentCount)]
        private struct RgbaComponentBlock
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
        private struct UastcBlockColorBlock
        {
            private Rgba8 element0, element1, element2, element3, element4, element5, element6, element7;
            private Rgba8 element8, element9, element10, element11, element12, element13, element14, element15;
            private Rgba8 element16, element17, element18, element19, element20, element21, element22, element23;
            private Rgba8 element24, element25, element26, element27, element28, element29, element30, element31;
            private Rgba8 element32, element33, element34, element35, element36, element37, element38, element39;
            private Rgba8 element40, element41, element42, element43, element44, element45, element46, element47;
            private Rgba8 element48, element49, element50, element51, element52, element53, element54, element55;
            private Rgba8 element56, element57, element58, element59, element60, element61, element62, element63;
            private Rgba8 element64, element65, element66, element67, element68, element69, element70, element71;
            private Rgba8 element72, element73, element74, element75, element76, element77, element78, element79;
            private Rgba8 element80, element81, element82, element83, element84, element85, element86, element87;
            private Rgba8 element88, element89, element90, element91, element92, element93, element94, element95;

            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<Rgba8> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, BlockColorCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly global::System.ReadOnlySpan<Rgba8> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), BlockColorCount);
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public ref Rgba8 this[int index] => ref AsSpan()[index];
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public global::System.Span<Rgba8> this[global::System.Range range] => AsSpan()[range];
        }
#else
        [InlineArray(BlockColorCount)]
        private struct UastcBlockColorBlock
        {
            private Rgba8 element0;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public Span<Rgba8> AsSpan() => this;
            [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
            public readonly ReadOnlySpan<Rgba8> AsReadOnlySpan() => this;
        }
#endif

        private const int ReservedModeIndex = 19;
        private const int SolidColorMode = 8;
        private const int PatternTexelCount = 16;
        private const int PatternAnchorStride = 3;
        private const int Pattern2Count = 30;
        private const int Pattern3Count = 11;
        private const int Mode7Partition2Count = 19;

        internal static void DecodeRgba(ReadOnlySpan<byte> source, int width, int height, Span<byte> destination)
        {
            Span<Rgba8> decoded = stackalloc Rgba8[16];
            int offset = 0;
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4)
                {
                    DecodeBlock(source.Slice(offset, BytesPerBlock), decoded);
                    offset += BytesPerBlock;
                    PixelBlock.Store(decoded, 4, x, y, width, height, destination);
                }
        }

        private static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8> destination)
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
                var color = new Rgba8(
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
            Span<byte> endpoints = endpointsStorage.AsSpan();
            Span<byte> weights = weightsStorage.AsSpan();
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
            Span<uint> tqValues = tqValuesStorage.AsSpan();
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
                var isAnchor = i == BclCompat.ReadAt(anchors,0) || i == BclCompat.ReadAt(anchors,1) || i == BclCompat.ReadAt(anchors,2);
                weights[i] = checked((byte)ReadBits(source, ref bitOffset, isAnchor ? weightBits - 1 : weightBits));
            }
        }

        private static void UnpackPixels(
            int mode,
            int commonPattern,
            int colorComponentSelector,
            ReadOnlySpan<byte> endpointIndices,
            ReadOnlySpan<byte> weights,
            Span<Rgba8> destination)
        {
            var totalSubsets = GetSubsetCount(mode);
            var totalComponents = Math.Min(4, GetEndpointComponentCount(mode));
            var endpointRange = GetAstcEndpointQuantizationRange(mode);
            var totalPlanes = GetPlaneCount(mode);
            var weightBits = GetWeightBitCount(mode);
            var weightLevels = 1 << weightBits;

            var endpointColorsStorage = new UastcEndpointColorBlock();
            Span<Rgba8> endpointColors = endpointColorsStorage.AsSpan();
            for (var subset = 0; subset < totalSubsets; subset++)
            {
                if (totalComponents == 2)
                {
                    var lowLuma = EndpointUnquantizationTable[endpointRange, BclCompat.ReadAt(endpointIndices,(subset * totalComponents * 2) + 0)];
                    var highLuma = EndpointUnquantizationTable[endpointRange, BclCompat.ReadAt(endpointIndices,(subset * totalComponents * 2) + 1)];
                    var lowAlpha = EndpointUnquantizationTable[endpointRange, BclCompat.ReadAt(endpointIndices,(subset * totalComponents * 2) + 2)];
                    var highAlpha = EndpointUnquantizationTable[endpointRange, BclCompat.ReadAt(endpointIndices,(subset * totalComponents * 2) + 3)];
                    endpointColors[(subset * 2) + 0] = new Rgba8(lowLuma, lowLuma, lowLuma, lowAlpha);
                    endpointColors[(subset * 2) + 1] = new Rgba8(highLuma, highLuma, highLuma, highAlpha);
                }
                else
                {
                    var lowStorage = new RgbaComponentBlock();
                    var highStorage = new RgbaComponentBlock();
                    Span<byte> low = lowStorage.AsSpan();
                    Span<byte> high = highStorage.AsSpan();
                    low.Fill(255);
                    high.Fill(255);
                    for (var component = 0; component < totalComponents; component++)
                    {
                        low[component] = EndpointUnquantizationTable[endpointRange, BclCompat.ReadAt(endpointIndices,(subset * totalComponents * 2) + (component * 2) + 0)];
                        high[component] = EndpointUnquantizationTable[endpointRange, BclCompat.ReadAt(endpointIndices,(subset * totalComponents * 2) + (component * 2) + 1)];
                    }

                    endpointColors[(subset * 2) + 0] = new Rgba8(low[0], low[1], low[2], low[3]);
                    endpointColors[(subset * 2) + 1] = new Rgba8(high[0], high[1], high[2], high[3]);
                }
            }

            var blockColorsStorage = new UastcBlockColorBlock();
            Span<Rgba8> blockColors = blockColorsStorage.AsSpan();
            for (var subset = 0; subset < totalSubsets; subset++)
            {
                var low = endpointColors[(subset * 2) + 0];
                var high = endpointColors[(subset * 2) + 1];
                for (var weight = 0; weight < weightLevels; weight++)
                {
                    blockColors[(subset * 32) + weight] = new Rgba8(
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
                    var subset = totalSubsets == 1 ? 0 : BclCompat.ReadAt(partitionPattern,i);
                    destination[i] = blockColors[(subset * 32) + BclCompat.ReadAt(weights,i)];
                }

                return;
            }

            for (var i = 0; i < PatternTexelCount; i++)
            {
                var weight0 = BclCompat.ReadAt(weights,i * 2);
                var weight1 = BclCompat.ReadAt(weights,(i * 2) + 1);
                var color0 = blockColors[weight0];
                var color1 = blockColors[weight1];
                destination[i] = colorComponentSelector switch
                {
                    0 => new Rgba8(color1.Red, color0.Green, color0.Blue, color0.Alpha),
                    1 => new Rgba8(color0.Red, color1.Green, color0.Blue, color0.Alpha),
                    2 => new Rgba8(color0.Red, color0.Green, color1.Blue, color0.Alpha),
                    3 => new Rgba8(color0.Red, color0.Green, color0.Blue, color1.Alpha),
                    _ => throw new InvalidDataException("UASTC LDR 4x4 block has an invalid dual-plane component selector.")
                };
            }
        }

        private static bool TryDecodeModeIndex(ReadOnlySpan<byte> source, out int mode, out int bitOffset)
        {
            var encodedPrefix = BclCompat.ReadAt(source,0) & 0x7f;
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

        private static void FillErrorColor(Span<Rgba8> destination) =>
            destination[..PatternTexelCount].Fill(new Rgba8(255, 0, 255, 255));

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
                var bit = (BclCompat.ReadAt(source,absoluteBit >> 3) >> (absoluteBit & 7)) & 1;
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

        private static uint GetWeight(int weightBits, int index) =>
            weightBits switch
            {
                1 => BclCompat.ReadAt(Bc7Weights1,index),
                2 => BclCompat.ReadAt(Bc7Weights2,index),
                3 => BclCompat.ReadAt(Bc7Weights3,index),
                4 => BclCompat.ReadAt(AstcWeights4,index),
                5 => BclCompat.ReadAt(AstcWeights5,index),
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

        private readonly record struct UastcModeIndexEncoding(int ModeValue, int BitLength, int ModeIndex);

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
