using System.Globalization;
using System.Xml.Linq;
using Matrix = System.Numerics.Matrix3x2;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;

namespace WindEngine;

internal interface IFontGlyphPaint
{
    bool UsesForeground { get; }
    void Render(in StbGlyphMetrics glyph, Span<byte> output, int padding, Color foreground);
}

internal sealed partial class SvgGlyphPaint : IFontGlyphPaint
{
    private readonly record struct Bounds(V2 Min, V2 Max)
    {
        internal static Bounds Empty => new(new(float.PositiveInfinity), new(float.NegativeInfinity));
        internal bool HasArea => Max.X > Min.X && Max.Y > Min.Y;
        internal bool Contains(V2 p) => p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y;
        internal Bounds Union(Bounds b) => new(V2.Min(Min, b.Min), V2.Max(Max, b.Max));
        internal Bounds Intersect(Bounds b)
        {
            var box = new Bounds(V2.Max(Min, b.Min), V2.Min(Max, b.Max));
            return box.HasArea ? box : Empty;
        }
        internal Bounds Transform(Matrix m)
        {
            if (Min.X > Max.X || Min.Y > Max.Y) return Empty;
            var a = V2.Transform(Min, m); var b = V2.Transform(Max, m);
            var c = V2.Transform(new V2(Min.X, Max.Y), m); var d = V2.Transform(new V2(Max.X, Min.Y), m);
            return new(V2.Min(V2.Min(a, b), V2.Min(c, d)), V2.Max(V2.Max(a, b), V2.Max(c, d)));
        }
    }
    private sealed record Node(Bounds Box, Func<V2, V4, V4> Sample, Bounds? Unclipped = null, Bounds? Stroke = null)
    {
        internal Bounds Geometry => Unclipped ?? Box;
        internal Bounds StrokeGeometry => Stroke ?? Geometry;
    }
    private readonly record struct Space(Matrix ToFont, V2 Viewport, bool Clip = false);
    private sealed class Unsupported : Exception;
    private const int WorkLimit = 8192;
    private readonly Node root;
    private readonly V2 viewport;
    private readonly float pathTolerance;
    private readonly OpenTypeTables tables;
    public bool UsesForeground { get; private set; }

    internal static SvgGlyphPaint Create(XElement document, XElement selected, Dictionary<string, XElement> ids, int em, OpenTypeTables tables = null)
    {
        StyleSheet sheet = null;
        return Create(document, selected, ids, em, tables, ref sheet);
    }

    internal static SvgGlyphPaint Create(XElement document, XElement selected, Dictionary<string, XElement> ids, int em,
        OpenTypeTables tables, ref StyleSheet sheet)
    {
        try
        {
            var paint = new SvgGlyphPaint(document, selected, ids, em, tables, sheet ??= new(document));
            paint.styleSheet = null;
            paint.elementStyles = null;
            paint.selectorContext = null;
            return paint;
        }
        catch (Unsupported) { return null; }
    }

    private SvgGlyphPaint(XElement document, XElement selected, Dictionary<string, XElement> ids, int em, OpenTypeTables tables, StyleSheet sheet)
    {
        this.tables = tables;
        styleSheet = sheet;
        if (document.Name.LocalName != "svg") throw new Unsupported();
        var ancestors = new HashSet<XElement>();
        int work = 0;
        var transform = Viewport(document, em, out viewport) * Transform((string)document.Attribute("transform"));
        pathTolerance = em / 8192f;
        var documentStyle = InitialStyle;
        if (selected != document)
        {
            if (Property(document, "display") == "none") return;
            documentStyle = ReadStyle(document, documentStyle);
        }
        var selectedStyle = documentStyle;
        var parents = selected.Ancestors().Take(65).ToArray();
        if (parents.Length > 64) throw new Unsupported();
        for (int i = parents.Length - 2; i >= 0; i--)
            selectedStyle = ReadStyle(parents[i], selectedStyle);
        var space = new Space(transform, viewport);
        var node = Build(selected, selectedStyle, ids, ancestors, ref work, space,
            rootElement: selected == document);
        if (node != null && selected != document)
        {
            node = Clipped(node, document, ids, ancestors, ref work, space);
            node = Masked(node, document, documentStyle.Color, ids, ancestors, ref work, space);
            if (Property(document, "opacity") is { } opacity) node = WithOpacity(node, Opacity(opacity));
        }
        if (node != null) root = Transformed(node, transform);
    }

