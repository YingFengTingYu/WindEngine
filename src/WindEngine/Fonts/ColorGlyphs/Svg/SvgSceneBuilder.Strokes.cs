using System.Xml.Linq;
using V2 = System.Numerics.Vector2;
using static WindEngine.SvgPaths;

namespace WindEngine;

internal sealed partial class SvgSceneBuilder
{
    internal readonly record struct StrokeStyle(string Paint, string Width, string Opacity, string Cap, string Join, string MiterLimit,
        string Dashes, string DashOffset);

    private StrokeStyle ReadStroke(XElement element, StrokeStyle inherited) => new(
        PaintProperty(element, "stroke", inherited.Paint),
        InheritedValue(styles.Property(element, "stroke-width"), inherited.Width),
        InheritedValue(styles.Property(element, "stroke-opacity"), inherited.Opacity),
        InheritedValue(styles.Property(element, "stroke-linecap"), inherited.Cap),
        InheritedValue(styles.Property(element, "stroke-linejoin"), inherited.Join),
        InheritedValue(styles.Property(element, "stroke-miterlimit"), inherited.MiterLimit),
        InheritedValue(styles.Property(element, "stroke-dasharray"), inherited.Dashes),
        InheritedValue(styles.Property(element, "stroke-dashoffset"), inherited.DashOffset));

    private Node WithStroke(Node fill, PathOutline outline, float width, Style style, Bounds geometry, Dictionary<string, XElement> ids,
        V2 viewportSize, string pathLength)
    {
        var pen = style.Stroke;
        var stroke = outline.Stroke(width / 2, pen, viewportSize, pathLength);
        if (!stroke.Box.HasArea) return fill;
        var brush = Brush(style with { Fill = pen.Paint }, geometry, ids);
        float opacity = Opacity(pen.Opacity ?? "1");
        return new(fill.Box.Union(stroke.Box), (point, foreground) =>
        {
            var under = fill.Box.Contains(point) ? fill.Sample(point, foreground) : default;
            if (!stroke.Contains(point, false)) return under;
            var over = brush(point, foreground) * opacity;
            return over + under * (1 - over.W);
        }, geometry, geometry.Union(stroke.Box));
    }
}
