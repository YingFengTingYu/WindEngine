namespace WindEngine;

internal sealed partial class FontVariations
{
    private readonly Dictionary<int, List<TrueTypeComponent>> compounds = [];
    private readonly Dictionary<int, Vector2[]> outlines = [];

    private void WriteGlyph(int id, FontTable source, Stream output, ref (int Advance, int Bearing) h, ref (int Advance, int Bearing) v)
    {
        int n = source.Empty ? 0 : source.I16(0), cursor = 10;
        int[] contours = n > 0 ? new int[n] : [];
        for (int i = 0; i < n; i++, cursor += 2) contours[i] = source.U16(cursor);
        int count = n > 0 ? contours[^1] + 1 : 0;
        var parts = new List<TrueTypeComponent>();
        if (n < 0)
        {
            TrueTypeComponent part;
            do
            {
                part = TrueTypeComponent.Read(source, ref cursor);
                parts.Add(part);
            } while (part.HasMore);
            count = parts.Count;
        }
        var points = new Vector2[count + 4];
        var pointFlags = new byte[n >= 0 ? count : 0];
        if (n > 0)
        {
            ReadSimplePoints(source, cursor, pointFlags, points);
        }
        int oldMinX = source.Empty ? 0 : source.I16(2), oldMaxY = source.Empty ? 0 : source.I16(8);
        points[count].X = oldMinX - h.Bearing;
        points[count + 1].X = points[count].X + h.Advance;
        points[count + 2].Y = oldMaxY + v.Bearing;
        points[count + 3].Y = points[count + 2].Y - v.Advance;
        var delta = Deltas(id, points, contours);
        int minX = oldMinX, maxY = oldMaxY;
        if (n > 0)
        {
            var outline = points[..count];
            for (int i = 0; i < count; i++)
                outline[i] = new(Round(points[i].X + delta[i].X), Round(points[i].Y + delta[i].Y));
            outlines.Add(id, outline);
            minX = (int)outline.Min(p => p.X);
            maxY = (int)outline.Max(p => p.Y);
            Word(output, n); Word(output, minX); Word(output, (int)outline.Min(p => p.Y));
            Word(output, (int)outline.Max(p => p.X)); Word(output, maxY);
            foreach (int end in contours) Word(output, end);
            Word(output, 0);
            foreach (byte flag in pointFlags) output.WriteByte((byte)(flag & 0x41));
            for (int axis = 0; axis < 2; axis++)
            {
                int last = 0;
                foreach (var point in outline)
                {
                    int value = (int)(axis == 0 ? point.X : point.Y);
                    Word(output, value - last);
                    last = value;
                }
            }
        }
        else if (n < 0)
        {
            output.Write(source.Bytes.Span[..10]);
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                int flags = (part.Flags | 1) & ~256; // canonical word arguments, strip bytecode
                if (part.UsesOffsets)
                    parts[i] = part = part with { X = part.X + Round(delta[i].X), Y = part.Y + Round(delta[i].Y) };
                Word(output, flags); Word(output, part.Glyph); Word(output, part.X); Word(output, part.Y);
                output.Write(part.Transform.Span);
            }
            compounds.Add(id, parts);
        }
        var hvar = tables["HVAR"];
        h = (h.Advance + Round(MetricDelta(hvar, 8, id) ?? delta[count + 1].X - delta[count].X),
            h.Bearing + Round(MetricDelta(hvar, 12, id) ?? minX - oldMinX - delta[count].X));
        var vvar = tables["VVAR"];
        v = (v.Advance + Round(MetricDelta(vvar, 8, id) ?? delta[count + 2].Y - delta[count + 3].Y),
            v.Bearing + Round(MetricDelta(vvar, 12, id) ?? oldMaxY - maxY + delta[count + 2].Y));
    }

    internal static void ReadSimplePoints(FontTable source, int cursor, byte[] pointFlags, Vector2[] points)
    {
        try { ReadPoints(source, cursor, pointFlags, points); }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("Truncated TrueType contour points.", ex);
        }
    }

    private static void ReadPoints(FontTable source, int cursor, byte[] pointFlags, Vector2[] points)
    {
        int count = pointFlags.Length;
        cursor += 2 + source.U16(cursor);
        for (int i = 0; i < count;)
        {
            int flag = source.U8(cursor++);
            int run = (flag & 8) != 0 ? 1 + source.U8(cursor++) : 1;
            if (run > count - i) throw new InvalidDataException("Invalid TrueType point flag repeat.");
            Array.Fill(pointFlags, (byte)flag, i, run);
            i += run;
        }
        for (int axis = 0; axis < 2; axis++)
        {
            int coordinate = 0, shortBit = 2 << axis, sameBit = 16 << axis;
            for (int i = 0; i < count; i++)
            {
                int flag = pointFlags[i];
                if ((flag & shortBit) != 0) coordinate += ((flag & sameBit) == 0 ? -1 : 1) * source.U8(cursor++);
                else if ((flag & sameBit) == 0) { coordinate += source.I16(cursor); cursor += 2; }
                if (axis == 0) points[i].X = coordinate;
                else points[i].Y = coordinate;
            }
        }
    }

    private Vector2[] CompoundPoints(int id, int depth)
    {
        if (outlines.TryGetValue(id, out var cached)) return cached;
        if (!compounds.TryGetValue(id, out var parts)) return [];
        if (depth > 32) throw new InvalidDataException("Composite glyph nesting too deep.");
        var points = new List<Vector2>();
        foreach (var part in parts)
        {
            if ((uint)part.Glyph >= (uint)tables["maxp"].U16(4))
                throw new InvalidDataException("Invalid TrueType component glyph ID.");
            var child = CompoundPoints(part.Glyph, depth + 1);
            var transform = part.Matrix();
            var offset = part.Translation(points, child, transform);
            if (points.Count + child.Length > ushort.MaxValue) throw new InvalidDataException("Composite glyph point limit exceeded.");
            foreach (var point in child) points.Add(TrueTypeComponent.Apply(transform, point) + offset);
        }
        return outlines[id] = points.ToArray();
    }

    private void UpdateBounds(byte[] glyf, byte[] loca, byte[] head, byte[] hmtx, byte[] vmtx)
    {
        int xmin = short.MaxValue, ymin = short.MaxValue, xmax = short.MinValue, ymax = short.MinValue;
        var offsets = new FontTable(loca);
        for (int i = 0; i + 1 < loca.Length / 4; i++)
        {
            int at = offsets.U32(i * 4);
            if (at == offsets.U32(i * 4 + 4)) continue;
            var glyph = new FontTable(glyf.AsMemory(at));
            if (compounds.ContainsKey(i))
            {
                var points = CompoundPoints(i, 0);
                if (points.Length > 0)
                {
                    int min = (int)MathF.Floor(points.Min(p => p.X)), max = (int)MathF.Ceiling(points.Max(p => p.Y));
                    if (MetricDelta(tables["HVAR"], 12, i) == null)
                        I16(hmtx, 4 * i + 2, new FontTable(hmtx).I16(4 * i + 2) + min - glyph.I16(2));
                    if (vmtx != null && MetricDelta(tables["VVAR"], 12, i) == null)
                        I16(vmtx, 4 * i + 2, new FontTable(vmtx).I16(4 * i + 2) + glyph.I16(8) - max);
                    I16(glyf, at + 2, min); I16(glyf, at + 4, (int)MathF.Floor(points.Min(p => p.Y)));
                    I16(glyf, at + 6, (int)MathF.Ceiling(points.Max(p => p.X))); I16(glyf, at + 8, max);
                }
            }
            xmin = Math.Min(xmin, glyph.I16(2)); ymin = Math.Min(ymin, glyph.I16(4));
            xmax = Math.Max(xmax, glyph.I16(6)); ymax = Math.Max(ymax, glyph.I16(8));
        }
        if (xmin <= xmax)
        {
            I16(head, 36, xmin); I16(head, 38, ymin); I16(head, 40, xmax); I16(head, 42, ymax);
        }
    }
}
