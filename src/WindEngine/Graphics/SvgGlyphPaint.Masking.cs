using System.Xml.Linq;
using Matrix = System.Numerics.Matrix3x2;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private static readonly V4 LuminanceCoefficients = new(.2126f, .7152f, .0722f, 0);

    private Node Masked(Node content, XElement element, Dictionary<string, XElement> ids, HashSet<XElement> ancestors,
        ref int work, Space space)
    {
        string value = Property(element, "mask")?.Trim();
        if (value is null or "none") return content;
        if (!value.EndsWith(')') || value.IndexOf(')') != value.Length - 1) throw new Unsupported();
        var target = LocalReference(value, ids);
        if (target.Name.LocalName != "mask") throw new Unsupported();

        bool relativeRegion = (string)target.Attribute("maskUnits") != "userSpaceOnUse";
        bool relativeContent = (string)target.Attribute("maskContentUnits") == "objectBoundingBox";
        var geometry = content.Geometry;
        if (!content.Box.HasArea || (relativeRegion || relativeContent) && !geometry.HasArea)
            return new(Bounds.Empty, (_, _) => default, geometry);

        var extent = relativeRegion ? V2.One : space.Viewport;
        var origin = new V2(Length(Property(target, "x") ?? "-10%", extent.X), Length(Property(target, "y") ?? "-10%", extent.Y));
        var size = new V2(Length(Property(target, "width") ?? "120%", extent.X), Length(Property(target, "height") ?? "120%", extent.Y));
        var units = relativeRegion || relativeContent
            ? Matrix.CreateScale(geometry.Max - geometry.Min) * Matrix.CreateTranslation(geometry.Min)
            : Matrix.Identity;
        var region = new Bounds(origin, origin + size);
        if (relativeRegion) region = region.Transform(units);
        var box = content.Box.Intersect(region);
        if (!box.HasArea) return new(Bounds.Empty, (_, _) => default, geometry);

        var parents = target.Ancestors().Take(WorkLimit - work + 1).ToArray();
        work += parents.Length;
        if (work > WorkLimit) throw new Unsupported();
        var style = new Style("black", "currentColor", 1, "nonzero");
        for (int i = parents.Length - 1; i >= 0; i--) style = ReadStyle(parents[i], style);
        var transform = relativeContent ? units : Matrix.Identity;
        var maskContent = Build(target, style, ids, ancestors, ref work, space with { ToFont = transform * space.ToFont }, rootElement: true);
        var mask = maskContent == null ? null : Transformed(maskContent, transform);
        if (mask == null) return new(Bounds.Empty, (_, _) => default, geometry);

        box = box.Intersect(mask.Box);
        string mode = Property(element, "mask-mode");
        bool alpha = mode == "alpha" || mode != "luminance" && Property(target, "mask-type") == "alpha";
        bool linear = !alpha && target.AncestorsAndSelf().Select(n => Property(n, "color-interpolation"))
            .FirstOrDefault(x => x is "sRGB" or "linearRGB" or "auto") == "linearRGB";
        return new(box, (p, foreground) =>
        {
            if (!box.Contains(p)) return default;
            var sample = mask.Sample(p, foreground);
            if (sample.W <= 0) return default;
            float coverage = alpha ? sample.W : MaskLuminance(sample, linear);
            return coverage > 0 ? content.Sample(p, foreground) * coverage : default;
        }, geometry);
    }

    private static float MaskLuminance(V4 sample, bool linear)
    {
        if (!linear) return V4.Dot(LuminanceCoefficients, sample);
        var color = sample / sample.W;
        var linearColor = new V4(LinearChannel(color.X), LinearChannel(color.Y), LinearChannel(color.Z), 0);
        return sample.W * V4.Dot(LuminanceCoefficients, linearColor);
    }
}
