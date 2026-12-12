using static StbTrueTypeSharp.StbTrueType;

namespace WindEngine.Fonts.OpenType;

// Resolve positioned and transformed TrueType components before rasterizing their contours.
internal sealed class TrueTypeCompositeOutlines(FontTable glyf, FontTable loca, bool wide, int glyphCount,
    Func<int, FontTable, TrueTypePhantomPoints> readPhantoms)
{
    private const int MaxDepth = 32;
    internal sealed record Outline(Vector2[] Points, byte[] Flags, int[] Contours, TrueTypePhantomPoints Phantoms);

    private Dictionary<int, bool> needsResolution;

    private FontTable Glyph(int id)
    {
        if ((uint)id >= (uint)glyphCount) throw new InvalidDataException("Invalid TrueType component glyph ID.");
        int Offset(int index) => wide ? loca.U32(4 * index) : 2 * loca.U16(2 * index);
        int start = Offset(id), end = Offset(id + 1);
        if (end < start || end > glyf.Length || end != start && end - start < 10)
            throw new InvalidDataException("Invalid TrueType glyph offset.");
        return new(glyf.Bytes.Slice(start, end - start));
    }

    internal stbtt_vertex[] CompositeShape(int glyph)
    {
        if (!NeedsResolution(glyph, 0)) return null;
        var outline = Resolve(glyph, []);
        var vertices = new List<stbtt_vertex>(outline.Points.Length + 2 * outline.Contours.Length);
        int first = 0;
        foreach (int last in outline.Contours)
        {
            AddContour(outline, first, last, vertices);
            first = last + 1;
        }
        return vertices.ToArray();
    }

    private bool NeedsResolution(int glyph, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Composite glyph nesting too deep.");
        var source = Glyph(glyph);
        if (source.Empty || source.I16(0) >= 0) return false;
        if ((needsResolution ??= []).TryGetValue(glyph, out bool found)) return found;
        int cursor = 10;
        TrueTypeComponent component;
        do
        {
            component = TrueTypeComponent.Read(source, ref cursor);
            if (!component.UsesOffsets || !component.Transform.IsEmpty || NeedsResolution(component.Glyph, depth + 1))
                return needsResolution[glyph] = true;
        } while (component.HasMore);
        return needsResolution[glyph] = false;
    }

    internal Outline Resolve(int glyph, Dictionary<int, Outline> cache, int depth = 0)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Composite glyph nesting too deep.");
        if (cache.TryGetValue(glyph, out var known)) return known;
        var source = Glyph(glyph);
        int contourCount = source.Empty ? 0 : source.I16(0);
        var phantoms = readPhantoms(glyph, source);
        if (contourCount == 0) return cache[glyph] = new([], [], [], phantoms);
        if (contourCount > 0) return cache[glyph] = ReadSimple(source, contourCount, phantoms);
        var parts = new List<(TrueTypeComponent Component, Outline Child)>();
        int cursor = 10, pointCount = 0, totalContours = 0;
        TrueTypeComponent component;
        do
        {
            component = TrueTypeComponent.Read(source, ref cursor);
            if (parts.Count == 0 && !component.UsesOffsets)
                throw new InvalidDataException("Invalid TrueType composite point attachment.");
            var child = Resolve(component.Glyph, cache, depth + 1);
            pointCount += child.Points.Length;
            if (pointCount > ushort.MaxValue) throw new InvalidDataException("Composite glyph point limit exceeded.");
            totalContours += child.Contours.Length;
            parts.Add((component, child));
        } while (component.HasMore);

        // Parent phantom indices follow the entire outline, even during assembly.
        var points = new Vector2[pointCount];
        var flags = new byte[pointCount];
        var contours = new int[totalContours];
        int pointIndex = 0, contourIndex = 0;
        foreach (var (part, child) in parts)
        {
            var transform = part.Matrix();
            var offset = part.Translation(points, pointIndex, phantoms, child, transform);
            foreach (int end in child.Contours) contours[contourIndex++] = pointIndex + end;
            child.Flags.CopyTo(flags, pointIndex);
            foreach (var point in child.Points) points[pointIndex++] = TrueTypeComponent.Apply(transform, point) + offset;
            // Later components see the selected child's metrics in its own coordinates.
            if (part.UsesMyMetrics) phantoms = child.Phantoms;
        }
        return cache[glyph] = new(points, flags, contours, phantoms);
    }

    private static Outline ReadSimple(FontTable source, int contourCount, TrueTypePhantomPoints phantoms)
    {
        int cursor = 10 + 2 * contourCount;
        if (cursor > source.Length - 2) throw new InvalidDataException("Truncated TrueType contour endpoints.");
        var endpoints = new int[contourCount];
        int previous = -1;
        for (int i = 0; i < endpoints.Length; i++)
        {
            int point = source.U16(10 + 2 * i);
            if (point <= previous) throw new InvalidDataException("Invalid TrueType contour endpoint.");
            previous = endpoints[i] = point;
        }
        var points = new Vector2[previous + 1];
        var flags = new byte[points.Length];
        FontVariations.ReadSimplePoints(source, cursor, flags, points);
        return new(points, flags, endpoints, phantoms);
    }

    private static void AddContour(Outline outline, int first, int last, List<stbtt_vertex> vertices)
    {
        const byte Move = 1, Line = 2, Curve = 3;
        bool OnCurve(int index) => (outline.Flags[index] & 1) != 0;
        Vector2 Point(int index) => new(MathF.Floor(outline.Points[index].X + .5f), MathF.Floor(outline.Points[index].Y + .5f));
        static Vector2 Middle(Vector2 a, Vector2 b) => new(MathF.Floor((a.X + b.X) * .5f), MathF.Floor((a.Y + b.Y) * .5f));
        void Add(byte type, Vector2 point, Vector2 control = default) => vertices.Add(new()
        {
            type = type,
            x = checked((short)point.X), y = checked((short)point.Y),
            cx = checked((short)control.X), cy = checked((short)control.Y)
        });
        Vector2 start = OnCurve(first) ? Point(first++) : OnCurve(last) ? Point(last--) : Middle(Point(first), Point(last));
        Add(Move, start);
        Vector2? pending = null;
        for (int i = first; i <= last; i++)
        {
            var point = Point(i);
            if (OnCurve(i))
            {
                if (pending is { } control) Add(Curve, point, control);
                else Add(Line, point);
                pending = null;
            }
            else
            {
                if (pending is { } control) Add(Curve, Middle(control, point), control);
                pending = point;
            }
        }
        if (pending is { } end) Add(Curve, start, end);
        else Add(Line, start);
    }
}