    private readonly record struct Style(string Fill, string Color, float FillOpacity, string FillRule, string Visibility = "visible",
        string ImageRendering = "auto", StrokeStyle Stroke = default);
    private static readonly Style InitialStyle = new("black", "currentColor", 1, "nonzero");

    private Style ReadStyle(XElement element, Style inherited, bool clip = false) => new(
        PaintProperty(element, "fill", inherited.Fill, InitialStyle.Fill),
        PaintProperty(element, "color", inherited.Color, InitialStyle.Color),
        InheritedValue(Property(element, "fill-opacity"), null, "1") is { } a ? Opacity(a) : inherited.FillOpacity,
        InheritedValue(Property(element, clip ? "clip-rule" : "fill-rule"), inherited.FillRule, InitialStyle.FillRule),
        InheritedValue(Property(element, "visibility"), inherited.Visibility, InitialStyle.Visibility),
        InheritedValue(Property(element, "image-rendering"), inherited.ImageRendering, InitialStyle.ImageRendering),
        clip ? default : ReadStroke(element, inherited.Stroke));

    private static string InheritedValue(string value, string inherited, string initial = null)
    {
        value = value?.Trim();
        if (value == null || value.Equals("inherit", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("unset", StringComparison.OrdinalIgnoreCase)) return inherited;
        return value.Equals("initial", StringComparison.OrdinalIgnoreCase) ? initial : value;
    }

    private string PaintProperty(XElement element, string name, string inherited, string initial = null)
    {
        string value = Property(element, name)?.Trim();
        if (value == null) return inherited;
        for (int depth = 0; value.StartsWith("var(", StringComparison.OrdinalIgnoreCase); depth++)
        {
            if (depth >= 32 || !value.EndsWith(')')) throw new Unsupported();
            var body = value.AsSpan(4, value.Length - 5);
            int comma = body.IndexOf(',');
            var key = (comma < 0 ? body : body[..comma]).Trim();
            if (key.StartsWith("--color", StringComparison.Ordinal) && key.Length > 7 && (key.Length == 8 || key[7] != '0') &&
                int.TryParse(key[7..], NumberStyles.None, CultureInfo.InvariantCulture, out int entry) && tables?.PaletteEntry(entry) is { } color)
                return $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}";
            if (comma < 0) return inherited;
            value = body[(comma + 1)..].Trim().ToString();
        }
        if (name == "color" && value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) return inherited;
        return InheritedValue(value, inherited, initial);
    }
    private static float Opacity(string value) => Math.Clamp(Length(value, 1), 0, 1);
    private static float Length(string value, float percent = 0)
    {
        if (value == null) return 0;
        var s = value.AsSpan().Trim();
        bool relative = s.EndsWith("%");
        if (relative) s = s[..^1];
        else if (s.EndsWith("px")) s = s[..^2];
        if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || !float.IsFinite(v)) throw new Unsupported();
        return relative ? v * percent / 100 : v;
    }

    private Node Build(XElement element, Style inherited, Dictionary<string, XElement> ids, HashSet<XElement> ancestors, ref int work,
        Space space, bool rootElement = false)
    {
        if (++work > WorkLimit || ancestors.Count >= 64 || !ancestors.Add(element)) throw new Unsupported();
        try
        {
            string name = element.Name.LocalName;
            bool maskDefinition = name == "mask" && rootElement;
            if (name is "defs" or "style" or "title" or "desc" or "metadata" or "linearGradient" or "radialGradient" or "pattern" or "filter" or "marker" ||
                name == "mask" && !maskDefinition ||
                name == "clipPath" && !space.Clip || name.StartsWith("animate", StringComparison.Ordinal) ||
                !maskDefinition && Property(element, "display") == "none") return null;
            if (!space.Clip && !maskDefinition && Property(element, "filter") is { } filter && filter != "none") throw new Unsupported();
            Style style = ReadStyle(element, inherited, space.Clip);
            var local = rootElement ? Matrix.Identity : Transform((string)element.Attribute("transform"));
            float N(string attribute) => Length((string)element.Attribute(attribute), attribute switch
            {
                "y" or "y1" or "y2" or "cy" or "height" or "ry" => space.Viewport.Y, "r" => space.Viewport.Length() / MathF.Sqrt(2), _ => space.Viewport.X
            });
            if (name == "use") local = Matrix.CreateTranslation(N("x"), N("y")) * local;
            space = space with { ToFont = local * space.ToFont };
            Node node;
            if (name is "g" or "svg" or "clipPath" or "mask")
            {
                var children = new List<Node>();
                foreach (var child in element.Elements())
                    if (Build(child, style, ids, ancestors, ref work, space) is { } paint) children.Add(paint);
                if (children.Count == 0) return null;
                node = new(children.Select(c => c.Box).Aggregate((a, b) => a.Union(b)), (p, foreground) =>
                {
                    V4 color = default;
                    foreach (var child in children)
                        if (child.Box.Contains(p))
                        {
                            var over = child.Sample(p, foreground);
                            color = over + color * (1 - over.W);
                        }
                    return color;
                }, children.Select(c => c.Geometry).Aggregate((a, b) => a.Union(b)),
                    children.Select(c => c.StrokeGeometry).Aggregate((a, b) => a.Union(b)));
            }
            else if (name == "image" && !space.Clip)
            {
                node = Image(element, style, space.Viewport);
            }
            else if (name == "use")
            {
                string reference = (string)element.Attribute("href") ?? (string)element.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
                if (reference == null || !reference.StartsWith('#') || !ids.TryGetValue(reference[1..], out var target)) throw new Unsupported();
                // The referenced subtree inherits from use, with its own selector ancestry.
                var previousScope = selectorScope;
                try
                {
                    selectorScope = target;
                    node = Build(target, style, ids, ancestors, ref work, space);
                }
                finally { selectorScope = previousScope; }
            }
            else
            {
                Func<V2, bool> inside;
                Bounds bounds;
                float widthOfStroke = space.Clip || style.Stroke.Paint is null or "none" ? 0 :
                    Length(style.Stroke.Width ?? "1", space.Viewport.Length() / MathF.Sqrt(2));
                var world = space.ToFont;
                float stretch = MathF.Sqrt(world.M11 * world.M11 + world.M12 * world.M12 + world.M21 * world.M21 + world.M22 * world.M22);
                float tolerance = pathTolerance / Math.Max(stretch, float.Epsilon);
                PathOutline outline = widthOfStroke > 0 ? new(tolerance, true) : null;
                if (name == "rect")
                {
                    var min = new V2(N("x"), N("y"));
                    float width = N("width"), height = N("height");
                    if (width <= 0 || height <= 0) return null;
                    bounds = new(min, min + new V2(width, height));
                    float rx = Math.Clamp(element.Attribute("rx") == null ? N("ry") : N("rx"), 0, width / 2);
                    float ry = Math.Clamp(element.Attribute("ry") == null ? N("rx") : N("ry"), 0, height / 2);
                    outline?.Rectangle(bounds, new(rx, ry));
                    inside = p =>
                    {
                        if (!bounds.Contains(p)) return false;
                        if (rx == 0 || ry == 0) return true;
                        var radius = new V2(rx, ry);
                        return ((p - V2.Clamp(p, bounds.Min + radius, bounds.Max - radius)) / radius).LengthSquared() <= 1;
                    };
                }
                else if (name is "circle" or "ellipse")
                {
                    var center = new V2(N("cx"), N("cy"));
                    var radius = name == "circle" ? new V2(N("r")) : new V2(N("rx"), N("ry"));
                    if (radius.X <= 0 || radius.Y <= 0) return null;
                    bounds = new(center - radius, center + radius);
                    outline?.Ellipse(center, radius);
                    inside = p => ((p - center) / radius).LengthSquared() <= 1;
                }
                else if (name is "path" or "polygon" or "polyline" or "line")
                {
                    outline ??= new(tolerance);
                    if (name == "line") outline.Segment(new(N("x1"), N("y1")), new(N("x2"), N("y2")));
                    else outline.Read((string)element.Attribute(name == "path" ? "d" : "points") ?? "", name != "path", name == "polygon");
                    bounds = outline.Box;
                    bool evenOdd = style.FillRule == "evenodd";
                    inside = p => outline.Contains(p, evenOdd);
                }
                else throw new Unsupported();
                if (style.Visibility is "hidden" or "collapse" || !space.Clip && style.Fill == "none")
                    node = new(Bounds.Empty, (_, _) => default, bounds);
                else if (space.Clip) node = new(bounds, (p, _) => inside(p) ? V4.One : default);
                else
                {
                    var fill = Brush(style, bounds, ids);
                    node = new(bounds, (p, foreground) => inside(p) ? fill(p, foreground) * style.FillOpacity : default);
                }
                if (widthOfStroke > 0 && style.Visibility is not ("hidden" or "collapse"))
                    node = WithStroke(node, outline, widthOfStroke, style, bounds, ids, space.Viewport, (string)element.Attribute("pathLength"));
            }
            if (node == null || maskDefinition) return node;
            node = Clipped(node, element, ids, ancestors, ref work, space);
            if (!space.Clip)
            {
                node = Masked(node, element, style.Color, ids, ancestors, ref work, space);
                if (Property(element, "opacity") is { } opacity) node = WithOpacity(node, Opacity(opacity));
            }
            return Transformed(node, local);
        }
        finally { ancestors.Remove(element); }
    }

    private static Node WithOpacity(Node content, float opacity) => content with { Sample = (p, color) => content.Sample(p, color) * opacity };
    private static V4 ParseColor(string value)
    {
        if (value.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || value.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
            return Rgb(value);
        if (value.StartsWith('#'))
        {
            string hex = value[1..];
            if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length == 6) hex += "ff";
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint color)) throw new Unsupported();
            return new V4(color >> 24, color >> 16 & 255, color >> 8 & 255, color & 255) / 255;
        }
        if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return default;
        var named = System.Drawing.Color.FromName(value.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
        if (!named.IsKnownColor || named.IsSystemColor) throw new Unsupported();
        return new V4(named.R, named.G, named.B, named.A) / 255;
    }

    private static V4 Rgb(string value)
    {
        if (!value.EndsWith(')')) throw new Unsupported();
        string body = value[(value.IndexOf('(') + 1)..^1];
        string[] channels;
        string alpha = null;
        if (body.Contains(','))
        {
            channels = body.Split(',', StringSplitOptions.TrimEntries);
            if (channels.Length is not (3 or 4)) throw new Unsupported();
            if (channels.Length == 4) alpha = channels[3];
        }
        else
        {
            var parts = body.Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length > 2) throw new Unsupported();
            if (parts.Length == 2) alpha = parts[1];
            channels = parts[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (channels.Length != 3) throw new Unsupported();
        }
        static float Channel(ReadOnlySpan<char> token, int unit)
        {
            if (token.EndsWith("%")) { token = token[..^1]; unit = 100; }
            if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number)) throw new Unsupported();
            return Math.Clamp(number / unit, 0, 1);
        }
        return new(Channel(channels[0], 255), Channel(channels[1], 255), Channel(channels[2], 255), alpha == null ? 1 : Channel(alpha, 1));
    }

    private static Node Transformed(Node node, Matrix transform)
    {
        if (transform.IsIdentity) return node;
        if (!Matrix.Invert(transform, out var inverse)) return null;
        return new(node.Box.Transform(transform), (p, color) => node.Sample(V2.Transform(p, inverse), color),
            node.Unclipped?.Transform(transform), node.Stroke?.Transform(transform));
    }

    private static Matrix Viewport(XElement root, int em, out V2 viewport)
    {
        float w = root.Attribute("width") is { } width ? Length(width.Value, em) : em;
        float h = root.Attribute("height") is { } height ? Length(height.Value, em) : em;
        viewport = new(w, h);
        if ((string)root.Attribute("viewBox") is not { } box) return Matrix.Identity;
        var values = Numbers(box);
        if (values.Length != 4 || values[2] <= 0 || values[3] <= 0) throw new Unsupported();
        viewport = new(values[2], values[3]);
        return Matrix.CreateTranslation(-values[0], -values[1]) * Fit(viewport, new(w, h), (string)root.Attribute("preserveAspectRatio"));
    }

    private static Matrix Fit(V2 source, V2 target, string aspect)
    {
        aspect ??= "xMidYMid meet";
        float sx = target.X / source.X, sy = target.Y / source.Y, dx = 0, dy = 0;
        if (aspect != "none")
        {
            sx = sy = aspect.Contains("slice", StringComparison.Ordinal) ? Math.Max(sx, sy) : Math.Min(sx, sy);
            dx = (target.X - sx * source.X) * (aspect.Contains("xMax") ? 1 : aspect.Contains("xMid") ? .5f : 0);
            dy = (target.Y - sy * source.Y) * (aspect.Contains("YMax") ? 1 : aspect.Contains("YMid") ? .5f : 0);
        }
        return Matrix.CreateScale(sx, sy) * Matrix.CreateTranslation(dx, dy);
    }

    private static float[] Numbers(string values)
    {
        var input = new PathNumbers(values);
        var result = new List<float>();
        while (input.More) result.Add(input.Number());
        return result.ToArray();
    }

    private static Matrix Transform(string value)
    {
        Matrix result = Matrix.Identity;
        while (!string.IsNullOrWhiteSpace(value))
        {
            int open = value.IndexOf('('), close = value.IndexOf(')');
            if (open <= 0 || close < open) throw new Unsupported();
            var v = Numbers(value[(open + 1)..close]);
            float radians = v.Length == 0 ? 0 : v[0] * (MathF.PI / 180);
            var m = (value[..open].Trim(' ', '\t', '\r', '\n', ','), v.Length) switch {
                ("matrix", 6) => new Matrix(v[0], v[1], v[2], v[3], v[4], v[5]),
                ("translate", 1 or 2) => Matrix.CreateTranslation(v[0], v.Length == 1 ? 0 : v[1]),
                ("scale", 1 or 2) => Matrix.CreateScale(v[0], v[^1]),
                ("rotate", 1) => Matrix.CreateRotation(radians),
                ("rotate", 3) => Matrix.CreateRotation(radians, new V2(v[1], v[2])),
                ("skewX", 1) => Matrix.CreateSkew(radians, 0),
                ("skewY", 1) => Matrix.CreateSkew(0, radians),
                _ => throw new Unsupported()
            };
            result = m * result;
            value = value[(close + 1)..];
        }
        return result;
    }

    internal StbGlyphMetrics Metrics(StbFontFace face, int glyph, float pixels, float scale)
    {
        var bounds = root?.Box ?? default;
        if (!bounds.HasArea) bounds = default;
        int x = checked((int)MathF.Floor(bounds.Min.X * scale)), y = checked((int)MathF.Floor(bounds.Min.Y * scale));
        int w = checked((int)MathF.Ceiling(bounds.Max.X * scale) - x), h = checked((int)MathF.Ceiling(bounds.Max.Y * scale) - y);
        return new(face, glyph, pixels, scale, face.Tables.Advance(glyph) * scale, x, y, w, h, Paint: this);
    }

    public void Render(in StbGlyphMetrics glyph, Span<byte> output, int padding, Color foreground)
    {
        output.Clear();
        if (root == null) return;
        var color = new V4(foreground.Red, foreground.Green, foreground.Blue, 255) / 255f;
        for (int y = 0; y < glyph.Height; y++)
        for (int x = 0; x < glyph.Width; x++)
        {
            V4 sum = default;
            for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
            {
                var p = new V2(glyph.X + x + (i + .5f) / 4, glyph.Y + y + (j + .5f) / 4) / glyph.Scale;
                sum += root.Sample(p, color);
            }
            int at = 4 * ((y + padding) * (glyph.Width + 2 * padding) + x + padding);
            for (int c = 0; c < 4; c++) output[at + c] = (byte)Math.Clamp((int)MathF.Round(sum[c] * (255f / 16)), 0, 255);
        }
    }
}
