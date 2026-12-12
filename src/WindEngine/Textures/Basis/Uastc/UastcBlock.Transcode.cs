// UASTC block transcoding in this file is a modified C# port of Basis Universal.
//
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0

using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;

namespace WindEngine.Textures.Basis
{
    internal static partial class UastcBlock
    {
        private const int BasisBlockPixelCount = 16;

        // Input and output are independent, validated block slices.
        internal static void Transcode(ReadOnlySpan<byte> source, Span<byte> destination, BasisTarget target)
        {
            destination.Clear();
            switch (target)
            {
                case BasisTarget.Astc: TranscodeBlockToAstc(source, destination); break;
                case BasisTarget.Bc7: TranscodeBlockToBc7(source, destination); break;
                case BasisTarget.Etc1: TranscodeBlockToEtc(source, destination, false); break;
                case BasisTarget.Etc2: TranscodeBlockToEtc(source, destination, true); break;
                case BasisTarget.Bc3: TranscodeBlockToBc3(source, destination); break;
                case BasisTarget.Bc1: case BasisTarget.Bc4: case BasisTarget.Bc5:
                case BasisTarget.EacR11: case BasisTarget.EacRg11:
                    TranscodeChannels(source, destination, target);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        private static int Multiply8(int value, int multiplier) => (value * multiplier + 127) / 255;

        private static bool TryUnpackBasisBlock(ReadOnlySpan<byte> source, out BasisUastcBlock block)
        {
            block = default;
            if (source.Length < BytesPerBlock ||
                !TryDecodeModeIndex(source, out int mode, out int bitOffset) ||
                mode == ReservedModeIndex)
            {
                return false;
            }

            block.Mode = mode;
            block.Subsets = 1;
            block.Planes = 1;
            if (mode == SolidColorMode)
            {
                block.SolidColor = new Rgba32(
                    checked((byte)ReadBits(source, ref bitOffset, 8)),
                    checked((byte)ReadBits(source, ref bitOffset, 8)),
                    checked((byte)ReadBits(source, ref bitOffset, 8)),
                    checked((byte)ReadBits(source, ref bitOffset, 8)));
                block.Etc1Differential = ReadBits(source, ref bitOffset, 1) != 0;
                block.Etc1Intensity0 = checked((byte)ReadBits(source, ref bitOffset, 3));
                block.Etc1Selector = checked((byte)ReadBits(source, ref bitOffset, 2));
                block.Etc1Red = checked((byte)ReadBits(source, ref bitOffset, 5));
                block.Etc1Green = checked((byte)ReadBits(source, ref bitOffset, 5));
                block.Etc1Blue = checked((byte)ReadBits(source, ref bitOffset, 5));
                return true;
            }

            block.Bc1Hint0 = BasisModeHasBc1Hint0[mode] != 0 && ReadBits(source, ref bitOffset, 1) != 0;
            block.Bc1Hint1 = BasisModeHasBc1Hint1[mode] != 0 && ReadBits(source, ref bitOffset, 1) != 0;
            block.Etc1Flip = ReadBits(source, ref bitOffset, 1) != 0;
            block.Etc1Differential = ReadBits(source, ref bitOffset, 1) != 0;
            block.Etc1Intensity0 = checked((byte)ReadBits(source, ref bitOffset, 3));
            block.Etc1Intensity1 = checked((byte)ReadBits(source, ref bitOffset, 3));
            if (BasisModeHasEtc1Bias[mode] != 0)
            {
                block.Etc1Bias = checked((byte)ReadBits(source, ref bitOffset, 5));
            }

            if (BasisModeHasAlpha[mode] != 0)
            {
                block.Etc2Hints = checked((byte)ReadBits(source, ref bitOffset, 8));
            }

            switch (mode)
            {
            case 2:
            case 4:
            case 7:
            case 9:
            case 16:
                block.CommonPattern = checked((int)ReadBits(source, ref bitOffset, 5));
                block.Subsets = 2;
                break;
            case 3:
                block.CommonPattern = checked((int)ReadBits(source, ref bitOffset, 4));
                block.Subsets = 3;
                break;
            }

            ValidateCommonPattern(mode, block.CommonPattern);
            switch (mode)
            {
            case 6:
            case 11:
            case 13:
                block.ColorComponentSelector = checked((int)ReadBits(source, ref bitOffset, 2));
                block.Planes = 2;
                break;
            case 17:
                block.ColorComponentSelector = 3;
                block.Planes = 2;
                break;
            }

            Span<byte> endpoints = block.Endpoints;
            Span<byte> weights = block.Weights;
            UnpackEndpointAndWeightBits(
                source,
                ref bitOffset,
                mode,
                block.Subsets,
                block.CommonPattern,
                block.Planes,
                endpoints,
                weights);
            return true;
        }

        private static void DecodeBasisPixels(ReadOnlySpan<byte> source, Span<Rgba32> pixels)
        {
            DecodeBlock(source, pixels);
        }

        private static void TranscodeBlockToEtc(ReadOnlySpan<byte> source, Span<byte> destination, bool alpha)
        {
            if (!TryUnpackBasisBlock(source, out BasisUastcBlock block))
            {
                throw new InvalidDataException("Invalid UASTC block.");
            }

            Rgba32Block pixelsStorage = new();
            Span<Rgba32> pixels = pixelsStorage;
            if (block.Mode != SolidColorMode)
            {
                DecodeBasisPixels(source, pixels);
            }

            if (alpha) EncodeBasisEacAlpha(block, pixels, destination[..8]);
            EncodeBasisEtc1Color(block, pixels, alpha ? destination[8..] : destination);
        }

        private static void EncodeBasisEacAlpha(
            in BasisUastcBlock block,
            ReadOnlySpan<Rgba32> pixels,
            Span<byte> destination)
        {
            if (BasisModeHasAlpha[block.Mode] == 0 || block.Mode == SolidColorMode)
            {
                byte alpha = block.Mode == SolidColorMode ? block.SolidColor.Alpha : byte.MaxValue;
                destination[0] = alpha;
                destination[1] = 0x1d;
                BasisEacSelector4.CopyTo(destination[2..]);
                return;
            }

            int minimum = byte.MaxValue;
            int maximum = byte.MinValue;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                minimum = Math.Min(minimum, pixels[i].Alpha);
                maximum = Math.Max(maximum, pixels[i].Alpha);
            }

            if (minimum == maximum)
            {
                destination[0] = checked((byte)minimum);
                destination[1] = 0x1d;
                BasisEacSelector4.CopyTo(destination[2..]);
                return;
            }

            int table = block.Etc2Hints & 15;
            int multiplier = block.Etc2Hints >> 4;
            if (multiplier < 1)
            {
                throw new InvalidDataException("Invalid UASTC ETC2 alpha hint.");
            }

            int range = BasisEacModifiers[table, 7] - BasisEacModifiers[table, 3];
            float interpolation = (float)-BasisEacModifiers[table, 3] / range;
            int center = checked((int)MathF.Round(minimum + (maximum - minimum) * interpolation));
            destination[0] = checked((byte)Math.Clamp(center, 0, 255));
            destination[1] = checked((byte)((multiplier << 4) | table));

            Span<int> values = stackalloc int[8];
            for (int i = 0; i < 8; i++)
            {
                values[i] = Math.Clamp(center + BasisEacModifiers[table, i] * multiplier, 0, 255);
            }

            ulong selectors = 0;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                int alpha = pixels[(i & 3) * 4 + (i >> 2)].Alpha;
                int best = 0;
                int bestPackedError = int.MaxValue;
                for (int selector = 0; selector < 8; selector++)
                {
                    int packedError = (Math.Abs(values[selector] - alpha) << 3) | selector;
                    if (packedError < bestPackedError)
                    {
                        bestPackedError = packedError;
                        best = selector;
                    }
                }

                selectors |= (ulong)best << (45 - i * 3);
            }

            for (int i = 0; i < 6; i++)
            {
                destination[i + 2] = checked((byte)((selectors >> ((5 - i) * 8)) & byte.MaxValue));
            }
        }

