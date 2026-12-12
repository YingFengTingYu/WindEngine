using V2 = System.Numerics.Vector2;
using static WindEngine.SvgSceneBuilder;

namespace WindEngine;

internal static partial class SvgPaths
{
    internal sealed partial class PathOutline
    {
        private readonly record struct Dashes(double[] Lengths, int First, double Remaining);

        private Dashes DashPattern(StrokeStyle pen, V2 viewportSize, string pathLength)
        {
            if (pen.Dashes is null or "none") return default;
            var tokens = pen.Dashes.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || tokens.Length > 65536) throw new Unsupported();
            double scale = 1;
            if (pathLength != null)
            {
                float authored = Length(pathLength);
                if (authored < 0) throw new Unsupported();
                double total = 0;
                foreach (var (points, closed) in subpaths)
                {
                    for (int i = 1; i < points.Length; i++) total += V2.Distance(points[i - 1], points[i]);
                    if (closed) total += V2.Distance(points[^1], points[0]);
                }
                // Zero author length stretches all nonzero absolute distances beyond
                // the path. A finite scale preserves modular offsets in the pattern.
                scale = authored > 0 ? total / authored : 1e100;
            }
            float diagonal = viewportSize.Length() / MathF.Sqrt(2);
            double Resolve(string token) => token.EndsWith('%') ? Length(token, diagonal) : Length(token) * scale;
            var lengths = new double[(tokens.Length & 1) == 0 ? tokens.Length : tokens.Length * 2];
            double period = 0;
            for (int i = 0; i < lengths.Length; i++)
            {
                lengths[i] = Resolve(tokens[i % tokens.Length]);
                if (lengths[i] < 0) throw new Unsupported();
                period += lengths[i];
            }
            if (period == 0) return default;
            double phase = Resolve(pen.DashOffset ?? "0") % period;
            if (phase < 0) phase += period;
            int first = 0;
            while (first + 1 < lengths.Length && phase > lengths[first]) phase -= lengths[first++];
            return new(lengths, first, Math.Max(0, lengths[first] - phase));
        }

        private void StrokeDashes(List<V2> path, bool closed, float radius, string cap, string join, float miterLimit, Dashes pattern, ref int budget)
        {
            if (path.Count == 1)
            {
                if ((pattern.First & 1) == 0) StrokeContour(path, closed, radius, cap, join, miterLimit);
                return;
            }
            int segments = closed ? path.Count : path.Count - 1;
            var distances = new double[segments + 1];
            for (int i = 0; i < segments; i++) distances[i + 1] = distances[i] + V2.Distance(path[i], path[(i + 1) % path.Count]);
            double total = distances[^1];
            int index = pattern.First;
            double remaining = pattern.Remaining;
            List<V2> firstDash = null;
            for (double start = 0; start < total;)
            {
                if (--budget < 0) throw new Unsupported();
                double end = Math.Min(total, start + remaining);
                if ((index & 1) == 0)
                {
                    if (closed && start == 0 && end == total)
                    {
                        StrokeContour(path, true, radius, cap, join, miterLimit);
                        return;
                    }
                    var piece = Slice(start, end, out var tangent);
                    if (closed && start == 0 && end > start) firstDash = piece;
                    else
                    {
                        // A dash wrapping a closed contour has a join at the seam.
                        if (closed && end == total && firstDash != null && end > start)
                        {
                            for (int i = 1; i < firstDash.Count; i++) piece.Add(firstDash[i]);
                            firstDash = null;
                        }
                        StrokeContour(piece, false, radius, cap, join, miterLimit, tangent);
                    }
                }
                start = end;
                index = (index + 1) % pattern.Lengths.Length;
                remaining = pattern.Lengths[index];
            }
            if (firstDash != null) StrokeContour(firstDash, false, radius, cap, join, miterLimit);

            List<V2> Slice(double from, double to, out V2 tangent)
            {
                int segment = Array.BinarySearch(distances, from);
                if (segment < 0) segment = ~segment - 1;
                segment = Math.Min(segment, segments - 1);
                V2 Point(double position) => V2.Lerp(path[segment], path[(segment + 1) % path.Count],
                    (float)((position - distances[segment]) / (distances[segment + 1] - distances[segment])));
                tangent = V2.Normalize(path[(segment + 1) % path.Count] - path[segment]);
                var piece = new List<V2> { Point(from) };
                while (segment + 1 < segments && distances[segment + 1] < to) piece.Add(path[++segment]);
                var last = Point(to);
                if (last != piece[^1]) piece.Add(last);
                return piece;
            }
        }
    }
}
