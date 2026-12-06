using static StbTrueTypeSharp.StbTrueType;

namespace WindEngine;

// Resolve point-attached composites before passing their contours to the existing rasterizer.
internal sealed class TrueTypeCompositeOutlines(FontTable glyf, FontTable loca, bool wide, int glyphCount)
{
    private const int MaxDepth = 32;
    private sealed record Outline(Vector2[] Points, byte[] Flags, int[] Contours)
    {
        internal static readonly Outline Empty = new([], [], []);
    }

    private Dictionary<int, bool> attachments;

    private FontTable Glyph(int id)
    {
        if ((uint)id >= (uint)glyphCount) throw new InvalidDataException("Invalid TrueType component glyph ID.");
        int Offset(int index) => wide ? loca.U32(4 * index) : 2 * loca.U16(2 * index);
        int start = Offset(id), end = Offset(id + 1);
        if (end < start || end > glyf.Length || end != start && end - start < 10)
            throw new InvalidDataException("Invalid TrueType glyph offset.");
        return new(glyf.Bytes.Slice(start, end - start));
    }

    internal stbtt_vertex[] AttachedShape(int glyph)
    {
        if (!HasAttachments(glyph, 0)) return null;
        var outline = Resolve(glyph, 0, []);
        var vertices = new List<stbtt_vertex>(outline.Points.Length + 2 * outline.Contours.Length);
        int first = 0;
        foreach (int last in outline.Contours)
        {
            AddContour(outline, first, last, vertices);
            first = last + 1;
        }
        return vertices.ToArray();
    }

    private bool HasAttachments(int glyph, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Composite glyph nesting too deep.");
        var source = Glyph(glyph);
        if (source.Empty || source.I16(0) >= 0) return false;
        if ((attachments ??= []).TryGetValue(glyph, out bool found)) return found;
        int cursor = 10;
        TrueTypeComponent component;
        do
        {
            component = TrueTypeComponent.Read(source, ref cursor);
            if (!component.UsesOffsets || HasAttachments(component.Glyph, depth + 1))
                return attachments[glyph] = true;
        } while (component.HasMore);
        return attachments[glyph] = false;
    }

    private Outline Resolve(int glyph, int depth, Dictionary<int, Outline> cache)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Composite glyph nesting too deep.");
        if (cache.TryGetValue(glyph, out var known)) return known;
        var source = Glyph(glyph);
        int contourCount = source.Empty ? 0 : source.I16(0);
        if (contourCount == 0) return Outline.Empty;
        if (contourCount > 0) return cache[glyph] = ReadSimple(source, contourCount);
        var points = new List<Vector2>();
        var flags = new List<byte>();
        var contours = new List<int>();
        int cursor = 10;
        TrueTypeComponent component;
        do
        {
            component = TrueTypeComponent.Read(source, ref cursor);
            var child = Resolve(component.Glyph, depth + 1, cache);
            var transform = component.Matrix();
            var offset = component.Translation(points, child.Points, transform);
            if (points.Count + child.Points.Length > ushort.MaxValue)
                throw new InvalidDataException("Composite glyph point limit exceeded.");
            foreach (int end in child.Contours) contours.Add(points.Count + end);
            foreach (var point in child.Points) points.Add(TrueTypeComponent.Apply(transform, point) + offset);
            flags.AddRange(child.Flags);
        } while (component.HasMore);
        return cache[glyph] = new(points.ToArray(), flags.ToArray(), contours.ToArray());
    }

    private static Outline ReadSimple(FontTable source, int contourCount)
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
        return new(points, flags, endpoints);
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
