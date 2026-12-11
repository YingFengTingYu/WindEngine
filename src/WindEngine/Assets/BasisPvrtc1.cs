// Adapted from the Basis Universal PVRTC1 transcoder.
// Copyright (C) 2019-2026 Binomial LLC. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.
// https://www.apache.org/licenses/LICENSE-2.0
using System.Buffers.Binary;
using System.Numerics;

namespace WindEngine.Assets;

internal static class BasisPvrtc1
{
    internal static void Transcode(string target, ResourcePayload source, AssetMip[] levels, Span<byte> output)
    {
        bool rgba = target switch
        {
            "pvrtc1-4-rgb" when source.Texture.Alpha == "opaque" => false,
            "pvrtc1-4" => true,
            _ => throw new NotSupportedException($"Unsupported Basis PVRTC1 target: {target}.")
        };
        foreach (var m in levels)
            if (!BitOperations.IsPow2(m.Width) || !BitOperations.IsPow2(m.Height))
                throw new InvalidDataException("PVRTC1 requires power-of-two dimensions.");

        if (source.Texture.Encoding == "etc1s")
        {
            Etc1sTranscoder.TranscodePvrtc1(source, levels, output, rgba);
            return;
        }
        if (source.Texture.Encoding != "uastc") throw new InvalidDataException("Expected a UASTC payload.");

        var container = source.Bytes.Span;
        using var zstd = BasisContainer.Supercompression(container) == 2 ? new ZstdSharp.Decompressor() : null;
        byte[] scratch = null;
        uint[] endpoints = null;
        for (int i = 0; i < levels.Length; i++)
        {
            var mip = source.Texture.Mips[i];
            int columns = (mip.Width + 3) / 4, rows = (mip.Height + 3) / 4;
            int size = checked(columns * rows * 16);
            var input = container.Slice((int)mip.Offset, mip.Length);
            if (zstd != null)
            {
                if (scratch == null || scratch.Length < size) scratch = GC.AllocateUninitializedArray<byte>(size);
                var expanded = scratch.AsSpan(0, size);
                if (zstd.Unwrap(input, expanded) != size) throw new InvalidDataException("Invalid compressed UASTC mip.");
                input = expanded;
            }
            if (input.Length != size) throw new InvalidDataException("Invalid UASTC block count.");
            var level = levels[i];
            TranscodeMip(input, columns, rows, true, false, rgba && source.Texture.Alpha != "opaque",
                output.Slice((int)level.Offset, level.Length), ref endpoints);
        }
    }