        private static void EncodeBasisEtc1Color(
            in BasisUastcBlock block,
            ReadOnlySpan<Rgba32> pixels,
            Span<byte> destination)
        {
            if (block.Mode == SolidColorMode)
            {
                destination[3] = checked((byte)(
                    (block.Etc1Differential ? 2 : 0) |
                    (block.Etc1Intensity0 << 5) |
                    (block.Etc1Intensity0 << 2)));
                if (block.Etc1Differential)
                {
                    destination[0] = checked((byte)(block.Etc1Red << 3));
                    destination[1] = checked((byte)(block.Etc1Green << 3));
                    destination[2] = checked((byte)(block.Etc1Blue << 3));
                }
                else
                {
                    destination[0] = checked((byte)(block.Etc1Red | block.Etc1Red << 4));
                    destination[1] = checked((byte)(block.Etc1Green | block.Etc1Green << 4));
                    destination[2] = checked((byte)(block.Etc1Blue | block.Etc1Blue << 4));
                }

                BasisEtc1SolidSelectors.Slice(block.Etc1Selector * 4, 4).CopyTo(destination[4..]);
                return;
            }

            bool flip = block.Etc1Flip;
            bool differential = block.Etc1Differential;
            destination[3] = checked((byte)(
                (flip ? 1 : 0) |
                (differential ? 2 : 0) |
                (block.Etc1Intensity0 << 5) |
                (block.Etc1Intensity1 << 2)));

            int limit = differential ? 31 : 15;
            Span<Rgba32> blockColors = stackalloc Rgba32[2];
            for (int subset = 0; subset < 2; subset++)
            {
                int red = 0;
                int green = 0;
                int blue = 0;
                for (int i = 0; i < 8; i++)
                {
                    GetBasisEtc1Coordinate(flip, subset, i, out int x, out int y);
                    Rgba32 color = pixels[y * 4 + x];
                    red += color.Red;
                    green += color.Green;
                    blue += color.Blue;
                }

                Rgba32 average = new(
                    checked((byte)((red * limit + 1020) / (8 * 255))),
                    checked((byte)((green * limit + 1020) / (8 * 255))),
                    checked((byte)((blue * limit + 1020) / (8 * 255))),
                    0);
                blockColors[subset] = BasisModeHasEtc1Bias[block.Mode] != 0
                    ? ApplyBasisEtc1Bias(average, block.Etc1Bias, limit, subset)
                    : average;
            }

            if (differential)
            {
                int redDelta = Math.Clamp(blockColors[1].Red - blockColors[0].Red, -4, 3);
                int greenDelta = Math.Clamp(blockColors[1].Green - blockColors[0].Green, -4, 3);
                int blueDelta = Math.Clamp(blockColors[1].Blue - blockColors[0].Blue, -4, 3);
                destination[0] = checked((byte)((blockColors[0].Red << 3) | (redDelta & 7)));
                destination[1] = checked((byte)((blockColors[0].Green << 3) | (greenDelta & 7)));
                destination[2] = checked((byte)((blockColors[0].Blue << 3) | (blueDelta & 7)));
            }
            else
            {
                destination[0] = checked((byte)(blockColors[1].Red | blockColors[0].Red << 4));
                destination[1] = checked((byte)(blockColors[1].Green | blockColors[0].Green << 4));
                destination[2] = checked((byte)(blockColors[1].Blue | blockColors[0].Blue << 4));
            }

            DetermineBasisEtc1Selectors(destination, pixels);
        }

