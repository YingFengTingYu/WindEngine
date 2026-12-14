using WindEngine.Graphics.Drawing;
using WindEngine.Fonts.OpenType;
using WindEngine.Fonts.Rasterization;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using Matrix = System.Numerics.Matrix3x2;

namespace WindEngine.Fonts.ColorGlyphs;

internal sealed partial class ColorGlyphPaint : IFontGlyphPaint
{
    private readonly record struct Box(V2 Min, V2 Max)
    {
        internal static Box Infinite => new(new(float.NegativeInfinity), new(float.PositiveInfinity));
        internal static Box Union(Box a, Box b) => new(V2.Min(a.Min, b.Min), V2.Max(a.Max, b.Max));
        internal static Box Intersect(Box a, Box b) => new(V2.Max(a.Min, b.Min), V2.Min(a.Max, b.Max));
        internal bool Contains(V2 p) => p.X >= Min.X && p.Y >= Min.Y && p.X <= Max.X && p.Y <= Max.Y;
        internal Box Transform(Matrix m)
        {
            if (this == Infinite) return this;
            var a = V2.Transform(Min, m); var b = V2.Transform(Max, m);
            var c = V2.Transform(new V2(Min.X, Max.Y), m); var d = V2.Transform(new V2(Max.X, Min.Y), m);
            return new(V2.Min(V2.Min(a, b), V2.Min(c, d)), V2.Max(V2.Max(a, b), V2.Max(c, d)));
        }
    }
    private sealed record Node(Box Bounds, Func<Canvas, V2, V4> Sample);
    private sealed class Canvas(Color foreground)
    {
        internal readonly Color Foreground = foreground;
        private readonly Dictionary<GlyphMetrics, byte[]> masks = [];
        internal float Coverage(GlyphMetrics glyph, V2 p)
        {
            float x = p.X * glyph.Scale - glyph.X - .5f, y = -p.Y * glyph.Scale - glyph.Y - .5f;
            if (x <= -1 || y <= -1 || x >= glyph.Width || y >= glyph.Height) return 0;
            if (!masks.TryGetValue(glyph, out var mask))
            {
                mask = new byte[checked(glyph.Width * glyph.Height)];
                glyph.Face.Rasterize(glyph, mask, glyph.Width, 0);
                masks.Add(glyph, mask);
            }
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            int Pixel(int u, int v) => (uint)u < glyph.Width && (uint)v < glyph.Height ? mask[v * glyph.Width + u] : 0;
            return BclCompat.Lerp(BclCompat.Lerp(Pixel(ix, iy), Pixel(ix + 1, iy), x - ix),
                BclCompat.Lerp(Pixel(ix, iy + 1), Pixel(ix + 1, iy + 1), x - ix), y - iy) / 255f;
        }
    }
    private readonly FontFace face;
    private readonly float pixels;
    private readonly FontTable colr;
    private readonly Node root;
    // All paint slices end at the end of COLR; their length uniquely identifies their offset.
    private Dictionary<int, (Node Node, int Work, int Height)> parsed = [];
    private int[] heights = new int[65];
    private int work;
    public bool UsesForeground { get; private set; }
    private ColorGlyphPaint(FontFace face, float pixels, int glyph, FontTable paint)
    {
        this.face = face;
        this.pixels = pixels;
        colr = face.Tables["COLR"];
        root = Clip(glyph, Read(paint, 0));
        parsed = null;
        heights = null;
    }
    internal static FontTable Root(FontTable colr, int glyph)
    {
        if (colr.Length < 34 || colr.U16(0) != 1 || colr.U32(14) == 0) return default;
        var bases = colr.Slice(colr.U32(14));
        int lo = 0, hi = bases.U32(0);
        while (lo < hi)
        {
            int mid = (lo + hi) / 2, at = 4 + 6 * mid, id = bases.U16(at);
            if (glyph < id) hi = mid;
            else if (glyph > id) lo = mid + 1;
            else return bases.Slice(bases.U32(at + 2));
        }
        return default;
    }
    internal static GlyphMetrics Metrics(FontFace face, float pixels, int glyph, float scale, FontTable table)
    {
        var paint = new ColorGlyphPaint(face, pixels, glyph, table);
        var bounds = paint.root.Bounds;
        if (bounds == Box.Infinite) throw new InvalidDataException("Unbounded COLR glyph.");
        int x = checked((int)MathF.Floor(bounds.Min.X * scale)), y = checked((int)MathF.Floor(-bounds.Max.Y * scale));
        int w = checked((int)MathF.Ceiling(bounds.Max.X * scale) - x), h = checked((int)MathF.Ceiling(-bounds.Min.Y * scale) - y);
        return new(face, glyph, pixels, scale, face.Tables.Advance(glyph) * scale, x, y, Math.Max(0, w), Math.Max(0, h), Paint: paint);
    }
    public void Render(in GlyphMetrics glyph, Span<byte> output, int padding, Color foreground)
    {
        var canvas = new Canvas(foreground);
        output.Clear();
        for (int y = 0; y < glyph.Height; y++)
        {
            int at = 4 * ((y + padding) * (glyph.Width + 2 * padding) + padding);
            for (int x = 0; x < glyph.Width; x++, at += 4)
            {
                var p = new V2((x + glyph.X + .5f) / glyph.Scale, -(y + glyph.Y + .5f) / glyph.Scale);
                V4 c = V4.Clamp(root.Sample(canvas, p), V4.Zero, V4.One);
                output[at] = Encode(c.X, c.W); output[at + 1] = Encode(c.Y, c.W);
                output[at + 2] = Encode(c.Z, c.W); output[at + 3] = (byte)MathF.Round(c.W * 255);
            }
        }
    }
    private static FontTable Child(FontTable t, int at) => t.Slice(t.U8(at) << 16 | t.U16(at + 1));
    private static float F2(FontTable t, int at) => t.I16(at) / 16384f;
    private static V2 Point(FontTable t, int at) => new(t.I16(at), t.I16(at + 2));
    private Node Clip(int glyph, Node node)
    {
        if (colr.U32(22) == 0) return node;
        var clips = colr.Slice(colr.U32(22));
        for (int i = 0; i < clips.U32(1); i++)
        {
            int at = 5 + 7 * i;
            if (glyph < clips.U16(at)) break;
            if (glyph > clips.U16(at + 2)) continue;
            var box = Child(clips, at + 4);
            Box bounds = new(Point(box, 1), Point(box, 5));
            return new(Box.Intersect(bounds, node.Bounds), (c, p) => bounds.Contains(p) ? node.Sample(c, p) : V4.Zero);
        }
        return node;
    }
    private Node Read(FontTable t, int depth)
    {
        if (depth > 64 || t.Empty) throw new InvalidDataException("Invalid COLR paint reference or depth.");
        if (!parsed.TryGetValue(t.Length, out var entry))
        {
            if (parsed.Count >= 4096) throw new InvalidDataException("Too many distinct COLR paint nodes.");
            parsed.Add(t.Length, default);
            int before = work;
            work++;
            heights[depth] = 0;
            var node = ReadNode(t, depth);
            entry = (node, work - before, heights[depth]);
            parsed[t.Length] = entry;
        }
        else
        {
            if (entry.Node == null || depth + entry.Height > 64) throw new InvalidDataException("Invalid COLR paint cycle or depth.");
            work += entry.Work;
        }
        // Sampling still follows each transformed instance. Bound that work independently of compilation.
        if (work > 65536) throw new InvalidDataException("COLR paint expansion limit exceeded.");
        if (depth > 0) heights[depth - 1] = Math.Max(heights[depth - 1], entry.Height + 1);
        return entry.Node;
    }

