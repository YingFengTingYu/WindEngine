using System.Globalization;
using V2 = System.Numerics.Vector2;
using static WindEngine.SvgSceneBuilder;

namespace WindEngine;

internal static partial class SvgPaths
{
    internal sealed class PathNumbers(string text)
    {
        private int at;
        private void Skip()
        {
            while (at < text.Length && (char.IsWhiteSpace(text[at]) || text[at] == ',')) at++;
        }
        internal bool More { get { Skip(); return at < text.Length; } }
        internal char Command(char prior)
        {
            Skip();
            if (at < text.Length && char.IsAsciiLetter(text[at])) return text[at++];
            return prior == '\0' ? throw new Unsupported() : prior;
        }
        internal bool Flag()
        {
            Skip();
            if (at == text.Length || text[at] is not ('0' or '1')) throw new Unsupported();
            return text[at++] == '1';
        }
        internal float Number()
        {
            Skip();
            int start = at;
            if (at < text.Length && text[at] is '-' or '+') at++;
            while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            if (at < text.Length && text[at] == '.')
            {
                at++;
                while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            }
            if (at < text.Length && text[at] is 'e' or 'E')
            {
                at++;
                if (at < text.Length && text[at] is '-' or '+') at++;
                while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            }
            if (!float.TryParse(text.AsSpan(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !float.IsFinite(value)) throw new Unsupported();
            return value;
        }
        internal V2 Point() => new(Number(), Number());
    }

    internal sealed partial class PathOutline(float tolerance, bool keepContours = false)
    {
        private readonly record struct Edge(V2 A, V2 B);
        private readonly List<Edge> edges = [];
        private readonly List<V2> contour = [];
        private readonly List<(V2[] Points, bool Closed)> subpaths = keepContours ? [] : null;
        private int points;
        private V2 current, start, control;
        private char previous;
        internal Bounds Box { get; private set; } = new(new(float.PositiveInfinity), new(float.NegativeInfinity));
        private List<Edge>[] bands;

        private void Line(V2 target)
        {
            if (++points > 65536 || !float.IsFinite(target.X) || !float.IsFinite(target.Y)) throw new Unsupported();
            if (contour.Count == 0) contour.Add(current);
            contour.Add(target);
            current = target;
        }
        private void Close(bool closed = false)
        {
            if (contour.Count != 0)
            {
                subpaths?.Add((contour.ToArray(), closed));
                V2 a = contour[^1];
                foreach (var b in contour)
                {
                    Box = Box.Union(new(b, b));
                    if (contour.Count >= 3 && a.Y != b.Y) edges.Add(new(a, b));
                    a = b;
                }
            }
            contour.Clear();
        }
        private static float Distance(V2 p, V2 a, V2 b)
        {
            var line = b - a;
            float length = line.LengthSquared();
            return V2.DistanceSquared(p, length == 0 ? a : a + Math.Clamp(V2.Dot(p - a, line) / length, 0, 1) * line);
        }
        private void Cubic(V2 a, V2 b, V2 c, V2 d, int depth = 0)
        {
            if (depth >= 16 || Math.Max(Distance(b, a, d), Distance(c, a, d)) <= tolerance * tolerance) { Line(d); return; }
            var ab = (a + b) / 2; var bc = (b + c) / 2; var cd = (c + d) / 2;
            var abc = (ab + bc) / 2; var bcd = (bc + cd) / 2; var mid = (abc + bcd) / 2;
            Cubic(a, ab, abc, mid, depth + 1);
            Cubic(mid, bcd, cd, d, depth + 1);
        }
        private void Arc(float rx, float ry, float degrees, bool large, bool sweep, V2 end)
        {
            if (current == end) return;
            if (rx == 0 || ry == 0) { Line(end); return; }
            double phi = degrees * (Math.PI / 180), cos = Math.Cos(phi), sin = Math.Sin(phi);
            double x = (current.X - end.X) / 2, y = (current.Y - end.Y) / 2;
            double a = x * cos + y * sin, b = -x * sin + y * cos;
            double r = Math.Abs(rx), s = Math.Abs(ry), ratio = double.Hypot(a / r, b / s);
            if (ratio > 1) { r *= ratio; s *= ratio; }
            double u = a / r, v = b / s, square = u * u + v * v;
            if (square == 0) { Line(end); return; }
            double sign = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, (1 - square) / square));
            double cx = sign * r * v, cy = -sign * s * u;
            double ox = (current.X + end.X) / 2 + cx * cos - cy * sin, oy = (current.Y + end.Y) / 2 + cx * sin + cy * cos;
            double begin = Math.Atan2((b - cy) / s, (a - cx) / r), finish = Math.Atan2((-b - cy) / s, (-a - cx) / r);
            double angle = finish - begin;
            if (sweep && angle < 0) angle += Math.Tau;
            if (!sweep && angle > 0) angle -= Math.Tau;
            double step = 2 * Math.Acos(Math.Clamp(1 - tolerance / Math.Max(r, s), -1, 1));
            double segments = Math.Ceiling(Math.Abs(angle) / step);
            if (!double.IsFinite(segments) || segments > 65536 - points) throw new Unsupported();
            for (int i = 1; i < (int)segments; i++)
            {
                double t = begin + i * angle / segments, px = r * Math.Cos(t), py = s * Math.Sin(t);
                Line(new((float)(ox + px * cos - py * sin), (float)(oy + px * sin + py * cos)));
            }
            Line(end);
        }
        internal void Read(string source, bool coordinates, bool closed)
        {
            var input = new PathNumbers(source);
            char cmd = '\0';
            while (input.More)
            {
                cmd = coordinates ? (previous == '\0' ? 'M' : 'L') : input.Command(cmd);
                char op = char.ToUpperInvariant(cmd);
                var offset = char.IsLower(cmd) ? current : default;
                V2 Point() => input.Point() + offset;
                if (previous == '\0' && op != 'M') throw new Unsupported();
                switch (op)
                {
                    case 'M':
                        Close(); current = start = Point(); cmd = char.IsLower(cmd) ? 'l' : 'L'; break;
                    case 'Z':
                        if (previous == 'M' || previous == 'm') Line(start);
                        Close(true); current = start; cmd = '\0'; break;
                    case 'L': Line(Point()); break;
                    case 'H': Line(new(input.Number() + offset.X, current.Y)); break;
                    case 'V': Line(new(current.X, input.Number() + offset.Y)); break;
                    case 'C':
                    case 'S':
                    {
                        var a = current;
                        var b = op == 'C' ? Point() : previous is 'C' or 'S' ? a * 2 - control : a;
                        var c = Point(); var d = Point();
                        Cubic(a, b, c, d); control = c; break;
                    }
                    case 'Q':
                    case 'T':
                    {
                        var a = current;
                        var b = op == 'Q' ? Point() : previous is 'Q' or 'T' ? 2 * a - control : a;
                        var d = Point();
                        Cubic(a, V2.Lerp(a, b, 2f / 3), V2.Lerp(d, b, 2f / 3), d); control = b; break;
                    }
                    case 'A':
                    {
                        float rx = input.Number(), ry = input.Number(), rotation = input.Number();
                        bool large = input.Flag(), sweep = input.Flag();
                        Arc(rx, ry, rotation, large, sweep, Point()); break;
                    }
                    default: throw new Unsupported();
                }
                previous = op;
            }
            Close(closed);
            IndexEdges();
        }

        private void IndexEdges()
        {
            if (edges.Count == 0 || !Box.HasArea) return;
            bands = new List<Edge>[Math.Min(32, edges.Count)];
            for (int i = 0; i < bands.Length; i++) bands[i] = [];
            foreach (var edge in edges)
            {
                int low = Band(Math.Min(edge.A.Y, edge.B.Y)), high = Band(Math.Max(edge.A.Y, edge.B.Y));
                for (int i = low; i <= high; i++) bands[i].Add(edge);
            }
            edges.Clear();
        }
        private int Band(float y) => Math.Clamp((int)((y - Box.Min.Y) / (Box.Max.Y - Box.Min.Y) * bands.Length), 0, bands.Length - 1);
        internal bool Contains(V2 p, bool evenOdd)
        {
            if (bands == null || !Box.Contains(p)) return false;
            int winding = 0;
            foreach (var (a, b) in bands[Band(p.Y)])
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X))
                    winding += b.Y > a.Y ? 1 : -1;
            return evenOdd ? (winding & 1) != 0 : winding != 0;
        }
    }
}