    internal static void TranscodeMip(ReadOnlySpan<byte> input, int columns, int rows, bool uastc, bool alphaSlice,
        bool rgba, Span<byte> dest, ref uint[] endpoints)
    {
        int stride = uastc || alphaSlice ? 16 : 8;
        int count = checked(columns * rows);
        int paddedColumns = Math.Max(columns, 2), paddedRows = Math.Max(rows, 2);
        if (input.Length != checked(count * stride) || dest.Length != checked(paddedColumns * paddedRows * 8))
            throw new InvalidDataException("Invalid Basis PVRTC1 block layout.");
        if (endpoints == null || endpoints.Length < count) endpoints = GC.AllocateUninitializedArray<uint>(count);
        Span<int> luma = stackalloc int[16];

        // First pass: determine the endpoint bounding box for each 4x4 source block.
        for (int block = 0; block < count; block++)
        {
            var bytes = input.Slice(block * stride, stride);
            ReadBlock(bytes, uastc, alphaSlice, rgba, Span<int>.Empty, out var low, out var high);
            endpoints[block] = Pack(low, false, false, rgba) | Pack(high, true, true, rgba) << 16;
        }

        // Second pass: pick modulation against the four neighboring endpoints per texel.
        // Only one source block is kept unpacked; the temporary grid stores endpoint words.
        Span<int> lowLuma = stackalloc int[9], highLuma = stackalloc int[9];
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            int block = y * columns + x;
            ReadBlock(input.Slice(block * stride, stride), uastc, alphaSlice, rgba, luma, out _, out _);
            for (int ey = 0; ey < 3; ey++)
            for (int ex = 0; ex < 3; ex++)
            {
                uint word = endpoints[((y + ey - 1) & (rows - 1)) * columns + ((x + ex - 1) & (columns - 1))];
                lowLuma[ey * 3 + ex] = EndpointLuma(word & 0xfffe, false, rgba);
                highLuma[ey * 3 + ex] = EndpointLuma(word >> 16, true, rgba);
            }
            uint modulation = 0;
            for (int py = 0; py < 4; py++)
            for (int px = 0; px < 4; px++)
            {
                int left = px >> 1, top = py >> 1, wx = (px + 2) & 3, wy = (py + 2) & 3;
                int low = Interpolate(lowLuma, top * 3 + left, wx, wy);
                int high = Interpolate(highLuma, top * 3 + left, wx, wy);
                int delta = high - low;
                int scaled = (16 * luma[py * 4 + px] - low) * 16;
                if (delta < 0) { delta = -delta; scaled = -scaled; }
                uint selector = scaled > 13 * delta ? 3u : scaled > 8 * delta ? 2u : scaled > 3 * delta ? 1u : 0u;
                modulation |= selector << ((py * 4 + px) * 2);
            }

            // A mip smaller than 2x2 blocks is tiled into the format's minimum footprint.
            for (int dy = y; dy < paddedRows; dy += rows)
            for (int dx = x; dx < paddedColumns; dx += columns)
            {
                var encoded = dest.Slice(Swizzle(paddedColumns, paddedRows, dx, dy) * 8, 8);
                BinaryPrimitives.WriteUInt32LittleEndian(encoded, modulation);
                BinaryPrimitives.WriteUInt32LittleEndian(encoded[4..], endpoints[block]);
            }
        }
    }

    private static int Interpolate(ReadOnlySpan<int> grid, int index, int wx, int wy) =>
        (grid[index] * (4 - wx) + grid[index + 1] * wx) * (4 - wy) +
        (grid[index + 3] * (4 - wx) + grid[index + 4] * wx) * wy;

    private static void ReadBlock(ReadOnlySpan<byte> block, bool uastc, bool alphaSlice, bool rgba, Span<int> luma,
        out Color low, out Color high)
    {
        if (uastc) UastcBlock.GetPvrtc1Statistics(block, rgba, luma, out low, out high);
        else Etc1sTranscoder.GetPvrtc1Statistics(block, alphaSlice, luma, out low, out high);
    }

    internal readonly record struct Color(int R, int G, int B, int A)
    {
        internal Color Min(Color x) => new(Math.Min(R, x.R), Math.Min(G, x.G), Math.Min(B, x.B), Math.Min(A, x.A));
        internal Color Max(Color x) => new(Math.Max(R, x.R), Math.Max(G, x.G), Math.Max(B, x.B), Math.Max(A, x.A));
    }

    private static ReadOnlySpan<byte> Levels3 => [0,33,74,107,148,181,222,255];
    private static ReadOnlySpan<byte> Levels4 => [0,16,33,49,66,82,99,115,140,156,173,189,206,222,239,255];
    private static ReadOnlySpan<byte> Levels5 => [0,8,16,24,33,41,49,57,66,74,82,90,99,107,115,123,132,140,148,156,165,173,181,189,198,206,214,222,231,239,247,255];
    private static ReadOnlySpan<byte> LevelsA => [0,34,68,102,136,170,204,238,255];
    private static readonly byte[] Quant3 = QuantizationTable(Levels3), Quant4 = QuantizationTable(Levels4),
        Quant5 = QuantizationTable(Levels5), QuantA = QuantizationTable(LevelsA);

    private static byte[] QuantizationTable(ReadOnlySpan<byte> levels)
    {
        var table = new byte[512];
        int floor = 0;
        for (int i = 0; i < 256; i++)
        {
            while (floor < levels.Length - 1 && levels[floor + 1] <= i) floor++;
            table[i] = (byte)floor;
            table[256 + i] = (byte)(levels[floor] == i ? floor : floor + 1);
        }
        return table;
    }

    private static uint Pack(Color color, bool high, bool ceil, bool rgba)
    {
        int q = ceil ? 256 : 0, a = rgba ? QuantA[q + color.A] : 8;
        return a == 8
            ? (uint)(0x8000 | Quant5[q + color.R] << 10 | Quant5[q + color.G] << 5 | (high ? Quant5[q + color.B] : Quant4[q + color.B] << 1))
            : (uint)(a << 12 | Quant4[q + color.R] << 8 | Quant4[q + color.G] << 4 | (high ? Quant4[q + color.B] : Quant3[q + color.B] << 1));
    }

    private static int EndpointLuma(uint packed, bool high, bool rgba)
    {
        if ((packed & 0x8000) != 0)
        {
            int r = (int)((packed >> 10) & 31), g = (int)((packed >> 5) & 31), b = (int)(packed & 31);
            if (!rgba) return (r + g + (high ? b : b | (b >> 4))) * 255 / 31;
            return Levels5[r] + Levels5[g] + (high ? Levels5[b] : Levels4[b >> 1]) + 255;
        }
        return Levels4[(int)((packed >> 8) & 15)] + Levels4[(int)((packed >> 4) & 15)] +
            (high ? Levels4[(int)(packed & 15)] : Levels3[(int)(packed & 15) >> 1]) + LevelsA[(int)((packed >> 12) & 7)];
    }

    private static int Swizzle(int columns, int rows, int x, int y)
    {
        int min = Math.Min(columns, rows), bits = BitOperations.TrailingZeroCount((uint)min);
        uint low = Spread((uint)(x & (min - 1))) << 1 | Spread((uint)(y & (min - 1)));
        return (int)low | ((columns > rows ? x : y) >> bits << (bits * 2));
    }

    private static uint Spread(uint x)
    {
        x = (x | (x << 8)) & 0x00ff00ff;
        x = (x | (x << 4)) & 0x0f0f0f0f;
        x = (x | (x << 2)) & 0x33333333;
        return (x | (x << 1)) & 0x55555555;
    }
}
