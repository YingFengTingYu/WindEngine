using System.Xml.Linq;
using V2 = System.Numerics.Vector2;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private readonly record struct StrokeStyle(string Paint, string Width, string Opacity, string Cap, string Join, string MiterLimit,
        string Dashes, string DashOffset);

    private StrokeStyle ReadStroke(XElement element, StrokeStyle inherited) => new(
        PaintProperty(element, "stroke", inherited.Paint),
        InheritedValue(Property(element, "stroke-width"), inherited.Width),
        InheritedValue(Property(element, "stroke-opacity"), inherited.Opacity),
        InheritedValue(Property(element, "stroke-linecap"), inherited.Cap),
        InheritedValue(Property(element, "stroke-linejoin"), inherited.Join),
        InheritedValue(Property(element, "stroke-miterlimit"), inherited.MiterLimit),
        InheritedValue(Property(element, "stroke-dasharray"), inherited.Dashes),
        InheritedValue(Property(element, "stroke-dashoffset"), inherited.DashOffset));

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

    private sealed partial class PathOutline
    {
        internal void Segment(V2 a, V2 b)
        {
            current = a;
            Line(b);
            Close();
        }

        internal void Rectangle(Bounds box, V2 radius)
        {
            if (radius.X == 0 || radius.Y == 0) radius = V2.Zero;
            var a = box.Min;
            var b = box.Max;
            current = new(a.X + radius.X, a.Y);
            Line(new(b.X - radius.X, a.Y));
            Arc(radius.X, radius.Y, 0, false, true, new(b.X, a.Y + radius.Y));
            Line(new(b.X, b.Y - radius.Y));
            Arc(radius.X, radius.Y, 0, false, true, new(b.X - radius.X, b.Y));
            Line(new(a.X + radius.X, b.Y));
            Arc(radius.X, radius.Y, 0, false, true, new(a.X, b.Y - radius.Y));
            Line(new(a.X, a.Y + radius.Y));
            Arc(radius.X, radius.Y, 0, false, true, new(a.X + radius.X, a.Y));
            Close(true);
        }

        internal void Ellipse(V2 center, V2 radius)
        {
            var axis = new V2(radius.X, 0);
            current = center + axis;
            Arc(radius.X, radius.Y, 0, false, true, center - axis);
            Arc(radius.X, radius.Y, 0, false, true, center + axis);
            Close(true);
        }

        internal PathOutline Stroke(float radius, StrokeStyle pen, V2 viewportSize, string pathLength)
        {
            string cap = pen.Cap ?? "butt", join = pen.Join ?? "miter";
            float miterLimit = Length(pen.MiterLimit ?? "4");
            if (cap is not ("butt" or "round" or "square") || join is not ("miter" or "round" or "bevel")) throw new Unsupported();
            var pattern = DashPattern(pen, viewportSize, pathLength);
            var result = new PathOutline(tolerance);
            int dashBudget = 65536;
            foreach (var (vertices, closed) in subpaths)
            {
                var path = new List<V2>(vertices.Length);
                foreach (var vertex in vertices)
                    if (path.Count == 0 || vertex != path[^1]) path.Add(vertex);
                if (closed && path.Count > 1 && path[0] == path[^1]) path.RemoveAt(path.Count - 1);
                if (pattern.Lengths == null) result.StrokeContour(path, closed, radius, cap, join, miterLimit);
                else result.StrokeDashes(path, closed, radius, cap, join, miterLimit, pattern, ref dashBudget);
            }
            result.IndexEdges();
            return result;
        }

        private static V2 Normal(V2 direction) => new(-direction.Y, direction.X);
        private static float Cross(V2 a, V2 b) => a.X * b.Y - a.Y * b.X;

        private void StrokeContour(List<V2> path, bool closed, float radius, string cap, string join, float miterLimit, V2 tangent = default)
        {
            if (path.Count == 1)
            {
                var center = path[0];
                if (cap == "round") Ellipse(center, new(radius));
                if (cap == "square")
                {
                    var along = (tangent == default ? V2.UnitX : tangent) * radius;
                    var across = Normal(along);
                    AddConvex([center - along - across, center + along - across, center + along + across, center - along + across]);
                }
                return;
            }

            int segments = closed ? path.Count : path.Count - 1;
            for (int i = 0; i < segments; i++)
            {
                var a = path[i];
                var b = path[(i + 1) % path.Count];
                var direction = V2.Normalize(b - a);
                var normal = Normal(direction) * radius;
                if (!closed && cap == "square")
                {
                    if (i == 0) a -= direction * radius;
                    if (i == segments - 1) b += direction * radius;
                }
                AddConvex([a + normal, a - normal, b - normal, b + normal]);
                if (i == 0 && !closed) continue;
                var prior = path[(i + path.Count - 1) % path.Count];
                Join(path[i], V2.Normalize(path[i] - prior), direction, radius, join, miterLimit);
            }
            if (!closed && cap == "round")
            {
                Ellipse(path[0], new(radius));
                Ellipse(path[^1], new(radius));
            }
        }

        private void Join(V2 center, V2 incoming, V2 outgoing, float radius, string join, float miterLimit)
        {
            float turn = Cross(incoming, outgoing);
            float cosine = Math.Clamp(V2.Dot(incoming, outgoing), -1, 1);
            // Small turns on a flattened curve need only a bevel at the flattening tolerance.
            if (join == "round" && radius * (1 - MathF.Sqrt((1 + cosine) / 2)) > tolerance)
            {
                Ellipse(center, new(radius));
                return;
            }
            if (turn == 0) return;
            float side = -MathF.CopySign(radius, turn);
            var a = Normal(incoming) * side;
            var b = Normal(outgoing) * side;
            if (join == "miter" && 1 + cosine > 0)
            {
                var tip = (a + b) / (1 + cosine);
                if (tip.Length() <= radius * miterLimit)
                {
                    AddConvex([center, center + a, center + tip, center + b]);
                    return;
                }
            }
            AddConvex([center, center + a, center + b]);
        }

        // Consistent winding makes overlapping segment, join and cap polygons a union.
        private void AddConvex(ReadOnlySpan<V2> polygon)
        {
            bool reverse = Cross(polygon[1] - polygon[0], polygon[^1] - polygon[0]) < 0;
            current = polygon[0];
            for (int i = 1; i < polygon.Length; i++) Line(polygon[reverse ? polygon.Length - i : i]);
            Close(true);
        }
    }
}
