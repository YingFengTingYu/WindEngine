using System.Numerics;
using System.Runtime.InteropServices;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Graphics.Geometry;

/// <summary>A segment of a world-space ray, starting on the near plane. Direction has unit length.</summary>
public readonly record struct Ray3D(Vec3 Origin, Vec3 Direction, float MaxDistance)
{
    /// <summary>Tests both faces of a triangle and returns the weights of a, b and c, including contacts on an edge.</summary>
    public bool TryIntersectTriangle(Vec3 a, Vec3 b, Vec3 c, out float distance, out Vec3 barycentric)
    {
        distance = 0;
        barycentric = default;
        if (!(MaxDistance >= 0) || !SpatialBounds.IsFinite(Origin) || !SpatialBounds.IsFinite(Direction)
            || !SpatialBounds.IsFinite(a) || !SpatialBounds.IsFinite(b) || !SpatialBounds.IsFinite(c)) return false;

        // Compute the Möller–Trumbore determinants in double precision, including the initial differences.
        double ex = (double)b.X - a.X, ey = (double)b.Y - a.Y, ez = (double)b.Z - a.Z;
        double fx = (double)c.X - a.X, fy = (double)c.Y - a.Y, fz = (double)c.Z - a.Z;
        double px = Direction.Y * fz - Direction.Z * fy, py = Direction.Z * fx - Direction.X * fz, pz = Direction.X * fy - Direction.Y * fx;
        double det = ex * px + ey * py + ez * pz;
        if (det == 0) return false;
        double sx = (double)Origin.X - a.X, sy = (double)Origin.Y - a.Y, sz = (double)Origin.Z - a.Z;
        double u = (sx * px + sy * py + sz * pz) / det;
        if (u < 0 || u > 1) return false;
        double qx = sy * ez - sz * ey, qy = sz * ex - sx * ez, qz = sx * ey - sy * ex;
        double v = (Direction.X * qx + Direction.Y * qy + Direction.Z * qz) / det;
        if (v < 0 || u + v > 1) return false;
        double t = (fx * qx + fy * qy + fz * qz) / det;
        if (t < 0 || t > MaxDistance || t > float.MaxValue) return false;
        distance = (float)t;
        barycentric = new((float)(1 - u - v), (float)u, (float)v);
        return true;
    }
}

