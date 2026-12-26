using System.Text.Json;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Animation
{
    /// <summary>One continuous contour. Distances clamp to the ends. MoveTo starts a fresh contour.</summary>
    public sealed class Path3D
    {
        private readonly record struct Piece(Vec3 Start, Vec3 A, Vec3 B, Vec3 End, float T0, float T1,
            Vec3 From, Vec3 To, double Distance)
        {
            public Vec3 Velocity(float t)
            {
                float s = 1 - t;
                return 3 * (s * s * (A - Start) + 2 * t * s * (B - A) + t * t * (End - B));
            }

            public Vec3 Acceleration(float t) =>
                6 * Vec3.Lerp(B - A - (A - Start), End - B - (B - A), t);
        }

        private readonly List<Piece> pieces = new();
        private Vec3 start, current;
        public float Tolerance { get; }
        public float Length => pieces.Count == 0 ? 0 : (float)pieces[^1].Distance;
        public bool IsClosed { get; private set; }
        internal Vec3 Current => current;

        public Path3D(float tolerance = .1f)
        {
            if (!float.IsFinite(tolerance) || tolerance <= 0) throw new ArgumentOutOfRangeException(nameof(tolerance));
            Tolerance = tolerance;
        }

        private static void Validate(Vec3 v)
        {
            if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z))
                throw new ArgumentOutOfRangeException(nameof(v));
        }

        public Path3D MoveTo(float x, float y, float z) => MoveTo(new Vec3(x, y, z));
        public Path3D MoveTo(Vec3 point)
        {
            Validate(point);
            pieces.Clear();
            start = current = point;
            IsClosed = false;
            return this;
        }

        public Path3D LineTo(float x, float y, float z) => LineTo(new Vec3(x, y, z));
        public Path3D LineTo(Vec3 point)
        {
            Validate(point);
            if (point == current) return this;
            double length = (pieces.Count == 0 ? 0 : pieces[^1].Distance) + Distance(current, point);
            if (length > float.MaxValue) throw new ArgumentOutOfRangeException(nameof(point));
            // The line marker (T0 == T1) avoids round-off in tangents at large offsets.
            pieces.Add(new(current, point, point, point, 0, 0, current, point, length));
            current = point;
            IsClosed = false;
            return this;
        }

        public Path3D QuadraticTo(Vec3 control, Vec3 end) =>
            CubicTo(Vec3.Lerp(current, control, 2f / 3), Vec3.Lerp(end, control, 2f / 3), end);

        public Path3D CubicTo(Vec3 a, Vec3 b, Vec3 end)
        {
            Validate(a);
            Validate(b);
            Validate(end);
            double scale = Distance(current, a) + Distance(a, b) + Distance(b, end);
            if (scale + Length > float.MaxValue) throw new ArgumentOutOfRangeException(nameof(end));
            if (scale == 0) return this;
            // Also subdivide small curves. Distance to the ideal thirds catches collinear reversals.
            double magnitude = Math.Max(Math.Max(Distance(current, default), Distance(end, default)),
                Math.Max(Distance(a, default), Distance(b, default)));
            double error = Math.Max(magnitude * 2e-7, Math.Min(Tolerance, scale * .001));
            Subdivide(current, a, b, end, 0, 1, 0);
            current = end;
            IsClosed = false;
            return this;

            void Subdivide(Vec3 p, Vec3 q, Vec3 r, Vec3 s, float lo, float hi, int depth)
            {
                if (depth >= 16 || (Distance(q, Vec3.Lerp(p, s, 1f / 3)) <= error &&
                    Distance(r, Vec3.Lerp(p, s, 2f / 3)) <= error))
                {
                    double length = Distance(p, s);
                    if (length > 0)
                    {
                        double total = pieces.Count == 0 ? 0 : pieces[^1].Distance;
                        pieces.Add(new(current, a, b, end, lo, hi, p, s, total + length));
                    }
                    return;
                }
                Vec3 pq = Vec3.Lerp(p, q, .5f), qr = Vec3.Lerp(q, r, .5f), rs = Vec3.Lerp(r, s, .5f);
                Vec3 left = Vec3.Lerp(pq, qr, .5f), right = Vec3.Lerp(qr, rs, .5f);
                Vec3 middle = Vec3.Lerp(left, right, .5f);
                float mid = (lo + hi) * .5f;
                Subdivide(p, pq, left, middle, lo, mid, depth + 1);
                Subdivide(middle, right, rs, s, mid, hi, depth + 1);
            }
        }

        private static double Distance(Vec3 a, Vec3 b)
        {
            double x = (double)a.X - b.X, y = (double)a.Y - b.Y, z = (double)a.Z - b.Z;
            return Math.Sqrt(x * x + y * y + z * z);
        }

        public Path3D Close()
        {
            if (current != start) LineTo(start);
            IsClosed = true;
            return this;
        }

        /// <summary>Uniform interpolating Catmull-Rom spline. Open ends use repeated endpoint controls.</summary>
        public static Path3D CatmullRom(IReadOnlyList<Vec3> points, bool closed = false, float tolerance = .1f) =>
            Spline(points, closed, tolerance, false);

        /// <summary>Uniform cubic B-spline. An open spline spans the interior knot intervals.</summary>
        public static Path3D BSpline(IReadOnlyList<Vec3> points, bool closed = false, float tolerance = .1f) =>
            Spline(points, closed, tolerance, true);

        private static Path3D Spline(IReadOnlyList<Vec3> points, bool closed, float tolerance, bool smooth)
        {
            BclCompat.ThrowIfNull(points);
            int n = points.Count;
            if (n < (smooth ? 4 : 2)) throw new ArgumentException("Insufficient spline controls.", nameof(points));
            Vec3 At(int index) => points[closed ? (index + n) % n : Math.Clamp(index, 0, n - 1)];
            Path3D path = new(tolerance);
            int count = closed ? n : smooth ? n - 3 : n - 1;
            for (int i = 0; i < count; i++)
            {
                int j = smooth ? i + 1 : i;
                Vec3 a = At(j - 1), b = At(j), c = At(j + 1), d = At(j + 2);
                if (smooth)
                {
                    if (i == 0) path.MoveTo((a + 4 * b + c) / 6);
                    path.CubicTo((2 * b + c) / 3, (b + 2 * c) / 3, (b + 4 * c + d) / 6);
                }
                else
                {
                    if (i == 0) path.MoveTo(b);
                    path.CubicTo(b + (c - a) / 6, c - (d - b) / 6, c);
                }
            }
            return closed ? path.Close() : path;
        }

        private Piece Locate(float distance, out float fraction)
        {
            if (!float.IsFinite(distance)) throw new ArgumentOutOfRangeException(nameof(distance));
            fraction = 0;
            if (pieces.Count == 0) return default;
            if (distance >= Length)
            {
                fraction = 1;
                return pieces[^1];
            }
            int lo = 0, hi = pieces.Count - 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (pieces[mid].Distance <= distance) lo = mid + 1;
                else hi = mid;
            }
            double previous = lo == 0 ? 0 : pieces[lo - 1].Distance;
            Piece piece = pieces[lo];
            fraction = (float)((Math.Max(0, distance) - previous) / (piece.Distance - previous));
            return piece;
        }

        public Vec3 GetPointAtDistance(float distance)
        {
            Piece piece = Locate(distance, out float f);
            return pieces.Count == 0 ? start : Vec3.Lerp(piece.From, piece.To, f);
        }

        public Vec3 GetTangentAtDistance(float distance)
        {
            Piece piece = Locate(distance, out float f);
            if (pieces.Count == 0) return default;
            Vec3 v = piece.T0 == piece.T1 ? piece.To - piece.From :
                piece.Velocity(piece.T0 + (piece.T1 - piece.T0) * f);
            if (v == Vec3.Zero) v = piece.To - piece.From;
            return v / (float)Distance(v, default);
        }

        /// <summary>Principal normal. Straight segments and stationary points return zero.</summary>
        public Vec3 GetNormalAtDistance(float distance)
        {
            Piece piece = Locate(distance, out float f);
            if (piece.T0 == piece.T1) return default;
            float t = piece.T0 + (piece.T1 - piece.T0) * f;
            Vec3 v = piece.Velocity(t);
            Vec3 n = Vec3.Cross(Vec3.Cross(v, piece.Acceleration(t)), v);
            return n == Vec3.Zero ? default : n / (float)Distance(n, default);
        }

        public float GetCurvatureAtDistance(float distance)
        {
            Piece piece = Locate(distance, out float f);
            if (piece.T0 == piece.T1) return 0;
            float t = piece.T0 + (piece.T1 - piece.T0) * f;
            Vec3 v = piece.Velocity(t);
            double speed = Distance(v, default);
            return speed == 0 ? 0 : (float)(Distance(Vec3.Cross(v, piece.Acceleration(t)), default) / (speed * speed * speed));
        }

        public float GetClosestDistance(Vec3 point)
        {
            Validate(point);
            double error = double.PositiveInfinity, best = 0, previous = 0;
            foreach (Piece piece in pieces)
            {
                Vec3 line = piece.To - piece.From;
                double length = piece.Distance - previous;
                if (length <= 0) continue;
                Vec3 d = point - piece.From;
                double dot = (double)d.X * line.X + (double)d.Y * line.Y + (double)d.Z * line.Z;
                double f = Math.Clamp(dot / (length * length), 0, 1);
                double delta = Distance(point, Vec3.Lerp(piece.From, piece.To, (float)f));
                if (delta < error)
                {
                    error = delta;
                    best = previous + f * length;
                }
                previous = piece.Distance;
            }
            return (float)best;
        }

        public Vec3[] Flatten()
        {
            Vec3[] result = new Vec3[pieces.Count + 1];
            result[0] = start;
            for (int i = 0; i < pieces.Count; i++) result[i + 1] = pieces[i].To;
            return result;
        }

        public static Path3D FromJson(string json, float tolerance = .1f) => Parse(json, tolerance, 3);

        internal static Path3D Parse(string json, float tolerance, int dimensions)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            Path3D path = new(tolerance);
            bool started = false;
            foreach (JsonElement command in document.RootElement.EnumerateArray())
            {
                int count = command.GetArrayLength();
                if (count == 0) throw new JsonException("Empty path command.");
                Vec3 Point(int n)
                {
                    int i = 1 + n * dimensions;
                    return new(command[i].GetSingle(), command[i + 1].GetSingle(), dimensions == 3 ? command[i + 2].GetSingle() : 0);
                }
                switch (command[0].GetString())
                {
                    case "M" when !started && count == dimensions + 1: path.MoveTo(Point(0)); started = true; break;
                    case "L" when started && count == dimensions + 1: path.LineTo(Point(0)); break;
                    case "Q" when started && count == 2 * dimensions + 1: path.QuadraticTo(Point(0), Point(1)); break;
                    case "C" when started && count == 3 * dimensions + 1: path.CubicTo(Point(0), Point(1), Point(2)); break;
                    case "Z" when started && count == 1: path.Close(); break;
                    default: throw new JsonException("Expected one M followed by path commands L, Q, C or Z.");
                }
            }
            if (!started) throw new JsonException("Missing initial path point.");
            return path;
        }
    }
}