        private static void DetermineBasisEtc1Selectors(Span<byte> destination, ReadOnlySpan<Rgba32> pixels)
        {
            bool flip = (destination[3] & 1) != 0;
            int intensity0 = destination[3] >> 5;
            int intensity1 = (destination[3] >> 2) & 7;
            bool differential = (destination[3] & 2) != 0;
            Span<Rgba32> bases = stackalloc Rgba32[2];
            if (differential)
            {
                int red0 = destination[0] >> 3;
                int green0 = destination[1] >> 3;
                int blue0 = destination[2] >> 3;
                int red1 = Math.Clamp(red0 + SignExtend3(destination[0] & 7), 0, 31);
                int green1 = Math.Clamp(green0 + SignExtend3(destination[1] & 7), 0, 31);
                int blue1 = Math.Clamp(blue0 + SignExtend3(destination[2] & 7), 0, 31);
                bases[0] = new Rgba32(Expand5(red0), Expand5(green0), Expand5(blue0));
                bases[1] = new Rgba32(Expand5(red1), Expand5(green1), Expand5(blue1));
            }
            else
            {
                bases[0] = new Rgba32(
                    Expand4(destination[0] >> 4),
                    Expand4(destination[1] >> 4),
                    Expand4(destination[2] >> 4));
                bases[1] = new Rgba32(
                    Expand4(destination[0] & 15),
                    Expand4(destination[1] & 15),
                    Expand4(destination[2] & 15));
            }

            ushort lowMask = 0;
            ushort highMask = 0;
            Span<int> luminance = stackalloc int[4];
            for (int subset = 0; subset < 2; subset++)
            {
                int intensity = subset == 0 ? intensity0 : intensity1;
                for (int selector = 0; selector < 4; selector++)
                {
                    int modifier = BasisEtc1IntensityModifiers[intensity, selector];
                    int red = Math.Clamp(bases[subset].Red + modifier, 0, 255);
                    int green = Math.Clamp(bases[subset].Green + modifier, 0, 255);
                    int blue = Math.Clamp(bases[subset].Blue + modifier, 0, 255);
                    luminance[selector] = red * 54 + green * 183 + blue * 19;
                }

                int threshold01 = luminance[0] + luminance[1];
                int threshold12 = luminance[1] + luminance[2];
                int threshold23 = luminance[2] + luminance[3];
                for (int i = 0; i < 8; i++)
                {
                    GetBasisEtc1Coordinate(flip, subset, i, out int x, out int y);
                    Rgba32 color = pixels[y * 4 + x];
                    int sourceLuminance = color.Red * 108 + color.Green * 366 + color.Blue * 38;
                    int comparisonIndex = (sourceLuminance < threshold01 ? 1 : 0) +
                        (sourceLuminance < threshold12 ? 1 : 0) +
                        (sourceLuminance < threshold23 ? 1 : 0);
                    int selector = BasisEtc1SelectorTranslation[comparisonIndex];
                    int bit = x * 4 + y;
                    lowMask |= checked((ushort)((selector & 1) << bit));
                    highMask |= checked((ushort)((selector >> 1) << bit));
                }
            }

            destination[7] = checked((byte)(lowMask & byte.MaxValue));
            destination[6] = checked((byte)(lowMask >> 8));
            destination[5] = checked((byte)(highMask & byte.MaxValue));
            destination[4] = checked((byte)(highMask >> 8));
        }