/// <summary>Right-handed perspective camera. Field of view is vertical and measured in radians.</summary>
public readonly struct PerspectiveCamera3D
{
    public Vec3 Position { get; }
    public float NearPlane { get; }
    public float FarPlane { get; }
    public Matrix4x4 View { get; }
    public Matrix4x4 Projection { get; }
    public Matrix4x4 ViewProjection { get; }

    private PerspectiveCamera3D(Vec3 position, float nearPlane, float farPlane, Matrix4x4 view, Matrix4x4 projection)
    {
        Position = position;
        NearPlane = nearPlane;
        FarPlane = farPlane;
        View = view;
        Projection = projection;
        ViewProjection = view * projection;
        if (!IsFinite(ViewProjection) || !(projection.M11 > 0 && projection.M22 > 0))
            throw new ArgumentException("The supplied camera parameters do not produce finite perspective coordinates.");
    }

    public static PerspectiveCamera3D LookAt(Vec3 position, Vec3 target, Vec3 up, float verticalFieldOfView,
        float aspectRatio, float nearPlane, float farPlane)
    {
        if (!float.IsFinite(verticalFieldOfView) || verticalFieldOfView <= 0 || verticalFieldOfView >= MathF.PI)
            throw new ArgumentOutOfRangeException(nameof(verticalFieldOfView));
        if (!float.IsFinite(aspectRatio) || aspectRatio <= 0)
            throw new ArgumentOutOfRangeException(nameof(aspectRatio));
        if (!float.IsFinite(nearPlane) || nearPlane <= 0)
            throw new ArgumentOutOfRangeException(nameof(nearPlane));
        if (!float.IsFinite(farPlane) || farPlane <= nearPlane)
            throw new ArgumentOutOfRangeException(nameof(farPlane));
        float basisArea = Vec3.Cross(position - target, up).LengthSquared();
        if (!float.IsFinite(basisArea) || basisArea <= 0)
            throw new ArgumentException("The camera requires a finite viewing direction and an independent up vector.");
        return new PerspectiveCamera3D(position, nearPlane, farPlane, Matrix4x4.CreateLookAt(position, target, up),
            Matrix4x4.CreatePerspectiveFieldOfView(verticalFieldOfView, aspectRatio, nearPlane, farPlane));
    }

    /// <summary>Projects into a top-left-origin viewport. XY is continuous (pixel centers are at half integers)
    /// and may fall outside the viewport. Depth is zero at the near plane and one at the far plane.
    /// Returns false for invalid inputs, an empty viewport or a point outside the depth interval.</summary>
    public bool TryProject(Vec3 world, Rect viewport, out Vec3 screen)
    {
        screen = default;
        if (NearPlane == 0 || viewport.IsEmpty() || !IsFinite(world)) return false;
        Vec3 delta = world - Position;
        float forward = -Vec3.Dot(delta, new(View.M13, View.M23, View.M33));
        if (!float.IsFinite(forward) || forward <= 0) return false;
        double clippedDepth = forward;
        if (forward < NearPlane || forward > FarPlane)
        {
            // Forming a world-space endpoint on a rotated/translated plane rounds its
            // three coordinates independently. Admit that rounding error at the boundary.
            Vec3 extent = Vec3.Max(Vec3.Abs(world), Vec3.Abs(Position));
            double scale = (double)extent.X * Math.Abs(View.M13) + (double)extent.Y * Math.Abs(View.M23) +
                (double)extent.Z * Math.Abs(View.M33) + forward;
            clippedDepth = Math.Clamp(forward, NearPlane, FarPlane);
            if (Math.Abs(clippedDepth - forward) > scale * (3d / (1 << 23))) return false;
        }
        double x = Vec3.Dot(delta, new(View.M11, View.M21, View.M31)) * (double)Projection.M11 / forward;
        double y = Vec3.Dot(delta, new(View.M12, View.M22, View.M32)) * (double)Projection.M22 / forward;
        double depth = ((double)FarPlane / (FarPlane - (double)NearPlane)) * ((clippedDepth - NearPlane) / clippedDepth);
        return TryResult(new((float)(viewport.X + (x + 1) * viewport.Width * .5),
            (float)(viewport.Y + (1 - y) * viewport.Height * .5), (float)depth), out screen);
    }

    /// <summary>Unprojects top-left-origin XY and normalized 0..1 depth to world space.
    /// XY outside the viewport extends the same projection. Invalid inputs return false.</summary>
    public bool TryUnproject(Vec3 screen, Rect viewport, out Vec3 world)
    {
        world = default;
        if (!(screen.Z >= 0 && screen.Z <= 1) || !TryGetViewDirection(new(screen.X, screen.Y), viewport, out Vec3 direction))
            return false;
        // This form preserves both endpoints even when far / near is large.
        double depth = (double)NearPlane * FarPlane / ((1d - screen.Z) * FarPlane + (double)screen.Z * NearPlane);
        return TryResult(Position + direction * (float)depth, out world);
    }

    /// <summary>Gets the world-space ray segment visible along the given screen coordinate.
    /// MaxDistance is measured along the ray from the near plane to the far plane.</summary>
    public bool TryGetScreenRay(Vec2 screen, Rect viewport, out Ray3D ray)
    {
        ray = default;
        if (!TryGetViewDirection(screen, viewport, out Vec3 direction)) return false;
        double length = Math.Sqrt((double)direction.X * direction.X + (double)direction.Y * direction.Y + (double)direction.Z * direction.Z);
        Vec3 origin = Position + direction * NearPlane;
        float distance = (float)(length * (FarPlane - (double)NearPlane));
        if (!IsFinite(origin) || !float.IsFinite(distance) || length <= 0) return false;
        ray = new(origin, direction * (float)(1d / length), distance);
        return true;
    }

    // Unnormalized: moving this vector once advances exactly one unit in view-space depth.
    private bool TryGetViewDirection(Vec2 screen, Rect viewport, out Vec3 direction)
    {
        direction = default;
        if (NearPlane == 0 || viewport.IsEmpty() || !float.IsFinite(screen.X) || !float.IsFinite(screen.Y)) return false;
        float x = (float)((2 * ((double)screen.X - viewport.X) / viewport.Width - 1) / Projection.M11);
        float y = (float)((1 - 2 * ((double)screen.Y - viewport.Y) / viewport.Height) / Projection.M22);
        return TryResult(new(View.M11 * x + View.M12 * y - View.M13,
            View.M21 * x + View.M22 * y - View.M23, View.M31 * x + View.M32 * y - View.M33), out direction);
    }

    private static bool TryResult(Vec3 value, out Vec3 result)
    {
        if (IsFinite(value)) { result = value; return true; }
        result = default;
        return false;
    }

    private static bool IsFinite(Vec3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool IsFinite(in Matrix4x4 matrix)
    {
        foreach (float value in BclCompat.ReadOnlyItems(MemoryMarshal.Cast<Matrix4x4, float>(BclCompat.AsReadOnlySpan(in matrix, 1))))
            if (!float.IsFinite(value)) return false;
        return true;
    }
}
