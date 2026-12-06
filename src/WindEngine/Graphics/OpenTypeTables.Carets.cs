namespace WindEngine;

internal sealed partial class OpenTypeTables
{
    internal float[] CaretStops(int glyph, int count, float origin, float scale, float ppem, float left, float right)
    {
        var gdef = this["GDEF"];
        if (gdef.Empty) return null;
        var list = gdef.Offset(8);
        if (list.Empty) return null;
        int index = list.Offset(0).Coverage(glyph);
        if ((uint)index >= (uint)list.U16(2)) return null;
        var ligature = list.Offset(4 + index * 2);
        if (ligature.U16(0) != count) return null;
        float[] stops = new float[count + 2];
        stops[0] = left;
        stops[^1] = right;
        for (int i = 0; i < count; i++)
        {
            var caret = ligature.Offset(2 + i * 2);
            float? value = caret.U16(0) switch
            {
                1 => caret.I16(2) * scale,
                2 => PointX(glyph, caret.U16(2)) * scale,
                3 => (caret.I16(2) + LayoutDelta(caret.Offset(4), ppem)) * scale,
                _ => null
            };
            if (!value.HasValue || origin + value <= left || origin + value >= right) return null;
            stops[i + 1] = origin + value.Value;
        }
        Array.Sort(stops, 1, count);
        return stops;
    }

    private float? PointX(int glyph, int point)
    {
        var loca = this["loca"];
        if (loca.Empty) return null;
        bool wide = this["head"].I16(50) == 1;
        int Offset(int id) => wide ? loca.U32(id * 4) : loca.U16(id * 2) * 2;
        int at = Offset(glyph);
        if (at == Offset(glyph + 1)) return null;
        var outline = this["glyf"].Slice(at);
        int contours = outline.I16(0);
        if (contours <= 0) return null;
        int count = outline.U16(8 + 2 * contours) + 1;
        if (point >= count) return null;
        var points = new Vector2[count];
        FontVariations.ReadSimplePoints(outline, 10 + 2 * contours, new byte[count], points);
        return points[point].X;
    }

    internal float LayoutDelta(FontTable device, float pixelsPerEm)
    {
        if (device.Empty) return 0;
        int format = device.U16(4);
        if (format == 0x8000)
        {
            var gdef = this["GDEF"];
            if (gdef.Length < 18 || gdef.Tag(0) < 0x00010003 || gdef.U32(14) == 0) return 0;
            return FontVariations.ItemDelta(gdef.Slice(gdef.U32(14)), device.U16(0), device.U16(2), Coordinates.Span);
        }
        int ppem = (int)MathF.Round(pixelsPerEm);
        if (format is < 1 or > 3 || ppem <= 0 || ppem < device.U16(0) || ppem > device.U16(2)) return 0;
        int bits = 1 << format, index = ppem - device.U16(0), perWord = 16 / bits;
        int word = device.U16(6 + index / perWord * 2);
        int value = word >> (16 - (index % perWord + 1) * bits) & ((1 << bits) - 1);
        int pixels = value >= 1 << (bits - 1) ? value - (1 << bits) : value;
        return pixels * this["head"].U16(18) / pixelsPerEm;
    }
}
