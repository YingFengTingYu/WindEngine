using System.Xml.Linq;
using Matrix = System.Numerics.Matrix3x2;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgSceneBuilder
{
    private static XElement LocalReference(string value, Dictionary<string, XElement> ids)
    {
        if (!value.StartsWith("url(", StringComparison.Ordinal)) throw new Unsupported();
        int close = value.IndexOf(')');
        if (close < 4) throw new Unsupported();
        string id = value[4..close].Trim().Trim('\'', '"');
        if (!id.StartsWith('#') || !ids.TryGetValue(id[1..], out var target)) throw new Unsupported();
        return target;
    }

    private Node Clipped(Node content, XElement element, Dictionary<string, XElement> ids, HashSet<XElement> ancestors,
        ref int work, Space space)
    {
        if (styles.Property(element, "clip-path") is not { } value || value == "none") return content;
        var target = LocalReference(value, ids);
        if (target.Name.LocalName != "clipPath") throw new Unsupported();
        bool relative = (string)target.Attribute("clipPathUnits") == "objectBoundingBox";
        var geometry = content.Geometry;
        Node clip = null;
        if (!relative || geometry.HasArea)
        {
            var units = relative ? Matrix.CreateScale(geometry.Max - geometry.Min) * Matrix.CreateTranslation(geometry.Min) : Matrix.Identity;
            var transform = units * Transform((string)target.Attribute("transform"));
            var clipSpace = new Space(transform * space.ToFont, space.Viewport, true);
            var style = new Style("black", "currentColor", 1, "nonzero");
            foreach (var ancestor in target.Ancestors().Reverse()) style = ReadStyle(ancestor, style, true);
            clip = Build(target, style, ids, ancestors, ref work, clipSpace, rootElement: true);
            if (clip != null) clip = Transformed(clip, transform);
        }
        if (clip == null) return new(Bounds.Empty, (_, _) => default, geometry, content.Stroke);
        return new(content.Box.Intersect(clip.Box), (p, color) => clip.Box.Contains(p) && clip.Sample(p, color).W > 0
            ? content.Sample(p, color) : default, geometry, content.Stroke);
    }
}
