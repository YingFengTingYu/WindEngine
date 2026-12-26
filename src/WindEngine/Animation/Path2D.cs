using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Animation
{
    /// <summary>2D path with a cached polyline for distance queries and graphics masks.</summary>
    public sealed class Path2D
    {
        private readonly Path3D path;
        public Path2D(float tolerance = .1f) : this(new Path3D(tolerance)) { }
        private Path2D(Path3D path) => this.path = path;
        public float Length => path.Length;
        public float Tolerance => path.Tolerance;
        public bool IsClosed => path.IsClosed;
        private static Vec2 XY(Vec3 p) => new(p.X, p.Y);

        public Path2D MoveTo(Vec2 point) => MoveTo(point.X, point.Y);
        public Path2D MoveTo(float x, float y)
        {
            path.MoveTo(x, y, 0);
            return this;
        }

        public Path2D LineTo(Vec2 point) => LineTo(point.X, point.Y);
        public Path2D LineTo(float x, float y)
        {
            path.LineTo(x, y, 0);
            return this;
        }

        public Path2D QuadraticTo(float cx, float cy, float x, float y) => QuadraticTo(new(cx, cy), new(x, y));
        public Path2D QuadraticTo(Vec2 control, Vec2 end)
        {
            path.QuadraticTo(new(control, 0), new(end, 0));
            return this;
        }

        public Path2D CubicTo(float ax, float ay, float bx, float by, float x, float y) =>
            CubicTo(new(ax, ay), new(bx, by), new(x, y));

        public Path2D CubicTo(Vec2 a, Vec2 b, Vec2 end)
        {
            path.CubicTo(new(a, 0), new(b, 0), new(end, 0));
            return this;
        }

        /// <summary>Arc from the current point around center. Positive radians turn from +X toward +Y.</summary>
        public Path2D ArcTo(Vec2 center, float sweepRadians)
        {
            if (!float.IsFinite(sweepRadians) || Math.Abs(sweepRadians) > BclCompat.TauF)
                throw new ArgumentOutOfRangeException(nameof(sweepRadians));
            if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) throw new ArgumentOutOfRangeException(nameof(center));
            Vec2 first = XY(path.Current), offset = first - center;
            if (sweepRadians == 0 || offset == Vec2.Zero) return this;
            int count = (int)Math.Ceiling(Math.Abs(sweepRadians) / (MathF.PI / 4));
            float step = sweepRadians / count;
            float handle = 4f / 3 * (float)Math.Tan(step / 4);
            Vec2 previous = offset;
            for (int i = 1; i <= count; i++)
            {
                float angle = i * step;
                Vec2 next = i == count && Math.Abs(sweepRadians) == BclCompat.TauF ? offset :
                    offset * MathF.Cos(angle) + new Vec2(-offset.Y, offset.X) * MathF.Sin(angle);
                Vec2 end = next == offset ? first : center + next;
                CubicTo(XY(path.Current) + new Vec2(-previous.Y, previous.X) * handle,
                    end - new Vec2(-next.Y, next.X) * handle, end);
                previous = next;
            }
            return this;
        }

        public Path2D Close()
        {
            path.Close();
            return this;
        }

        public static Path2D CatmullRom(IEnumerable<Vec2> points, bool closed = false, float tolerance = .1f) =>
            new(Path3D.CatmullRom(points.Select(p => new Vec3(p, 0)).ToArray(), closed, tolerance));

        public static Path2D BSpline(IEnumerable<Vec2> points, bool closed = false, float tolerance = .1f) =>
            new(Path3D.BSpline(points.Select(p => new Vec3(p, 0)).ToArray(), closed, tolerance));

        public Vec2 GetPointAtDistance(float distance) => XY(path.GetPointAtDistance(distance));
        public Vec2 GetTangentAtDistance(float distance) => XY(path.GetTangentAtDistance(distance));
        public Vec2 GetNormalAtDistance(float distance)
        {
            Vec2 tangent = GetTangentAtDistance(distance);
            return new(-tangent.Y, tangent.X);
        }

        public float GetCurvatureAtDistance(float distance) => path.GetCurvatureAtDistance(distance);
        public float GetClosestDistance(Vec2 point) => path.GetClosestDistance(new(point, 0));
        public Vec2[] Flatten() => Array.ConvertAll(path.Flatten(), XY);
        public static Path2D FromJson(string json, float tolerance = .1f) => new(Path3D.Parse(json, tolerance, 2));
    }
}
