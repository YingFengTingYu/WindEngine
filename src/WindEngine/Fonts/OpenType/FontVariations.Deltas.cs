using System.Numerics;

namespace WindEngine.Fonts.OpenType;

internal sealed partial class FontVariations
{
    private Vector2[] Deltas(int id, Vector2[] points, int[] contours)
    {
        var result = new Vector2[points.Length];
        if (variations.Empty) return result;
        int Offset(int i) => (variations.U16(14) & 1) == 0 ? variations.U16(20 + 2 * i) * 2 : variations.U32(20 + 4 * i);
        int start = Offset(id), size = Offset(id + 1) - start;
        if (size == 0) return result;
        FontTable glyph = new(variations.Bytes.Slice(variations.U32(16) + start, size));
        int count = glyph.U16(0), header = 4, data = glyph.U16(2);
        int[] shared = (count & 0x8000) != 0 ? Points(glyph, ref data, points.Length) : null;
        for (int tuple = 0; tuple < (count & 0xfff); tuple++)
        {
            int length = glyph.U16(header), flags = glyph.U16(header + 2);
            header += 4;
            FontTable peak;
            if ((flags & 0x8000) != 0) { peak = glyph.Slice(header); header += 2 * coordinates.Length; }
            else peak = variations.Slice(variations.U32(8) + (flags & 0xfff) * coordinates.Length * 2);
            bool intermediate = (flags & 0x4000) != 0;
            float factor = 1;
            for (int a = 0; a < coordinates.Length; a++)
            {
                float p = F2(peak, 2 * a);
                float low = intermediate ? F2(glyph, header + 2 * a) : Math.Min(0, p);
                float high = intermediate ? F2(glyph, header + 2 * (a + coordinates.Length)) : Math.Max(0, p);
                factor *= Factor(coordinates[a], low, p, high);
            }
            if (intermediate) header += coordinates.Length * 4;
            var payload = new FontTable(glyph.Bytes.Slice(data, length));
            data += length;
            if (factor == 0) continue;
            int at = 0;
            int[] indices = (flags & 0x2000) != 0 ? Points(payload, ref at, points.Length) : shared;
            int n = indices?.Length ?? points.Length;
            var dx = ReadDeltas(payload, ref at, n);
            var dy = ReadDeltas(payload, ref at, n);
            var deltas = new Vector2[points.Length];
            var touched = new bool[points.Length];
            for (int i = 0; i < n; i++)
            {
                int point = indices == null ? i : indices[i];
                touched[point] = true;
                deltas[point] = new(dx[i], dy[i]);
            }
            if (indices != null)
            {
                int from = 0;
                foreach (int last in contours)
                {
                    Interpolate(points, deltas, touched, from, last);
                    from = last + 1;
                }
            }
            for (int i = 0; i < result.Length; i++) result[i] += deltas[i] * factor;
        }
        return result;
    }

    internal static float Factor(float coordinate, float start, float peak, float end)
    {
        if (peak == 0 || start > peak || end < peak || start < 0 && end > 0) return 1;
        if (coordinate == peak) return 1;
        if (coordinate <= start || coordinate >= end) return 0;
        return coordinate < peak ? (coordinate - start) / (peak - start) : (end - coordinate) / (end - peak);
    }

    private static int[] Points(FontTable data, ref int at, int total)
    {
        int count = data.U8(at++);
        if ((count & 128) != 0) count = ((count & 127) << 8) | data.U8(at++);
        if (count == 0) return null;
        if (count > total) throw new InvalidDataException("Invalid gvar point count.");
        var points = new int[count];
        int last = 0;
        for (int i = 0; i < count;)
        {
            int control = data.U8(at++), run = 1 + (control & 127);
            if (run > count - i) throw new InvalidDataException("Invalid gvar point run.");
            while (run-- > 0)
            {
                last += (control & 128) != 0 ? data.U16(at) : data.U8(at);
                at += (control & 128) != 0 ? 2 : 1;
                if (last >= total) throw new InvalidDataException("Point outside gvar outline.");
                points[i++] = last;
            }
        }
        return points;
    }

