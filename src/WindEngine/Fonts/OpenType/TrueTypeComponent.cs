using System.Numerics;

namespace WindEngine.Fonts.OpenType;

internal readonly record struct TrueTypeComponent(int Flags, int Glyph, int X, int Y, ReadOnlyMemory<byte> Transform)
{
    internal bool UsesOffsets => (Flags & 2) != 0;
    internal bool HasMore => (Flags & 32) != 0;
    internal bool UsesMyMetrics => (Flags & 0x200) != 0;

    internal static TrueTypeComponent Read(FontTable source, ref int cursor)
    {
        if (cursor > source.Length - 6) throw new InvalidDataException("Truncated TrueType glyph component.");
        int flags = source.U16(cursor), glyph = source.U16(cursor + 2);
        cursor += 4;
        bool words = (flags & 1) != 0, offsets = (flags & 2) != 0;
        int transformSize = (flags & 128) != 0 ? 8 : (flags & 64) != 0 ? 4 : (flags & 8) != 0 ? 2 : 0;
        int argumentSize = words ? 2 : 1;
        if (cursor > source.Length - 2 * argumentSize - transformSize)
            throw new InvalidDataException("Truncated TrueType glyph component arguments.");
        int Arg(int at) => words ? (offsets ? source.I16(at) : source.U16(at)) : (offsets ? (sbyte)source.U8(at) : source.U8(at));
        int x = Arg(cursor), y = Arg(cursor + argumentSize);
        cursor += 2 * argumentSize;
        var transform = source.Bytes.Slice(cursor, transformSize);
        cursor += transformSize;
        return new(flags, glyph, x, y, transform);
    }

    internal Matrix3x2 Matrix()
    {
        var t = new FontTable(Transform);
        float Scale(int at) => t.I16(at) / 16384f;
        float xx = t.Length > 0 ? Scale(0) : 1;
        return t.Length == 8 ? new(xx, Scale(2), Scale(4), Scale(6), 0, 0) :
            new(xx, 0, 0, t.Length == 4 ? Scale(2) : xx, 0, 0);
    }

    internal Vector2 Translation(Vector2[] parent, int accumulated, TrueTypePhantomPoints parentPhantoms,
        TrueTypeCompositeOutlines.Outline child, Matrix3x2 transform)
    {
        if (UsesOffsets)
        {
            Vector2 offset = new(X, Y);
            return (Flags & 0x1800) == 0x800 ? Apply(transform, offset) : offset;
        }
        Vector2 parentPoint = X < accumulated ? parent[X] : parentPhantoms[X - parent.Length];
        Vector2 childPoint = Y < child.Points.Length ? child.Points[Y] : child.Phantoms[Y - child.Points.Length];
        return parentPoint - Apply(transform, childPoint);
    }

    internal static Vector2 Apply(Matrix3x2 transform, Vector2 p) =>
        new(p.X * transform.M11 + p.Y * transform.M21, p.X * transform.M12 + p.Y * transform.M22);
}
