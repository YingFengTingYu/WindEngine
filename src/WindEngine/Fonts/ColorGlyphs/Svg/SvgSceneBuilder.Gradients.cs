using WindEngine.Graphics.Drawing;
using System.Xml.Linq;
using Matrix = System.Numerics.Matrix3x2;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgColors;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgSceneBuilder
{
    private readonly record struct Stop(float Offset, Func<V4, V4> Color);
    internal static V4 Premultiply(V4 color) => new(color.X * color.W, color.Y * color.W, color.Z * color.W, color.W);

    private Func<V4, V4> Solid(string value, string inherited)
    {
        if (SolidColor(value, inherited) is not { } color) return foreground => foreground;
        V4 rgb = color.ToSrgb();
        return _ => rgb;
    }

    internal CssPaintColor? SolidColor(string value, string inherited)
    {
        value = value.Trim();
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) value = inherited.Trim();
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) { UsesForeground = true; return null; }
        return ParseColor(value);
    }

    private Func<V2, V4, V4> Brush(Style style, Bounds box, Dictionary<string, XElement> ids)
    {
        string fill = style.Fill.Trim();
        if (!fill.StartsWith("url(", StringComparison.Ordinal))
        {
            var color = Solid(fill, style.Color);
            return (_, fg) => Premultiply(color(fg));
        }
        var gradient = LocalReference(fill, ids);
        var chain = new List<XElement>();
        for (var element = gradient; element != null;)
        {
            if (element.Name.LocalName is not ("linearGradient" or "radialGradient") || chain.Count >= 64 || chain.Contains(element)) throw new Unsupported();
            chain.Add(element);
            var href = (string)element.Attribute("href") ?? (string)element.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
            if (href == null) break;
            if (!href.StartsWith('#') || !ids.TryGetValue(href[1..], out element)) throw new Unsupported();
        }
        string Attribute(string name) => chain.Select(g => (string)g.Attribute(name)).FirstOrDefault(s => s != null);
        var owner = chain.FirstOrDefault(g => g.Elements().Any(e => e.Name.LocalName == "stop"));
        if (owner == null) return (_, _) => default;
        string inheritedColor = InitialStyle.Color;
        var parents = owner.AncestorsAndSelf().Take(65).ToArray();
        if (parents.Length > 64) throw new Unsupported();
        for (int i = parents.Length - 1; i >= 0; i--)
            inheritedColor = PaintProperty(parents[i], "color", inheritedColor, InitialStyle.Color);
        var stops = new List<Stop>();
        foreach (var stop in owner.Elements().Where(e => e.Name.LocalName == "stop"))
        {
            float offset = Math.Clamp(Length((string)stop.Attribute("offset"), 1), stops.Count == 0 ? 0 : stops[^1].Offset, 1);
            var color = Solid(PaintProperty(stop, "stop-color", "black", "black"),
                PaintProperty(stop, "color", inheritedColor, InitialStyle.Color));
            float opacity = styles.Property(stop, "stop-opacity") is { } alpha ? Opacity(alpha) : 1;
            stops.Add(new(offset, fg => { var c = color(fg); c.W *= opacity; return c; }));
        }

        bool userSpace = Attribute("gradientUnits") == "userSpaceOnUse";
        var extent = userSpace ? viewport : V2.One;
        float Coord(string name, string fallback, float total) => Length(Attribute(name) ?? fallback, total);
        Matrix transform = Transform(Attribute("gradientTransform"));
        if (!userSpace) transform *= Matrix.CreateScale(box.Max - box.Min) * Matrix.CreateTranslation(box.Min);
        if (!Matrix.Invert(transform, out var inverse)) return (_, _) => default;
        Func<V2, float> position;
        if (gradient.Name.LocalName == "linearGradient")
        {
            var start = new V2(Coord("x1", "0", extent.X), Coord("y1", "0", extent.Y));
            var axis = new V2(Coord("x2", "100%", extent.X), Coord("y2", "0", extent.Y)) - start;
            float length = axis.LengthSquared();
            if (length == 0) return (_, fg) => Premultiply(stops[^1].Color(fg));
            position = p => V2.Dot(p - start, axis) / length;
        }
        else
        {
            string cx = Attribute("cx") ?? "50%", cy = Attribute("cy") ?? "50%";
            var end = new V2(Length(cx, extent.X), Length(cy, extent.Y));
            var start = new V2(Coord("fx", cx, extent.X), Coord("fy", cy, extent.Y));
            float size = extent.Length() / MathF.Sqrt(2), r = Coord("r", "50%", size), fr = Coord("fr", "0", size);
            if (r <= 0 || start == end && fr == r) return (_, fg) => Premultiply(stops[^1].Color(fg));
            position = ColorGlyphPaint.RadialParameter(start, Math.Clamp(fr, 0, r), end, r);
        }
        string spread = Attribute("spreadMethod") ?? "pad";
        bool linear = (styles.Property(gradient, "color-interpolation") ?? Attribute("color-interpolation")) == "linearRGB";
        return (point, fg) =>
        {
            float t = position(V2.Transform(point, inverse));
            if (!float.IsFinite(t)) return default;
            if (spread is "repeat" or "reflect" && (t < 0 || t > 1))
            {
                float cycle = MathF.Floor(t);
                t -= cycle;
                if (spread == "reflect" && cycle % 2 != 0) t = 1 - t;
            }
            int low = 0, high = stops.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (stops[mid].Offset <= t) low = mid + 1;
                else high = mid;
            }
            if (low == 0) return Premultiply(stops[0].Color(fg));
            var left = stops[low - 1];
            if (low == stops.Count) return Premultiply(left.Color(fg));
            var right = stops[low];
            float u = (t - left.Offset) / (right.Offset - left.Offset);
            var a = left.Color(fg); var b = right.Color(fg);
            float alpha = BclCompat.Lerp(a.W, b.W, u);
            V4 result = new(0, 0, 0, alpha);
            for (int c = 0; c < 3; c++)
            {
                float c0 = BclCompat.Component(a, c), c1 = BclCompat.Component(b, c);
                BclCompat.SetComponent(ref result, c, alpha * (linear ? Srgb(BclCompat.Lerp(LinearChannel(c0), LinearChannel(c1), u)) : BclCompat.Lerp(c0, c1, u)));
            }
            return result;
        };
    }

    internal static float LinearChannel(float x) => x <= .04045f ? x / 12.92f : MathF.Pow((x + .055f) / 1.055f, 2.4f);
    internal static float Srgb(float x) => x <= .0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1 / 2.4f) - .055f;
}