    private static int[] ReadDeltas(FontTable data, ref int at, int count)
    {
        var values = new int[count];
        for (int i = 0; i < count;)
        {
            int ctrl = data.U8(at++), run = (ctrl & 63) + 1;
            if (run > count - i) throw new InvalidDataException("Invalid gvar delta run.");
            for (int k = 0; k < run; k++, i++)
            {
                switch (ctrl >> 6)
                {
                    case 0: values[i] = (sbyte)data.U8(at++); break;
                    case 1: values[i] = data.I16(at); at += 2; break;
                    case 2: break;
                    case 3: values[i] = unchecked((int)data.Tag(at)); at += 4; break;
                }
            }
        }
        return values;
    }

    private static void Interpolate(Vector2[] points, Vector2[] changes, bool[] touched, int first, int last)
    {
        int anchor = first;
        while (anchor <= last && !touched[anchor]) anchor++;
        if (anchor > last) return;
        int Next(int i) => i == last ? first : i + 1;
        int left = anchor;
        do
        {
            int right = Next(left);
            while (!touched[right]) right = Next(right);
            for (int i = Next(left); i != right; i = Next(i))
            {
                changes[i] = new(Along(points[i].X, points[left].X, points[right].X, changes[left].X, changes[right].X),
                    Along(points[i].Y, points[left].Y, points[right].Y, changes[left].Y, changes[right].Y));
            }
            left = right;
        } while (left != anchor);
    }
    private static float Along(float x, float a, float b, float da, float db)
    {
        if (a == b) return da == db ? da : 0;
        if (a > b) { (a, b) = (b, a); (da, db) = (db, da); }
        return x <= a ? da : x >= b ? db : da + (db - da) * ((x - a) / (b - a));
    }

    private float? MetricDelta(FontTable variation, int mapOffset, int glyph)
    {
        if (variation.Empty) return null;
        int map = variation.U32(mapOffset);
        if (map == 0 && mapOffset != 8) return null;
        var (outer, inner) = map == 0 ? (0, glyph) : DeltaIndex(variation.Slice(map), glyph);
        return ItemDelta(variation.Slice(variation.U32(4)), outer, inner);
    }

    private static (int Outer, int Inner) DeltaIndex(FontTable indices, int glyph)
    {
        int entryFormat = indices.U8(1), size = 1 + ((entryFormat >> 4) & 3), bits = 1 + (entryFormat & 15);
        int count = indices.U8(0) == 0 ? indices.U16(2) : indices.U32(2);
        if (count == 0) return (0, 0);
        int cursor = (indices.U8(0) == 0 ? 4 : 6) + size * Math.Min(count - 1, glyph);
        uint entry = 0;
        for (int i = 0; i < size; i++) entry = (entry << 8) | (uint)indices.U8(cursor++);
        return ((int)(entry >> bits), (int)(entry & ((1u << bits) - 1)));
    }

    private float ItemDelta(FontTable store, int outer, int inner) => ItemDelta(store, outer, inner, coordinates);

    internal static float ItemDelta(FontTable store, int outer, int inner, ReadOnlySpan<float> coordinates)
    {
        if (store.Empty || store.U16(0) != 1 || outer >= store.U16(6)) return 0;
        var items = store.Slice(store.U32(8 + 4 * outer));
        if (inner >= items.U16(0)) return 0;
        var regions = store.Slice(store.U32(2));
        if (regions.U16(0) != coordinates.Length) return 0;
        int columns = items.U16(4), words = items.U16(2) & 0x7fff;
        bool wide = (items.U16(2) & 0x8000) != 0;
        int at = 6 + columns * 2 + inner * (words + columns) * (wide ? 2 : 1);
        float sum = 0;
        for (int c = 0; c < columns; c++)
        {
            int bytes = (c < words ? 2 : 1) * (wide ? 2 : 1);
            int delta = bytes switch { 4 => unchecked((int)items.Tag(at)), 2 => items.I16(at), _ => (sbyte)items.U8(at) };
            at += bytes;
            int row = 4 + items.U16(6 + 2 * c) * coordinates.Length * 6;
            float factor = 1;
            for (int a = 0; a < coordinates.Length; a++, row += 6)
                factor *= Factor(BclCompat.ReadAt(coordinates,a), F2(regions, row), F2(regions, row + 2), F2(regions, row + 4));
            sum += factor * delta;
        }
        return sum;
    }
}