        private static Rgba32 ApplyBasisEtc1Bias(Rgba32 color, int bias, int limit, int subset)
        {
            Span<byte> components = stackalloc byte[3] { color.Red, color.Green, color.Blue };
            ReadOnlySpan<int> divisors = [1, 3, 9];
            for (int component = 0; component < 3; component++)
            {
                int delta = bias switch
                {
                    2 => subset != 0 ? 0 : component == 0 ? -1 : 0,
                    5 => subset != 0 ? 0 : component == 1 ? -1 : 0,
                    6 => subset != 0 ? 0 : component == 2 ? -1 : 0,
                    7 => subset != 0 ? 0 : component == 0 ? 1 : 0,
                    11 => subset != 0 ? 0 : component == 1 ? 1 : 0,
                    15 => subset != 0 ? 0 : component == 2 ? 1 : 0,
                    18 => subset != 0 && component == 0 ? -1 : 0,
                    19 => subset != 0 && component == 1 ? -1 : 0,
                    20 => subset != 0 && component == 2 ? -1 : 0,
                    21 => subset != 0 && component == 0 ? 1 : 0,
                    24 => subset != 0 && component == 1 ? 1 : 0,
                    8 => subset != 0 && component == 2 ? 1 : 0,
                    10 => -2,
                    27 => subset != 0 ? 0 : -1,
                    28 => subset != 0 ? -1 : 1,
                    29 => subset != 0 ? 1 : 0,
                    30 => subset != 0 ? -1 : 0,
                    31 => subset != 0 ? 0 : 1,
                    _ => (bias / divisors[component]) % 3 - 1
                };

                int value = components[component];
                if (value == 0)
                {
                    value += delta == -2 ? 3 : delta + 1;
                }
                else if (value == limit)
                {
                    value += delta - 1;
                }
                else
                {
                    value += delta;
                    if (value < 0 || value > limit)
                    {
                        value -= delta * 2;
                    }
                }

                components[component] = checked((byte)value);
            }

            return new Rgba32(components[0], components[1], components[2], 0);
        }