    private Node ReadNode(FontTable t, int depth)
    {
        int format = t.U8(0);
        if (format == 1)
        {
            var list = colr.Slice(colr.U32(18));
            int first = t.U32(2), count = t.U8(1);
            if (first > list.U32(0) - count) throw new InvalidDataException("Invalid COLR layer range.");
            var layers = new Node[count];
            for (int i = 0; i < count; i++) layers[i] = Read(list.Slice(list.U32(4 + 4 * (first + i))), depth + 1);
            return new(count == 0 ? default : layers.Select(n => n.Bounds).Aggregate(Box.Union), (c, p) =>
            {
                V4 color = default;
                foreach (var layer in layers) if (layer.Bounds.Contains(p)) color = Over(layer.Sample(c, p), color);
                return color;
            });
        }
        if (format is 2 or 3)
        {
            var color = Palette(t.U16(1), F2(t, 3));
            return new(Box.Infinite, (c, _) => color(c));
        }
        if (format is >= 4 and <= 9) return Gradient(t, format);
        if (format == 10)
        {
            var glyph = face.GetMetrics(t.U16(4), pixels, GlyphPresentation.Outline);
            var bounds = new Box(new(glyph.X / glyph.Scale, -(glyph.Y + glyph.Height) / glyph.Scale),
                new((glyph.X + glyph.Width) / glyph.Scale, -glyph.Y / glyph.Scale));
            var fill = Read(Child(t, 1), depth + 1);
            return new(Box.Intersect(fill.Bounds, bounds), (c, p) => fill.Sample(c, p) * c.Coverage(glyph, p));
        }
        if (format == 11)
        {
            int glyph = t.U16(1);
            return Clip(glyph, Read(Root(colr, glyph), depth + 1));
        }
        if (format is >= 12 and <= 31)
        {
            var m = Transform(t, format & ~1);
            if (!Matrix.Invert(m, out var inverse)) return new(default, (_, _) => default);
            var child = Read(Child(t, 1), depth + 1);
            return new(child.Bounds.Transform(m), (c, p) => child.Sample(c, V2.Transform(p, inverse)));
        }
        if (format == 32)
        {
            var src = Read(Child(t, 1), depth + 1); var dest = Read(Child(t, 5), depth + 1);
            int mode = t.U8(4);
            var bounds = mode switch { 0 => default, 1 or 7 or 10 => src.Bounds, 2 or 8 or 9 => dest.Bounds,
                5 or 6 => Box.Intersect(src.Bounds, dest.Bounds), _ => Box.Union(src.Bounds, dest.Bounds) };
            return new(bounds, (c, p) => Composite(src.Sample(c, p), dest.Sample(c, p), mode));
        }
        throw new InvalidDataException($"Unknown COLR paint format {format}.");
    }
    private static Matrix Transform(FontTable t, int format)
    {
        if (format == 12)
        {
            var m = Child(t, 4);
            float Fixed(int at) => unchecked((int)m.Tag(at)) / 65536f;
            return new(Fixed(0), Fixed(4), Fixed(8), Fixed(12), Fixed(16), Fixed(20));
        }
        if (format == 14) return Matrix.CreateTranslation(Point(t, 4));
        if (format is 16 or 18) return Matrix.CreateScale(F2(t, 4), F2(t, 6), format == 18 ? Point(t, 8) : default);
        if (format is 20 or 22) return Matrix.CreateScale(F2(t, 4), format == 22 ? Point(t, 6) : default);
        if (format is 24 or 26) return Matrix.CreateRotation(F2(t, 4) * MathF.PI, format == 26 ? Point(t, 6) : default);
        return Matrix.CreateSkew(-F2(t, 4) * MathF.PI, F2(t, 6) * MathF.PI, format == 30 ? Point(t, 8) : default);
    }
    private Func<Canvas, V4> Palette(int index, float opacity)
    {
        opacity = Math.Clamp(opacity, 0, 1);
        if (index == 65535)
        {
            UsesForeground = true;
            return c => new V4(Linear[c.Foreground.Red], Linear[c.Foreground.Green], Linear[c.Foreground.Blue], 1) * opacity;
        }
        var color = face.Tables.PaletteEntry(index) ?? throw new InvalidDataException("Invalid COLR palette index.");
        var rgba = new V4(Linear[color.Red], Linear[color.Green], Linear[color.Blue], 1) * (opacity * color.Alpha / 255f);
        return _ => rgba;
    }
    private static V4 Over(V4 s, V4 d) => s + d * (1 - s.W);
}
