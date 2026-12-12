using System.Xml.Linq;
using Matrix = System.Numerics.Matrix3x2;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgMasks
{
    private readonly SvgSceneBuilder scene;
    private readonly SvgStyleResolver styles;
    private readonly SvgImages images;

    internal SvgMasks(SvgSceneBuilder scene, SvgStyleResolver styles, SvgImages images)
    {
        this.scene = scene;
        this.styles = styles;
        this.images = images;
    }

    private static readonly V4 LuminanceCoefficients = new(.2126f, .7152f, .0722f, 0);
    private readonly record struct MaskLayer(Bounds Box, Func<V2, V4, float> Sample, MaskComposite Composite);

    internal Node Masked(Node content, XElement element, string color, Dictionary<string, XElement> ids, HashSet<XElement> ancestors,
        ref int work, Space space)
    {
        if (ReadMaskStyle(element) is not { } style) return content;
        var layers = new MaskLayer[style.Layers.Length];
        var box = Bounds.Empty;
        // The first CSS layer is on top. Each layer sees the already-composited layers below it.
        for (int i = layers.Length - 1; i >= 0; i--)
        {
            if (++work > WorkLimit) throw new Unsupported();
            var settings = style.Layers[i];
            if (i == layers.Length - 1) settings = settings with { Composite = MaskComposite.Add };
            var layer = BuildMaskLayer(settings, style.LegacyReference, color, content, ids, ancestors, ref work, space);
            layers[i] = layer;
            box = layer.Composite switch
            {
                MaskComposite.Subtract => layer.Box,
                MaskComposite.Intersect => layer.Box.Intersect(box),
                _ => layer.Box.Union(box)
            };
        }
        return new(box, (p, foreground) =>
        {
            if (!box.Contains(p)) return default;
            float coverage = 0;
            for (int i = layers.Length - 1; i >= 0; i--)
            {
                var layer = layers[i];
                float source = layer.Sample != null && layer.Box.Contains(p) ? layer.Sample(p, foreground) : 0;
                coverage = layer.Composite switch
                {
                    MaskComposite.Subtract => source * (1 - coverage),
                    MaskComposite.Intersect => source * coverage,
                    MaskComposite.Exclude => source * (1 - coverage) + coverage * (1 - source),
                    _ => source + coverage * (1 - source)
                };
            }
            return coverage > 0 ? content.Sample(p, foreground) * coverage : default;
        }, content.Geometry, content.Stroke);
    }

    private MaskLayer BuildMaskLayer(MaskLayerStyle settings, bool legacyReference, string color, Node content,
        Dictionary<string, XElement> ids, HashSet<XElement> ancestors, ref int work, Space space)
    {
        string reference = settings.Source.Reference;
        var composite = settings.Composite;
        var empty = new MaskLayer(Bounds.Empty, null, composite);
        if (settings.Source.IsImage) return BuildImageMaskLayer(settings, color, content, space);
        if (reference == null) return empty;
        if (reference.Length == 0 && !legacyReference) return empty;
        if (!reference.StartsWith('#')) throw new Unsupported();
        if (!ids.TryGetValue(Uri.UnescapeDataString(reference[1..]), out var target) || target.Name.LocalName != "mask")
        {
            if (legacyReference) throw new Unsupported();
            return empty;
        }

        bool relativeRegion = (string)target.Attribute("maskUnits") != "userSpaceOnUse";
        bool relativeContent = (string)target.Attribute("maskContentUnits") == "objectBoundingBox";
        var geometry = content.Geometry;
        if (!content.Box.HasArea || (relativeRegion || relativeContent) && !geometry.HasArea) return empty;

        var extent = relativeRegion ? V2.One : space.Viewport;
        var origin = new V2(Length(styles.Property(target, "x") ?? "-10%", extent.X), Length(styles.Property(target, "y") ?? "-10%", extent.Y));
        var size = new V2(Length(styles.Property(target, "width") ?? "120%", extent.X), Length(styles.Property(target, "height") ?? "120%", extent.Y));
        var units = relativeRegion || relativeContent
            ? Matrix.CreateScale(geometry.Max - geometry.Min) * Matrix.CreateTranslation(geometry.Min)
            : Matrix.Identity;
        var region = new Bounds(origin, origin + size);
        if (relativeRegion) region = region.Transform(units);
        var box = content.Box.Intersect(region);
        if (!box.HasArea) return empty;

        var parents = target.Ancestors().Take(WorkLimit - work + 1).ToArray();
        work += parents.Length;
        if (work > WorkLimit) throw new Unsupported();
        var style = new Style("black", "currentColor", 1, "nonzero");
        for (int i = parents.Length - 1; i >= 0; i--) style = scene.ReadStyle(parents[i], style);
        var transform = relativeContent ? units : Matrix.Identity;
        var maskContent = scene.Build(target, style, ids, ancestors, ref work, space with { ToFont = transform * space.ToFont }, rootElement: true);
        var mask = maskContent == null ? null : Transformed(maskContent, transform);
        if (mask == null) return empty;

        box = box.Intersect(mask.Box);
        bool alpha = settings.Mode == MaskMode.Alpha || settings.Mode == MaskMode.MatchSource &&
            string.Equals(styles.Property(target, "mask-type")?.Trim(), "alpha", StringComparison.OrdinalIgnoreCase);
        bool linear = !alpha && target.AncestorsAndSelf().Select(n => styles.Property(n, "color-interpolation"))
            .FirstOrDefault(x => x is "sRGB" or "linearRGB" or "auto") == "linearRGB";
        return new(box, (p, foreground) =>
        {
            var sample = mask.Sample(p, foreground);
            if (sample.W <= 0) return 0;
            return alpha ? sample.W : MaskLuminance(sample, linear);
        }, composite);
    }

    private static float MaskLuminance(V4 sample, bool linear)
    {
        if (!linear) return V4.Dot(LuminanceCoefficients, sample);
        var color = sample / sample.W;
        var linearColor = new V4(LinearChannel(color.X), LinearChannel(color.Y), LinearChannel(color.Z), 0);
        return sample.W * V4.Dot(LuminanceCoefficients, linearColor);
    }
}
