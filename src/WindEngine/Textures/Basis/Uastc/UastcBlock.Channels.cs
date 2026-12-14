// UASTC EAC fitting below is a modified C# port of Basis Universal.
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0

using System;
using System.Buffers.Binary;
using System.IO;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Basis.Uastc;

internal static partial class UastcBlock
{
    private static void TranscodeChannels(ReadOnlySpan<byte> source, Span<byte> destination, BasisTarget target)
    {
        if (!TryUnpackBasisBlock(source, out BasisUastcBlock block))
            throw new InvalidDataException("Invalid UASTC block.");

        if (target == BasisTarget.Bc1)
        {
            // Exactly the color half of the existing BC3 transcode. UASTC can
            // supply the endpoints/selectors directly without unpacking texels.
            if (block.Mode == SolidColorMode)
            {
                EncodeBasisBc1Solid(destination, block.SolidColor);
                return;
            }
            if (block.Bc1Hint0)
            {
                TranscodeBasisBc1Hint0(block, destination);
                return;
            }

            Rgba8Block colorStorage = new();
            Span<Rgba8> colors = colorStorage.AsSpan();
            DecodeBasisPixels(source, colors);
            Span<byte> selectors = stackalloc byte[16];
            if (block.Bc1Hint1) GetBasisBc1HintSelectors(block, selectors);
            EncodeBasisBc1(colors, destination, block.Bc1Hint1 ? selectors : default);
            return;
        }

        bool dual = target is BasisTarget.Bc5 or BasisTarget.EacRg11;
        bool bc = target is BasisTarget.Bc4 or BasisTarget.Bc5;
        if (!bc && target is not (BasisTarget.EacR11 or BasisTarget.EacRg11))
            throw new ArgumentOutOfRangeException(nameof(target));

        if (block.Mode == SolidColorMode)
        {
            if (bc)
            {
                WriteBasisBc4Solid(destination[..8], block.SolidColor.Red);
                if (dual) WriteBasisBc4Solid(destination[8..], block.SolidColor.Alpha);
            }
            else
            {
                WriteBasisEac11Solid(destination[..8], block.SolidColor.Red);
                if (dual) WriteBasisEac11Solid(destination[8..], block.SolidColor.Alpha);
            }
            return;
        }

        // Basis Universal uses R and A, not R and G, for two-channel output.
        Rgba8Block pixelStorage = new();
        Span<Rgba8> pixels = pixelStorage.AsSpan();
        DecodeBasisPixels(source, pixels);
        if (bc)
        {
            if (dual) EncodeBasisBc4(pixels, destination[8..]);
            // Use the existing single-channel BC4 packer without introducing
            // an image-level encoder or a second set of endpoint math.
            for (int i = 0; i < BasisBlockPixelCount; i++)
                pixels[i] = new Rgba8(0, 0, 0, pixels[i].Red);
            EncodeBasisBc4(pixels, destination[..8]);
        }
        else
        {
            PackBasisEac11Red(pixels, destination[..8]);
            if (dual) EncodeBasisEacAlpha(block, pixels, destination[8..]);
        }
    }

    private static void WriteBasisEac11Solid(Span<byte> destination, byte value)
    {
        destination[0] = value;
        destination[1] = 13;
        BasisEacSelector4.CopyTo(destination[2..]);
    }

    private static int Eac11SelectorOffset(int pixel) => 45 - 3 * ((pixel & 3) * 4 + (pixel >> 2));

    private static void PackBasisEac11Red(ReadOnlySpan<Rgba8> pixels, Span<byte> destination)
    {
        int min = 255, max = 0;
        for (int i = 0; i < BasisBlockPixelCount; i++)
        {
            min = Math.Min(min, BclCompat.ReadAt(pixels,i).Red);
            max = Math.Max(max, BclCompat.ReadAt(pixels,i).Red);
        }
        if (min == max)
        {
            WriteBasisEac11Solid(destination, (byte)min);
            return;
        }

        int range = max - min;
        if (range <= 5)
        {
            int center = Math.Max(max - 2, 0);
            ReadOnlySpan<byte> remap = [2, 1, 0, 4, 5, 6];
            ulong selectors = 0;
            for (int i = 0; i < BasisBlockPixelCount; i++)
                selectors |= (ulong)BclCompat.ReadAt(remap,BclCompat.ReadAt(pixels,i).Red - center + 3) << Eac11SelectorOffset(i);
            BinaryPrimitives.WriteUInt64BigEndian(destination, ((ulong)center << 56) | (0x1dUL << 48) | selectors);
            return;
        }

        ReadOnlySpan<byte> tables = [2, 8, 11, 13];
        int bestError = int.MaxValue;
        ulong bestBlock = 0;
        Span<int> palette = stackalloc int[8];
        foreach (int table in BclCompat.ReadOnlyItems(tables))
        {
            int low = BclCompat.ReadAt(EtcTables.EacModifiers,table * 8 + 3), high = BclCompat.ReadAt(EtcTables.EacModifiers,table * 8 + 7);
            int center = min + (int)MathF.Round(range * (-(float)low / (high - low)), MidpointRounding.AwayFromZero);
            int multiplier = Math.Clamp((int)MathF.Round((float)range / (high - low), MidpointRounding.AwayFromZero), 1, 15);
            for (int s = 0; s < 8; s++) palette[s] = center + BclCompat.ReadAt(EtcTables.EacModifiers,table * 8 + s) * multiplier;
            ulong selectors = 0;
            int totalError = 0;
            for (int i = 0; i < BasisBlockPixelCount; i++)
            {
                int red = BclCompat.ReadAt(pixels,i).Red;
                int best = int.MaxValue;
                for (int s = 0; s < 8; s++)
                {
                    int value = red < 7 || red > 248 ? Math.Clamp(palette[s], 0, 255) : palette[s];
                    best = Math.Min(best, (Math.Abs(value - red) << 3) | s);
                }
                int error = best >> 3;
                totalError += error * error;
                selectors |= (ulong)(best & 7) << Eac11SelectorOffset(i);
            }
            if (totalError < bestError)
            {
                bestError = totalError;
                bestBlock = ((ulong)center << 56) | ((ulong)((multiplier << 4) | table) << 48) | selectors;
            }
        }
        BinaryPrimitives.WriteUInt64BigEndian(destination, bestBlock);
    }
}
