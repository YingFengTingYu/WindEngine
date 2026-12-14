// ETC1S → ATC, PVRTC2 and FXT1 use the target block layouts and selector conventions
// documented in the Basis Universal transcoder (Apache-2.0, Binomial LLC, 2019–2026).
// The palette fitting here works on ETC1S codebook colors, not an RGBA image.
using System.Buffers.Binary;
using System.Numerics;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    private static void TranscodePalette(BasisTarget target, bool opaque, BasisEtc1sBitstreamDecoder decoder,
        BasisContainer.Etc1sPayload payload, int columns, int rows, Span<byte> destination)
    {
        int count = checked(columns * rows);
        if (target == BasisTarget.Fxt1)
        {
            int width = (columns + 1) / 2;
            if (destination.Length != checked(width * rows * 16))
                throw new InvalidDataException("Invalid FXT1 target size.");
            var source = decoder.OpenSlice(payload.RgbSliceData, columns, rows);
            Span<byte> bc = stackalloc byte[8];
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                {
                    source.WriteBlock(x, y, bc);
                    TranscodeBc3Color(bc);
                    WriteFxt1Half(bc, destination.Slice((y * width + x / 2) * 16, 16), (x & 1) != 0);
                }
            return;
        }

        if (target is not (BasisTarget.Pvrtc2 or BasisTarget.AtcRgb or BasisTarget.AtcRgba))
            throw new NotSupportedException($"Unsupported direct ETC1S target: {target}.");
        bool atc = target is BasisTarget.AtcRgb or BasisTarget.AtcRgba;
        bool atcAlpha = target == BasisTarget.AtcRgba;
        int stride = atcAlpha ? 16 : 8;
        if (destination.Length != checked(count * stride))
            throw new InvalidDataException("Invalid ETC1S palette target size.");
        decoder.Unpack(payload.RgbSliceData, columns, rows, destination, stride, stride - 8);
        if (atcAlpha) TranscodeBc3Alpha(decoder, payload, columns, rows, destination);

        bool hasAlpha = target == BasisTarget.Pvrtc2 && !opaque && !payload.AlphaSliceData.IsEmpty;
        var alpha = hasAlpha ? decoder.OpenSlice(payload.AlphaSliceData, columns, rows) : default;
        Span<byte> alphaBlock = stackalloc byte[8];
        Span<PaletteColor> colors = stackalloc PaletteColor[4], pairs = stackalloc PaletteColor[16];
        Span<byte> counts = stackalloc byte[4], pairCounts = stackalloc byte[16], map = stackalloc byte[16];
        for (int offset = 0; offset < destination.Length; offset += stride)
        {
            var block = destination.Slice(offset + stride - 8, 8);
            uint selectors = BinaryPrimitives.ReadUInt32BigEndian(block[4..]);
            ReadPaletteColors(block, colors);
            counts.Clear();
            for (int i = 0; i < 16; i++) counts[ReadSelector(selectors, i)]++;
            uint packedAlphaSelectors = 0;
            uint lo, hi;
            if (hasAlpha) alpha.WriteBlock(offset / stride % columns, offset / stride / columns, alphaBlock);
            bool transparent = hasAlpha && BuildPaletteAlphaPairs(alphaBlock, selectors,
                colors, pairs, pairCounts, out packedAlphaSelectors);
            if (transparent)
            {
                FitPaletteEndpoints(pairs, pairCounts, PalettePack.PvrtcTransparent, map, out lo, out hi);
            }
            else
            {
                FitPaletteEndpoints(colors, counts, atc ? PalettePack.Atc : PalettePack.PvrtcOpaque, map, out lo, out hi);
                packedAlphaSelectors = 0;
            }

            uint modulation = 0;
            for (int i = 0; i < 16; i++)
            {
                int key = ReadSelector(selectors, i) | (int)((packedAlphaSelectors >> (2 * i) & 3) << 2);
                modulation |= (uint)map[key] << (2 * i);
            }

            if (atc)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(block, (ushort)lo);
                BinaryPrimitives.WriteUInt16LittleEndian(block[2..], (ushort)hi);
                BinaryPrimitives.WriteUInt32LittleEndian(block[4..], modulation);
            }
            else
            {
                // Hard transition, normal modulation: independent block, row-major order.
                BinaryPrimitives.WriteUInt32LittleEndian(block, modulation);
                BinaryPrimitives.WriteUInt32LittleEndian(block[4..], lo | hi | (1u << 15) |
                    (!transparent ? 1u << 31 : 0));
            }
        }
    }

    private static void ReadPaletteColors(ReadOnlySpan<byte> block, Span<PaletteColor> colors)
    {
        int r = Expand5(BclCompat.ReadAt(block,0) >> 3), g = Expand5(BclCompat.ReadAt(block,1) >> 3), b = Expand5(BclCompat.ReadAt(block,2) >> 3);
        for (int code = 0; code < 4; code++)
        {
            int m = Modifier(BclCompat.ReadAt(block,3) >> 5, code);
            colors[code] = new(ClampByte(r + m), ClampByte(g + m), ClampByte(b + m), 255);
        }
    }

    private static bool BuildPaletteAlphaPairs(ReadOnlySpan<byte> alpha, uint colorSelectors, ReadOnlySpan<PaletteColor> colors,
        Span<PaletteColor> pairs, Span<byte> counts, out uint packedAlphaSelectors)
    {
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(alpha[4..]);
        int g = Expand5(BclCompat.ReadAt(alpha,1) >> 3);
        Span<int> levels = stackalloc int[4];
        for (int i = 0; i < 4; i++) levels[i] = ClampByte(g + Modifier(BclCompat.ReadAt(alpha,3) >> 5, i));
        packedAlphaSelectors = 0;
        counts.Clear();
        bool opaque = true;
        for (int i = 0; i < 16; i++)
        {
            int code = ReadSelector(bits, i);
            opaque &= levels[code] == 255;
            packedAlphaSelectors |= (uint)code << (2 * i);
            counts[ReadSelector(colorSelectors, i) | (code << 2)]++;
        }
        if (opaque) return false;
        for (int i = 0; i < 16; i++) pairs[i] = BclCompat.ReadAt(colors,i & 3) with { A = levels[i >> 2] };
        return true;
    }

    private static int ClampByte(int value) => Math.Clamp(value, 0, 255);
    private enum PalettePack { Atc, PvrtcOpaque, PvrtcTransparent }

    private static void FitPaletteEndpoints(ReadOnlySpan<PaletteColor> colors, ReadOnlySpan<byte> counts,
        PalettePack format, Span<byte> bestMap, out uint lo, out uint hi)
    {
        Span<byte> map = stackalloc byte[16];
        int first = -1, second = 0, far = -1, minAlpha = 255, maxAlpha = 0;
        for (int i = 0; i < colors.Length; i++)
        {
            if (BclCompat.ReadAt(counts,i) == 0) continue;
            minAlpha = Math.Min(minAlpha, BclCompat.ReadAt(colors,i).A);
            maxAlpha = Math.Max(maxAlpha, BclCompat.ReadAt(colors,i).A);
            for (int j = 0; j <= i; j++)
            {
                if (BclCompat.ReadAt(counts,j) == 0) continue;
                int d = BclCompat.ReadAt(colors,i).Distance(BclCompat.ReadAt(colors,j));
                if (d > far) { first = i; second = j; far = d; }
            }
        }

        lo = hi = 0;
        int bestError = int.MaxValue;
        // Endpoints may have different precisions. Try the palette axis in both directions.
        for (int direction = 0; direction < 2; direction++)
        {
            PaletteColor a = BclCompat.ReadAt(colors,direction == 0 ? first : second);
            PaletteColor b = BclCompat.ReadAt(colors,direction == 0 ? second : first);
            if (format == PalettePack.PvrtcTransparent && minAlpha == 0)
            {
                // Transparent PVRTC2 endpoint B cannot represent zero alpha.
                a = a with { A = 0 };
                b = b with { A = maxAlpha };
            }
            if (format == PalettePack.PvrtcTransparent && maxAlpha == 0)
            {
                // Keep 100% transparent blocks exactly transparent.
                uint blockA = PackPaletteColor(a, format, false, out _);
                lo = blockA; hi = 0;
                bestMap.Clear();
                return;
            }

            for (int pass = 0; pass < 2; pass++)
            {
                uint aBits = PackPaletteColor(a, format, false, out var a8);
                uint bBits = PackPaletteColor(b, format, true, out var b8);
                int error = MapPalette(colors, counts, a8, b8, map);
                if (error < bestError)
                {
                    bestError = error; lo = aBits; hi = bBits;
                    map[..colors.Length].CopyTo(bestMap);
                }
                if (error == 0 || pass == 1) break;
                RefinePalette(colors, counts, map, ref a, ref b);
                if (format == PalettePack.PvrtcTransparent && minAlpha == 0)
                    a = a with { A = 0 };
            }
        }
    }

    private static int MapPalette(ReadOnlySpan<PaletteColor> colors, ReadOnlySpan<byte> counts,
        PaletteColor a, PaletteColor b, Span<byte> map)
    {
        var p1 = PaletteColor.Lerp(a, b, 3);
        var p2 = PaletteColor.Lerp(a, b, 5);
        int error = 0;
        for (int i = 0; i < colors.Length; i++)
        {
            if (BclCompat.ReadAt(counts,i) == 0) continue;
            var color = BclCompat.ReadAt(colors,i);
            int best = color.Distance(a), selector = 0;
            int distance = color.Distance(p1);
            if (distance < best) { best = distance; selector = 1; }
            distance = color.Distance(p2);
            if (distance < best) { best = distance; selector = 2; }
            distance = color.Distance(b);
            if (distance < best) { best = distance; selector = 3; }
            error += best * BclCompat.ReadAt(counts,i);
            map[i] = (byte)selector;
        }
        return error;
    }

    private static void RefinePalette(ReadOnlySpan<PaletteColor> colors, ReadOnlySpan<byte> counts,
        ReadOnlySpan<byte> map, ref PaletteColor a, ref PaletteColor b)
    {
        ReadOnlySpan<int> weights = [0, 3, 5, 8];
        int aa = 0, ab = 0, bb = 0;
        Vector4 ac = default, bc = default;
        for (int i = 0; i < colors.Length; i++)
        {
            if (BclCompat.ReadAt(counts,i) == 0) continue;
            int w = BclCompat.ReadAt(weights,BclCompat.ReadAt(map,i)), v = 8 - w, n = BclCompat.ReadAt(counts,i);
            aa += n * v * v; ab += n * w * v; bb += n * w * w;
            var c = BclCompat.ReadAt(colors,i);
            var pixel = new Vector4(c.R, c.G, c.B, c.A);
            ac += (8 * n * v) * pixel;
            bc += (8 * n * w) * pixel;
        }
        int det = aa * bb - ab * ab;
        if (det == 0) return;
        a = PaletteColor.FromVector((bb * ac - ab * bc) / det);
        b = PaletteColor.FromVector((aa * bc - ab * ac) / det);
    }

    private static uint PackPaletteColor(PaletteColor color, PalettePack format, bool high, out PaletteColor unpacked)
    {
        if (format == PalettePack.PvrtcTransparent)
        {
            int r = QuantizePalette(color.R, 15), g = QuantizePalette(color.G, 15);
            int b = QuantizePalette(color.B, high ? 15 : 7);
            int a = Math.Clamp((color.A - (high ? 17 : 0) + 17) / 34, 0, 7);
            unpacked = new(Expand5((r << 1) | (r >> 3)), Expand5((g << 1) | (g >> 3)),
                Expand5(high ? ((b << 1) | (b >> 3)) : ((b << 2) | (b >> 1))), a * 34 + (high ? 17 : 0));
            return high ? (uint)(b | (g << 4) | (r << 8) | (a << 12)) << 16
                : (uint)((b << 1) | (g << 4) | (r << 8) | (a << 12));
        }
        else
        {
            int r = QuantizePalette(color.R, 31), gg = format == PalettePack.Atc && high ? 63 : 31;
            int bmax = format == PalettePack.PvrtcOpaque && !high ? 15 : 31;
            int g = QuantizePalette(color.G, gg), b = QuantizePalette(color.B, bmax);
            unpacked = new(Expand5(r), gg == 63 ? ((g << 2) | (g >> 4)) : Expand5(g),
                Expand5(bmax == 15 ? ((b << 1) | (b >> 3)) : b), 255);
            if (format == PalettePack.Atc)
                return (uint)(b | (g << 5) | (r << (high ? 11 : 10)));
            return high ? (uint)(b | (g << 5) | (r << 10)) << 16
                : (uint)((b << 1) | (g << 5) | (r << 10));
        }
    }

    private static int QuantizePalette(int value, int max) => (value * max + 127) / 255;

    private static void WriteFxt1Half(ReadOnlySpan<byte> bc, Span<byte> fx, bool right)
    {
        // CC_MIXED keeps two BC1-style palettes side-by-side. Its selector
        // order is linear and the first selector encodes the first green LSB.
        uint first = BinaryPrimitives.ReadUInt16LittleEndian(bc), second = BinaryPrimitives.ReadUInt16LittleEndian(bc[2..]);
        uint g0 = (first >> 5) & 1, g1 = (second >> 5) & 1;
        uint a = (first & 31) | ((first >> 1) & 0x7FE0);
        uint b = (second & 31) | ((second >> 1) & 0x7FE0);
        uint srcSels = BinaryPrimitives.ReadUInt32LittleEndian(bc[4..]), selectors = 0;
        ReadOnlySpan<byte> order = [0, 3, 1, 2];
        for (int i = 0; i < 16; i++) selectors |= (uint)BclCompat.ReadAt(order,(int)(srcSels >> (2 * i) & 3)) << (2 * i);
        if (((selectors >> 1) & 1) != (g0 ^ g1))
        {
            (a, b) = (b, a);
            g1 = g0;
            selectors = ~selectors;
        }
        uint packed = a | (b << 15);
        if (!right)
        {
            uint rightBorder = 0;
            for (int y = 0; y < 4; y++) rightBorder |= (selectors >> (y * 8 + 6) & 3) * 0x55u << (y * 8);
            BinaryPrimitives.WriteUInt32LittleEndian(fx, selectors);
            BinaryPrimitives.WriteUInt32LittleEndian(fx[4..], rightBorder);
            BinaryPrimitives.WriteUInt64LittleEndian(fx[8..], (1ul << 63) | ((ulong)g1 << 61) |
                ((ulong)g1 << 62) | ((ulong)packed << 30) | packed);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(fx[4..], selectors);
            ulong left = BinaryPrimitives.ReadUInt64LittleEndian(fx[8..]) & ((1ul << 63) | (1ul << 61) | 0x3FFFFFFFul);
            BinaryPrimitives.WriteUInt64LittleEndian(fx[8..], left | ((ulong)g1 << 62) | ((ulong)packed << 30));
        }
    }

    private readonly record struct PaletteColor(int R, int G, int B, int A)
    {
        internal int Distance(PaletteColor v)
        {
            int r = R - v.R, g = G - v.G, b = B - v.B, a = A - v.A;
            return r * r + g * g + b * b + 2 * a * a;
        }
        internal static PaletteColor Lerp(PaletteColor a, PaletteColor b, int w) =>
            new(((8 - w) * a.R + w * b.R) >> 3, ((8 - w) * a.G + w * b.G) >> 3,
                ((8 - w) * a.B + w * b.B) >> 3, ((8 - w) * a.A + w * b.A) >> 3);
        internal static PaletteColor FromVector(Vector4 v) =>
            new(ClampByte((int)MathF.Round(v.X)), ClampByte((int)MathF.Round(v.Y)),
                ClampByte((int)MathF.Round(v.Z)), ClampByte((int)MathF.Round(v.W)));
    }
}
