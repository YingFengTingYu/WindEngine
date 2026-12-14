// BC3 transcoding is a modified C# port of Basis Universal.
//
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using WindEngine.Textures.Pixels;
using static WindEngine.Textures.Basis.Shared.AstcBlockPacker;

namespace WindEngine.Textures.Basis.Uastc
{
    internal static partial class UastcBlock
    {
        private static readonly Bc1Match[] BasisBc1Match5Equals1 =
            CreateBasisBc1SingleColorTable(5);
        private static readonly Bc1Match[] BasisBc1Match6Equals1 =
            CreateBasisBc1SingleColorTable(6);

        private static partial void TranscodeBlockToBc3(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            if (!TryUnpackBasisBlock(source, out BasisUastcBlock block))
            {
                throw new InvalidDataException("Invalid UASTC block.");
            }

            if (block.Mode == SolidColorMode)
            {
                WriteBasisBc4Solid(destination[..8], block.SolidColor.Alpha);
                EncodeBasisBc1Solid(destination.Slice(8, 8), block.SolidColor);
                return;
            }

            Rgba8Block pixelsStorage = new();
            Span<Rgba8> pixels = pixelsStorage.AsSpan();
            DecodeBasisPixels(source, pixels);
            EncodeBasisBc4(pixels, destination[..8]);

            if (block.Bc1Hint0)
            {
                TranscodeBasisBc1Hint0(block, destination.Slice(8, 8));
            }
            else if (block.Bc1Hint1)
            {
                Span<byte> selectors = stackalloc byte[16];
                GetBasisBc1HintSelectors(block, selectors);
                EncodeBasisBc1(pixels, destination.Slice(8, 8), selectors);
            }
            else
            {
                EncodeBasisBc1(pixels, destination.Slice(8, 8), default);
            }
        }

        private static void WriteBasisBc4Solid(Span<byte> destination, byte alpha)
        {
            destination.Clear();
            destination[0] = alpha;
            destination[1] = alpha;
        }

        private static void EncodeBasisBc4(ReadOnlySpan<Rgba8> pixels, Span<byte> destination)
        {
            int minimum = byte.MaxValue;
            int maximum = byte.MinValue;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                minimum = Math.Min(minimum, BclCompat.ReadAt(pixels,i).Alpha);
                maximum = Math.Max(maximum, BclCompat.ReadAt(pixels,i).Alpha);
            }

            destination[0] = checked((byte)maximum);
            destination[1] = checked((byte)minimum);
            destination[2..8].Clear();
            if (maximum == minimum)
            {
                return;
            }

            int delta = maximum - minimum;
            Span<int> thresholds = stackalloc int[7]
            {
                delta * 13,
                delta * 11,
                delta * 9,
                delta * 7,
                delta * 5,
                delta * 3,
                delta
            };
            ReadOnlySpan<byte> translation = [1, 7, 6, 5, 4, 3, 2, 0];
            int bias = 4 - minimum * 14;
            ulong packedSelectors = 0;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                int value = BclCompat.ReadAt(pixels,i).Alpha * 14 + bias;
                int tableIndex = 0;
                for (int threshold = 0; threshold < thresholds.Length; threshold++)
                {
                    tableIndex += value >= thresholds[threshold] ? 1 : 0;
                }

                packedSelectors |= (ulong)BclCompat.ReadAt(translation,tableIndex) << (i * 3);
            }