        private static void GetBasisEtc1Coordinate(bool flip, int subset, int index, out int x, out int y)
        {
            if (flip)
            {
                x = index & 3;
                y = subset * 2 + (index >> 2);
            }
            else
            {
                x = subset * 2 + (index >> 2);
                y = index & 3;
            }
        }

        private static int SignExtend3(int value) => value >= 4 ? value - 8 : value;
        private static byte Expand4(int value) => checked((byte)(value | value << 4));
        private static byte Expand5(int value) => checked((byte)((value << 3) | (value >> 2)));

        [InlineArray(BasisBlockPixelCount)]
        private struct Rgba32Block
        {
            private Rgba32 element0;
        }

        private struct BasisUastcBlock
        {
            public int Mode;
            public int CommonPattern;
            public int Subsets;
            public int Planes;
            public int ColorComponentSelector;
            public Rgba32 SolidColor;
            public bool Bc1Hint0;
            public bool Bc1Hint1;
            public bool Etc1Flip;
            public bool Etc1Differential;
            public byte Etc1Intensity0;
            public byte Etc1Intensity1;
            public byte Etc1Bias;
            public byte Etc2Hints;
            public byte Etc1Selector;
            public byte Etc1Red;
            public byte Etc1Green;
            public byte Etc1Blue;
            public UastcEndpointValueBlock Endpoints;
            public UastcWeightValueBlock Weights;
        }

        private static ReadOnlySpan<byte> BasisModeHasBc1Hint0 =>
            [1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1];

        private static ReadOnlySpan<byte> BasisModeHasBc1Hint1 =>
            [1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 0, 0, 0, 1, 1, 1, 1, 1, 1];

        private static ReadOnlySpan<byte> BasisModeHasEtc1Bias =>
            [1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 0, 0, 0, 1, 1, 1, 1, 1, 1];

        private static ReadOnlySpan<byte> BasisModeHasAlpha =>
            [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0];

        private static ReadOnlySpan<byte> BasisEtc1SolidSelectors =>
            [255, 255, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255];

        private static ReadOnlySpan<byte> BasisEtc1SelectorTranslation => [1, 0, 2, 3];
        private static ReadOnlySpan<byte> BasisEacSelector4 => [0x92, 0x49, 0x24, 0x92, 0x49, 0x24];

        private static readonly int[,] BasisEtc1IntensityModifiers =
        {
            { -8, -2, 2, 8 },
            { -17, -5, 5, 17 },
            { -29, -9, 9, 29 },
            { -42, -13, 13, 42 },
            { -60, -18, 18, 60 },
            { -80, -24, 24, 80 },
            { -106, -33, 33, 106 },
            { -183, -47, 47, 183 }
        };

        private static readonly int[,] BasisEacModifiers =
        {
            { -3, -6, -9, -15, 2, 5, 8, 14 },
            { -3, -7, -10, -13, 2, 6, 9, 12 },
            { -2, -5, -8, -13, 1, 4, 7, 12 },
            { -2, -4, -6, -13, 1, 3, 5, 12 },
            { -3, -6, -8, -12, 2, 5, 7, 11 },
            { -3, -7, -9, -11, 2, 6, 8, 10 },
            { -4, -7, -8, -11, 3, 6, 7, 10 },
            { -3, -5, -8, -11, 2, 4, 7, 10 },
            { -2, -6, -8, -10, 1, 5, 7, 9 },
            { -2, -5, -8, -10, 1, 4, 7, 9 },
            { -2, -4, -8, -10, 1, 3, 7, 9 },
            { -2, -5, -7, -10, 1, 4, 6, 9 },
            { -3, -4, -7, -10, 2, 3, 6, 9 },
            { -1, -2, -3, -10, 0, 1, 2, 9 },
            { -4, -6, -8, -9, 3, 5, 7, 8 },
            { -3, -5, -7, -9, 2, 4, 6, 8 }
        };

        // Implemented in the Basis BC and BC7 portions of this partial class.
        private static partial void TranscodeBlockToBc3(ReadOnlySpan<byte> source, Span<byte> destination);
        private static partial void TranscodeBlockToBc7(ReadOnlySpan<byte> source, Span<byte> destination);
    }
}