using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Graphics.Geometry
{
    /// <summary>Axis-aligned bounds. Extent is the nonnegative half size.</summary>
    public readonly record struct BoundingBox3D
    {
        public Vec3 Center { get; }
        public Vec3 Extent { get; }

        public BoundingBox3D(Vec3 center, Vec3 extent)
        {
            if (!SpatialBounds.IsFinite(center) || !SpatialBounds.IsFinite(extent)
                || extent.X < 0 || extent.Y < 0 || extent.Z < 0)
            {
                throw new ArgumentException("Bounds require a finite center and finite nonnegative extents.");
            }
            Center = center;
            Extent = extent;
        }

        public BoundingBox3D Transform(in Matrix4x4 m) => new(Vec3.Transform(Center, m),
            Vec3.Abs(new Vec3(m.M11, m.M12, m.M13)) * Extent.X +
            Vec3.Abs(new Vec3(m.M21, m.M22, m.M23)) * Extent.Y +
            Vec3.Abs(new Vec3(m.M31, m.M32, m.M33)) * Extent.Z);

        public bool Intersects(in BoundingBox3D other)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                if (Math.Abs((double)BclCompat.Component(Center, axis) - BclCompat.Component(other.Center, axis)) > (double)BclCompat.Component(Extent, axis) + BclCompat.Component(other.Extent, axis)) return false;
            }
            return true;
        }

        public bool Intersects(in BoundingSphere3D sphere)
        {
            double squared = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                double outside = Math.Max(0, Math.Abs((double)BclCompat.Component(sphere.Center, axis) - BclCompat.Component(Center, axis)) - BclCompat.Component(Extent, axis));
                squared += outside * outside;
            }
            return squared <= (double)sphere.Radius * sphere.Radius;
        }

        /// <summary>First contact on the ray segment, including its endpoints. Returns zero from inside.</summary>
        public bool TryIntersect(in Ray3D ray, out float distance)
        {
            distance = 0;
            double enter = 0, exit = ray.MaxDistance;
            if (!(exit >= 0) || !SpatialBounds.IsFinite(ray.Origin) || !SpatialBounds.IsFinite(ray.Direction)) return false;
            for (int axis = 0; axis < 3; axis++)
            {
                double offset = (double)BclCompat.Component(Center, axis) - BclCompat.Component(ray.Origin, axis), direction = BclCompat.Component(ray.Direction, axis);
                if (direction == 0)
                {
                    if (Math.Abs(offset) > BclCompat.Component(Extent, axis)) return false;
                    continue;
                }
                double a = (offset - BclCompat.Component(Extent, axis)) / direction, b = (offset + BclCompat.Component(Extent, axis)) / direction;
                enter = Math.Max(enter, Math.Min(a, b));
                exit = Math.Min(exit, Math.Max(a, b));
                if (enter > exit) return false;
            }
            distance = (float)enter;
            return true;
        }
    }

    public readonly record struct BoundingSphere3D
    {
        public Vec3 Center { get; }
        public float Radius { get; }

        public BoundingSphere3D(Vec3 center, float radius)
        {
            if (!SpatialBounds.IsFinite(center) || !float.IsFinite(radius) || radius < 0) throw new ArgumentException("Invalid sphere.");
            Center = center;
            Radius = radius;
        }

        public bool Intersects(in BoundingSphere3D other)
        {
            double x = (double)Center.X - other.Center.X, y = (double)Center.Y - other.Center.Y, z = (double)Center.Z - other.Center.Z;
            double radii = (double)Radius + other.Radius;
            return x * x + y * y + z * z <= radii * radii;
        }

        public bool TryIntersect(in Ray3D ray, out float distance)
        {
            distance = 0;
            if (!(ray.MaxDistance >= 0) || !SpatialBounds.IsFinite(ray.Origin) || !SpatialBounds.IsFinite(ray.Direction)) return false;
            double x = (double)ray.Origin.X - Center.X, y = (double)ray.Origin.Y - Center.Y, z = (double)ray.Origin.Z - Center.Z;
            double c = x * x + y * y + z * z - (double)Radius * Radius;
            if (c <= 0) return true;
            double dx = ray.Direction.X, dy = ray.Direction.Y, dz = ray.Direction.Z;
            double a = dx * dx + dy * dy + dz * dz, b = x * dx + y * dy + z * dz;
            if (b >= 0 || a == 0) return false;
            double discriminant = b * b - a * c;
            if (discriminant < 0) return false;
            double hit = c / (-b + Math.Sqrt(discriminant));
            if (hit > ray.MaxDistance) return false;
            distance = (float)hit;
            return true;
        }
    }

    internal static class SpatialBounds
    {
        internal static bool IsFinite(Vec3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