            for (int i = 0; i < 6; i++)
            {
                destination[i + 2] = checked((byte)((packedSelectors >> (i * 8)) & byte.MaxValue));
            }
        }

        private static void TranscodeBasisBc1Hint0(in BasisUastcBlock block, Span<byte> destination)
        {
            int endpointRange = GetAstcEndpointQuantizationRange(block.Mode);
            int componentCount = GetEndpointComponentCount(block.Mode);
            ushort low;
            ushort high;
            if (componentCount == 2)
            {
                int lowLuminance = EndpointUnquantizationTable[endpointRange, block.Endpoints[0]];
                int highLuminance = EndpointUnquantizationTable[endpointRange, block.Endpoints[1]];
                low = PackBasisRgb565(lowLuminance, lowLuminance, lowLuminance);
                high = PackBasisRgb565(highLuminance, highLuminance, highLuminance);
            }
            else
            {
                low = PackBasisRgb565(
                    EndpointUnquantizationTable[endpointRange, block.Endpoints[0]],
                    EndpointUnquantizationTable[endpointRange, block.Endpoints[2]],
                    EndpointUnquantizationTable[endpointRange, block.Endpoints[4]]);
                high = PackBasisRgb565(
                    EndpointUnquantizationTable[endpointRange, block.Endpoints[1]],
                    EndpointUnquantizationTable[endpointRange, block.Endpoints[3]],
                    EndpointUnquantizationTable[endpointRange, block.Endpoints[5]]);
            }

            if (low == high)
            {
                byte mask = 0;
                if (high > 0)
                {
                    high--;
                }
                else
                {
                    low = 1;
                    mask = 0x55;
                }

                WriteBasisBc1(destination, low, high, mask, mask, mask, mask);
                return;
            }

            bool invert = low < high;
            if (invert)
            {
                (low, high) = (high, low);
            }

            ReadOnlySpan<byte> translation = GetBasisBc1WeightTranslation(GetWeightBitCount(block.Mode));
            int planeShift = block.Planes - 1;
            uint selectors = 0;
            for (int i = 15; i >= 0; i--)
            {
                int selector = BclCompat.ReadAt(translation,block.Weights[i << planeShift]);
                if (invert)
                {
                    selector ^= 1;
                }

                selectors = selectors << 2 | checked((uint)selector);
            }

            WriteBasisBc1(destination, low, high, selectors);
        }

        private static void GetBasisBc1HintSelectors(in BasisUastcBlock block, Span<byte> selectors)
        {
            ReadOnlySpan<byte> translation = GetBasisBc1WeightTranslation(GetWeightBitCount(block.Mode));
            int planeShift = block.Planes - 1;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                int rawSelector = BclCompat.ReadAt(translation,block.Weights[i << planeShift]);
                selectors[i] = BclCompat.ReadAt(BasisBc1PackedToLinearSelector,rawSelector);
            }
        }

        private static void EncodeBasisBc1Solid(Span<byte> destination, Rgba8 color)
        {
            Bc1Match red = BasisBc1Match5Equals1[color.Red];
            Bc1Match green = BasisBc1Match6Equals1[color.Green];
            Bc1Match blue = BasisBc1Match5Equals1[color.Blue];
            ushort maximum = checked((ushort)((red.High << 11) | (green.High << 5) | blue.High));
            ushort minimum = checked((ushort)((red.Low << 11) | (green.Low << 5) | blue.Low));
            byte mask = 0xaa;
            if (minimum == maximum)
            {
                mask = 0;
                if (minimum > 0)
                {
                    minimum--;
                }
                else
                {
                    maximum = 1;
                    mask = 0x55;
                }
            }

            if (maximum < minimum)
            {
                (maximum, minimum) = (minimum, maximum);
                mask ^= 0x55;
            }

            WriteBasisBc1(destination, maximum, minimum, mask, mask, mask, mask);
        }

        private static void EncodeBasisBc1(
            ReadOnlySpan<Rgba8> pixels,
            Span<byte> destination,
            ReadOnlySpan<byte> initialSelectors)
        {
            Span<byte> selectors = stackalloc byte[16];
            int averageRed = -1;
            int averageGreen = 0;
            int averageBlue = 0;
            int lowRed = 0;
            int lowGreen = 0;
            int lowBlue = 0;
            int highRed = 0;
            int highGreen = 0;
            int highBlue = 0;

            if (!initialSelectors.IsEmpty)
            {
                initialSelectors[..BasisBlockPixelCount].CopyTo(selectors);
            }
            else
            {
                Rgba8 first = BclCompat.ReadAt(pixels,0);
                int equalCount = 1;
                while (equalCount < BasisBlockPixelCount &&
                    BclCompat.ReadAt(pixels,equalCount).Red == first.Red &&
                    BclCompat.ReadAt(pixels,equalCount).Green == first.Green &&
                    BclCompat.ReadAt(pixels,equalCount).Blue == first.Blue)
                {
                    equalCount++;
                }

                if (equalCount == BasisBlockPixelCount)
                {
                    EncodeBasisBc1Solid(destination, first);
                    return;
                }

                int totalRed = first.Red;
                int totalGreen = first.Green;
                int totalBlue = first.Blue;
                int minimumRed = first.Red;
                int minimumGreen = first.Green;
                int minimumBlue = first.Blue;
                int maximumRed = first.Red;
                int maximumGreen = first.Green;
                int maximumBlue = first.Blue;
                for (int i = 1; i < BasisBlockPixelCount; i++)
                {
                    Rgba8 color = BclCompat.ReadAt(pixels,i);
                    totalRed += color.Red;
                    totalGreen += color.Green;
                    totalBlue += color.Blue;
                    minimumRed = Math.Min(minimumRed, color.Red);
                    minimumGreen = Math.Min(minimumGreen, color.Green);
                    minimumBlue = Math.Min(minimumBlue, color.Blue);
                    maximumRed = Math.Max(maximumRed, color.Red);
                    maximumGreen = Math.Max(maximumGreen, color.Green);
                    maximumBlue = Math.Max(maximumBlue, color.Blue);
                }

                averageRed = (totalRed + 8) >> 4;
                averageGreen = (totalGreen + 8) >> 4;
                averageBlue = (totalBlue + 8) >> 4;
                Span<int> integerCovariance = stackalloc int[6];
                integerCovariance.Clear();
                for (int i = 0; i < BasisBlockPixelCount; i++)
                {
                    int red = BclCompat.ReadAt(pixels,i).Red - averageRed;
                    int green = BclCompat.ReadAt(pixels,i).Green - averageGreen;
                    int blue = BclCompat.ReadAt(pixels,i).Blue - averageBlue;
                    integerCovariance[0] += red * red;
                    integerCovariance[1] += red * green;
                    integerCovariance[2] += red * blue;
                    integerCovariance[3] += green * green;
                    integerCovariance[4] += green * blue;
                    integerCovariance[5] += blue * blue;
                }

                Span<float> covariance = stackalloc float[6];
                for (int i = 0; i < covariance.Length; i++)
                {
                    covariance[i] = integerCovariance[i] / 255.0f;
                }

                float axisRed = maximumRed - minimumRed;
                float axisGreen = maximumGreen - minimumGreen;
                float axisBlue = maximumBlue - minimumBlue;
                for (int iteration = 0; iteration < 4; iteration++)
                {
                    float red = axisRed * covariance[0] + axisGreen * covariance[1] + axisBlue * covariance[2];
                    float green = axisRed * covariance[1] + axisGreen * covariance[3] + axisBlue * covariance[4];
                    float blue = axisRed * covariance[2] + axisGreen * covariance[4] + axisBlue * covariance[5];
                    axisRed = red;
                    axisGreen = green;
                    axisBlue = blue;
                }

                float maximumAxis = Math.Max(Math.Abs(axisRed), Math.Max(Math.Abs(axisGreen), Math.Abs(axisBlue)));
                int scaledAxisRed = 306;
                int scaledAxisGreen = 601;
                int scaledAxisBlue = 117;
                if (maximumAxis >= 2.0f)
                {
                    float scale = 1024.0f / maximumAxis;
                    scaledAxisRed = checked((int)(axisRed * scale));
                    scaledAxisGreen = checked((int)(axisGreen * scale));
                    scaledAxisBlue = checked((int)(axisBlue * scale));
                }

                int lowDot = int.MaxValue;
                int highDot = int.MinValue;
                int lowIndex = 0;
                int highIndex = 0;
                for (int i = 0; i < BasisBlockPixelCount; i++)
                {
                    Rgba8 color = BclCompat.ReadAt(pixels,i);
                    int dot = color.Red * scaledAxisRed + color.Green * scaledAxisGreen + color.Blue * scaledAxisBlue;
                    if (dot < lowDot)
                    {
                        lowDot = dot;
                        lowIndex = i;
                    }

                    if (dot > highDot)
                    {
                        highDot = dot;
                        highIndex = i;
                    }
                }

                lowRed = QuantizeBasis5(BclCompat.ReadAt(pixels,lowIndex).Red);
                lowGreen = QuantizeBasis6(BclCompat.ReadAt(pixels,lowIndex).Green);
                lowBlue = QuantizeBasis5(BclCompat.ReadAt(pixels,lowIndex).Blue);
                highRed = QuantizeBasis5(BclCompat.ReadAt(pixels,highIndex).Red);
                highGreen = QuantizeBasis6(BclCompat.ReadAt(pixels,highIndex).Green);
                highBlue = QuantizeBasis5(BclCompat.ReadAt(pixels,highIndex).Blue);
                FindBasisBc1Selectors(pixels, lowRed, lowGreen, lowBlue, highRed, highGreen, highBlue, selectors);
            }

            if (!ComputeBasisBc1LeastSquares(pixels, selectors, out RgbFloat low, out RgbFloat high))
            {
                if (averageRed < 0)
                {
                    int red = 0;
                    int green = 0;
                    int blue = 0;
                    for (int i = 0; i < BasisBlockPixelCount; i++)
                    {
                        red += BclCompat.ReadAt(pixels,i).Red;
                        green += BclCompat.ReadAt(pixels,i).Green;
                        blue += BclCompat.ReadAt(pixels,i).Blue;
                    }

                    averageRed = (red + 8) >> 4;
                    averageGreen = (green + 8) >> 4;
                    averageBlue = (blue + 8) >> 4;
                }

                lowRed = BasisBc1Match5Equals1[averageRed].High;
                lowGreen = BasisBc1Match6Equals1[averageGreen].High;
                lowBlue = BasisBc1Match5Equals1[averageBlue].High;
                highRed = BasisBc1Match5Equals1[averageRed].Low;
                highGreen = BasisBc1Match6Equals1[averageGreen].Low;
                highBlue = BasisBc1Match5Equals1[averageBlue].Low;
            }
            else
            {
                lowRed = Math.Clamp(checked((int)(low.Red * (31.0f / 255.0f) + 0.5f)), 0, 31);
                lowGreen = Math.Clamp(checked((int)(low.Green * (63.0f / 255.0f) + 0.5f)), 0, 63);
                lowBlue = Math.Clamp(checked((int)(low.Blue * (31.0f / 255.0f) + 0.5f)), 0, 31);
                highRed = Math.Clamp(checked((int)(high.Red * (31.0f / 255.0f) + 0.5f)), 0, 31);
                highGreen = Math.Clamp(checked((int)(high.Green * (63.0f / 255.0f) + 0.5f)), 0, 63);
                highBlue = Math.Clamp(checked((int)(high.Blue * (31.0f / 255.0f) + 0.5f)), 0, 31);
            }

            FindBasisBc1Selectors(pixels, lowRed, lowGreen, lowBlue, highRed, highGreen, highBlue, selectors);
            ushort low565 = checked((ushort)((lowRed << 11) | (lowGreen << 5) | lowBlue));
            ushort high565 = checked((ushort)((highRed << 11) | (highGreen << 5) | highBlue));
            if (low565 == high565)
            {
                byte mask = 0;
                if (high565 > 0)
                {
                    high565--;
                }
                else
                {
                    low565 = 1;
                    mask = 0x55;
                }

                WriteBasisBc1(destination, low565, high565, mask, mask, mask, mask);
                return;
            }

            byte invertMask = 0;
            if (low565 < high565)
            {
                (low565, high565) = (high565, low565);
                invertMask = 0x55;
            }

            uint packedSelectors = 0;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                packedSelectors |= checked((uint)BclCompat.ReadAt(BasisBc1LinearToPackedSelector,selectors[i]) << (i * 2));
            }

            BinaryPrimitives.WriteUInt16LittleEndian(destination, low565);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], high565);
            for (int i = 0; i < 4; i++)
            {
                destination[i + 4] = checked((byte)((packedSelectors >> (i * 8)) & byte.MaxValue));
                destination[i + 4] ^= invertMask;
            }
        }

        private static void FindBasisBc1Selectors(
            ReadOnlySpan<Rgba8> pixels,
            int lowRed,
            int lowGreen,
            int lowBlue,
            int highRed,
            int highGreen,
            int highBlue,
            Span<byte> selectors)
        {
            Span<int> red = stackalloc int[4];
            Span<int> green = stackalloc int[4];
            Span<int> blue = stackalloc int[4];
            red[0] = ExpandBasis5(lowRed);
            green[0] = ExpandBasis6(lowGreen);
            blue[0] = ExpandBasis5(lowBlue);
            red[3] = ExpandBasis5(highRed);
            green[3] = ExpandBasis6(highGreen);
            blue[3] = ExpandBasis5(highBlue);
            red[1] = (red[0] * 2 + red[3]) / 3;
            green[1] = (green[0] * 2 + green[3]) / 3;
            blue[1] = (blue[0] * 2 + blue[3]) / 3;
            red[2] = (red[3] * 2 + red[0]) / 3;
            green[2] = (green[3] * 2 + green[0]) / 3;
            blue[2] = (blue[3] * 2 + blue[0]) / 3;

            int axisRed = red[3] - red[0];
            int axisGreen = green[3] - green[0];
            int axisBlue = blue[3] - blue[0];
            Span<int> dots = stackalloc int[4];
            for (int i = 0; i < 4; i++)
            {
                dots[i] = red[i] * axisRed + green[i] * axisGreen + blue[i] * axisBlue;
            }

            int threshold0 = dots[0] + dots[1];
            int threshold1 = dots[1] + dots[2];
            int threshold2 = dots[2] + dots[3];
            axisRed *= 2;
            axisGreen *= 2;
            axisBlue *= 2;
            ReadOnlySpan<byte> selectorOrder = [3, 2, 1, 0];
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                Rgba8 color = BclCompat.ReadAt(pixels,i);
                int dot = color.Red * axisRed + color.Green * axisGreen + color.Blue * axisBlue;
                int index = (dot <= threshold0 ? 1 : 0) +
                    (dot < threshold1 ? 1 : 0) +
                    (dot < threshold2 ? 1 : 0);
                selectors[i] = BclCompat.ReadAt(selectorOrder,index);
            }
        }

        private static bool ComputeBasisBc1LeastSquares(
            ReadOnlySpan<Rgba8> colors,
            ReadOnlySpan<byte> selectors,
            out RgbFloat low,
            out RgbFloat high)
        {
            ReadOnlySpan<uint> weightValues = [0x000009u, 0x010204u, 0x040201u, 0x090000u];
            uint weightedRed = 0;
            uint weightedGreen = 0;
            uint weightedBlue = 0;
            uint totalRed = 0;
            uint totalGreen = 0;
            uint totalBlue = 0;
            uint weightAccumulator = 0;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                uint selector = BclCompat.ReadAt(selectors,i);
                totalRed += BclCompat.ReadAt(colors,i).Red;
                totalGreen += BclCompat.ReadAt(colors,i).Green;
                totalBlue += BclCompat.ReadAt(colors,i).Blue;
                weightedRed += selector * BclCompat.ReadAt(colors,i).Red;
                weightedGreen += selector * BclCompat.ReadAt(colors,i).Green;
                weightedBlue += selector * BclCompat.ReadAt(colors,i).Blue;
                weightAccumulator += BclCompat.ReadAt(weightValues,checked((int)selector));
            }

            float q00Red = weightedRed;
            float q00Green = weightedGreen;
            float q00Blue = weightedBlue;
            float q10Red = totalRed * 3.0f - q00Red;
            float q10Green = totalGreen * 3.0f - q00Green;
            float q10Blue = totalBlue * 3.0f - q00Blue;
            float z00 = (weightAccumulator >> 16) & 255;
            float z10 = (weightAccumulator >> 8) & 255;
            float z11 = weightAccumulator & 255;
            float determinant = z00 * z11 - z10 * z10;
            if (Math.Abs(determinant) < 1e-8f)
            {
                low = default;
                high = default;
                return false;
            }

            determinant = 3.0f / determinant;
            float inverse00 = z11 * determinant;
            float inverse01 = -z10 * determinant;
            float inverse10 = -z10 * determinant;
            float inverse11 = z00 * determinant;
            low = new RgbFloat(
                inverse00 * q00Red + inverse01 * q10Red,
                inverse00 * q00Green + inverse01 * q10Green,
                inverse00 * q00Blue + inverse01 * q10Blue);
            high = new RgbFloat(
                inverse10 * q00Red + inverse11 * q10Red,
                inverse10 * q00Green + inverse11 * q10Green,
                inverse10 * q00Blue + inverse11 * q10Blue);

            for (int component = 0; component < 3; component++)
            {
                float lowValue = low[component];
                float highValue = high[component];
                if (lowValue >= 0.0f && highValue <= 255.0f)
                {
                    continue;
                }

                int minimum = 255;
                int maximum = 0;
                for (int i = 0; i < BasisBlockPixelCount; i++)
                {
                    int value = GetBasisColorComponent(BclCompat.ReadAt(colors,i), component);
                    minimum = Math.Min(minimum, value);
                    maximum = Math.Max(maximum, value);
                }

                if (minimum == maximum)
                {
                    low[component] = minimum;
                    high[component] = maximum;
                }
            }

            return true;
        }

        private static int GetBasisColorComponent(Rgba8 color, int component) =>
            component switch
            {
                0 => color.Red,
                1 => color.Green,
                2 => color.Blue,
                _ => color.Alpha
            };

        private static void WriteBasisBc1(
            Span<byte> destination,
            ushort low,
            ushort high,
            byte selector0,
            byte selector1,
            byte selector2,
            byte selector3)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(destination, low);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], high);
            destination[4] = selector0;
            destination[5] = selector1;
            destination[6] = selector2;
            destination[7] = selector3;
        }

        private static void WriteBasisBc1(Span<byte> destination, ushort low, ushort high, uint selectors)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(destination, low);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], high);
            BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], selectors);
        }

        private static ushort PackBasisRgb565(int red, int green, int blue) => checked((ushort)(
            Math.Min((red * 31 + 127) / 255, 31) << 11 |
            Math.Min((green * 63 + 127) / 255, 63) << 5 |
            Math.Min((blue * 31 + 127) / 255, 31)));

        private static int QuantizeBasis5(int value)
        {
            int scaled = value * 31 + 128;
            return (scaled + (scaled >> 8)) >> 8;
        }

        private static int QuantizeBasis6(int value)
        {
            int scaled = value * 63 + 128;
            return (scaled + (scaled >> 8)) >> 8;
        }

        private static int ExpandBasis5(int value) => (value << 3) | (value >> 2);
        private static int ExpandBasis6(int value) => (value << 2) | (value >> 4);

        private static Bc1Match[] CreateBasisBc1SingleColorTable(int bits)
        {
            Bc1Match[] result = new Bc1Match[256];
            int levels = 1 << bits;
            for (int color = 0; color < result.Length; color++)
            {
                int bestError = 256;
                for (int low = 0; low < levels; low++)
                {
                    int expandedLow = bits == 5 ? ExpandBasis5(low) : ExpandBasis6(low);
                    for (int high = 0; high < levels; high++)
                    {
                        int expandedHigh = bits == 5 ? ExpandBasis5(high) : ExpandBasis6(high);
                        int error = Math.Abs((expandedHigh * 2 + expandedLow) / 3 - color);
                        error += Math.Abs(expandedHigh - expandedLow) * 3 / 100;
                        if (error < bestError)
                        {
                            bestError = error;
                            result[color] = new Bc1Match(checked((byte)high), checked((byte)low));
                        }
                    }
                }
            }

            return result;
        }

        private static ReadOnlySpan<byte> GetBasisBc1WeightTranslation(int weightBits) =>
            weightBits switch
            {
                1 => [0, 1],
                2 => [0, 2, 3, 1],
                3 => [0, 0, 2, 2, 3, 3, 1, 1],
                4 => [0, 0, 0, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3, 1, 1, 1],
                5 => [0, 0, 0, 0, 0, 0, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 1, 1, 1, 1, 1, 1],
                _ => throw new InvalidDataException("Invalid UASTC weight range for BC1.")
            };

        private static ReadOnlySpan<byte> BasisBc1PackedToLinearSelector => [0, 3, 1, 2];
        private static ReadOnlySpan<byte> BasisBc1LinearToPackedSelector => [0, 2, 3, 1];

        private readonly record struct Bc1Match(byte High, byte Low);

        private struct RgbFloat
        {
            public RgbFloat(float red, float green, float blue)
            {
                Red = red;
                Green = green;
                Blue = blue;
            }

            public float Red;
            public float Green;
            public float Blue;

            public float this[int index]
            {
                readonly get => index switch
                {
                    0 => Red,
                    1 => Green,
                    _ => Blue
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
                    else
                    {
                        Blue = value;
                    }
                }
            }
        }
    }
}
