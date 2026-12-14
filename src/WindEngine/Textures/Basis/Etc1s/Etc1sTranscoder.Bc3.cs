using System.Buffers.Binary;
using WindEngine.Textures.Formats;

namespace WindEngine.Textures.Basis.Etc1s;

internal static partial class Etc1sTranscoder
{
    private static void TranscodeBc3Alpha(BasisEtc1sBitstreamDecoder decoder,
        BasisContainer.Etc1sPayload payload, int columns, int rows, Span<byte> dest)
    {
        bool alpha = !payload.AlphaSliceData.IsEmpty;
        if (alpha) decoder.Unpack(payload.AlphaSliceData, columns, rows, dest, 16, 0);
        Span<byte> values = stackalloc byte[4], palette = stackalloc byte[8];
        for (int at = 0; at < dest.Length; at += 16)
        {
            var block = dest.Slice(at, 8);
            if (!alpha)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(block, 255);
                continue;
            }

            uint bits = BinaryPrimitives.ReadUInt32BigEndian(block[4..]);
            int intensity = block[3] >> 5, green = Expand5(block[1] >> 3);
            int min = 255, max = 0, innerMin = 255, innerMax = 0;
            int mask = SelectorMask(bits);
            for (int code = 0; code < 4; code++)
            {
                int value = values[code] = (byte)Math.Clamp(green + Modifier(intensity, code), 0, 255);
                if ((mask & (1 << code)) == 0) continue;
                min = Math.Min(min, value); max = Math.Max(max, value);
                if (value is > 0 and < 255)
                {
                    innerMin = Math.Min(innerMin, value); innerMax = Math.Max(innerMax, value);
                }
            }

            if (min == max)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(block, (byte)min);
                continue;
            }

            // BC3 offers either eight interpolated levels or six plus exact 0/255.
            int best = int.MaxValue, bestMap = 0, endpoints = 0;
            for (int mode = 0; mode < 2; mode++)
            {
                if (mode == 1 && min != 0 && max != 255) break;
                int a = mode == 0 ? max : innerMin <= innerMax ? innerMin : 0;
                int b = mode == 0 ? min : innerMin <= innerMax ? innerMax : 0;
                palette[0] = (byte)a; palette[1] = (byte)b;
                int steps = mode == 0 ? 7 : 5;
                for (int j = 1; j < steps; j++) palette[j + 1] = (byte)(((steps - j) * a + j * b) / steps);
                if (mode == 1) { palette[6] = 0; palette[7] = 255; }
                int map = 0, error = 0;
                for (int code = 0; code < 4; code++)
                {
                    if ((mask & (1 << code)) == 0) continue;
                    int closest = 0, distance = int.MaxValue;
                    for (int j = 0; j < 8; j++)
                    {
                        int d = Math.Abs(values[code] - palette[j]);
                        if (d < distance) { closest = j; distance = d; }
                    }
                    map |= closest << (3 * code);
                    error += distance * distance;
                }
                if (error < best) { best = error; bestMap = map; endpoints = a | (b << 8); }
            }
            ulong packed = (uint)endpoints;
            for (int pixel = 0; pixel < 16; pixel++)
                packed |= (ulong)((bestMap >> (3 * ReadSelector(bits, pixel))) & 7) << (16 + 3 * pixel);
            BinaryPrimitives.WriteUInt64LittleEndian(block, packed);
        }
    }

    private static void TranscodeBc3Color(Span<byte> block)
    {
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(block[4..]);
        int intensity = block[3] >> 5;
        int mask = SelectorMask(bits);
        int min = 256, max = -256;
        for (int code = 0; code < 4; code++)
            if ((mask & (1 << code)) != 0)
            {
                int modifier = Modifier(intensity, code);
                min = Math.Min(min, modifier); max = Math.Max(max, modifier);
            }

        var rgb = new BcColor(Expand5(block[0] >> 3), Expand5(block[1] >> 3), Expand5(block[2] >> 3));
        ushort hi = rgb.Adjust(max).Pack565(), lo = rgb.Adjust(min).Pack565();
        var p0 = BcColor.From565(hi);
        var p1 = BcColor.From565(lo);
        var p2 = BcColor.Interpolate(p0, p1);
        var p3 = BcColor.Interpolate(p1, p0);
        int map = 0;
        for (int code = 0; code < 4; code++)
        {
            if ((mask & (1 << code)) == 0) continue;
            var color = rgb.Adjust(Modifier(intensity, code));
            int closest = 0, best = color.Error(p0);
            int error = color.Error(p1);
            if (error < best) { closest = 1; best = error; }
            error = color.Error(p2);
            if (error < best) { closest = 2; best = error; }
            if (color.Error(p3) < best) closest = 3;
            map |= closest << (2 * code);
        }

        uint packed = 0;
        for (int pixel = 0; pixel < 16; pixel++)
            packed |= (uint)((map >> (2 * ReadSelector(bits, pixel))) & 3) << (2 * pixel);
        BinaryPrimitives.WriteUInt16LittleEndian(block, hi);
        BinaryPrimitives.WriteUInt16LittleEndian(block[2..], lo);
        BinaryPrimitives.WriteUInt32LittleEndian(block[4..], packed);
    }

    private static int SelectorMask(uint bits)
    {
        uint low = bits & 0xFFFF, high = bits >> 16;
        return ((low | high) != 0xFFFF ? 1 : 0) | ((low & ~high) != 0 ? 2 : 0) |
            ((high & ~low) != 0 ? 4 : 0) | ((high & low) != 0 ? 8 : 0);
    }

    private static int ReadSelector(uint bits, int pixel)
    {
        int columnMajor = (pixel % 4) * 4 + pixel / 4;
        return (int)((bits >> columnMajor & 1) | ((bits >> (columnMajor + 16) & 1) << 1));
    }

    private static int Modifier(int intensity, int code) => BclCompat.ReadAt(EtcTables.Modifiers,intensity * 4 + (code < 2 ? code + 2 : 3 - code));
    private static int Expand5(int value) => (value << 3) | (value >> 2);

    private readonly record struct BcColor(int R, int G, int B)
    {
        internal BcColor Adjust(int modifier) => new(Math.Clamp(R + modifier, 0, 255),
            Math.Clamp(G + modifier, 0, 255), Math.Clamp(B + modifier, 0, 255));
        internal ushort Pack565() => (ushort)((((R * 31 + 127) / 255) << 11) |
            (((G * 63 + 127) / 255) << 5) | ((B * 31 + 127) / 255));
        internal static BcColor From565(ushort bits)
        {
            int green = (bits >> 5) & 63;
            return new(Expand5(bits >> 11), (green << 2) | (green >> 4), Expand5(bits & 31));
        }
        internal static BcColor Interpolate(BcColor a, BcColor b) =>
            new((2 * a.R + b.R) / 3, (2 * a.G + b.G) / 3, (2 * a.B + b.B) / 3);
        internal int Error(BcColor other)
        {
            int r = R - other.R, g = G - other.G, b = B - other.B;
            return r * r + g * g + b * b;
        }
    }
}
