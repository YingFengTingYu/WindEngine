using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Graphics.Geometry;

/// <summary>Frustum of a System.Numerics row-vector transform with a zero-to-one clip depth range.</summary>
public readonly struct BoundingFrustum3D
{
    private readonly Face left, right, bottom, top, near, far;

    public BoundingFrustum3D(in Matrix4x4 matrix)
    {
        Vector4 x = new(matrix.M11, matrix.M21, matrix.M31, matrix.M41), y = new(matrix.M12, matrix.M22, matrix.M32, matrix.M42);
        Vector4 z = new(matrix.M13, matrix.M23, matrix.M33, matrix.M43), w = new(matrix.M14, matrix.M24, matrix.M34, matrix.M44);
        left = new(w + x); right = new(w - x); bottom = new(w + y); top = new(w - y); near = new(z); far = new(w - z);
    }

    public bool Intersects(in BoundingBox3D box) =>
        left.Intersects(box) && right.Intersects(box) && bottom.Intersects(box) && top.Intersects(box) && near.Intersects(box) && far.Intersects(box);

    public bool Intersects(in BoundingSphere3D sphere) =>
        left.Intersects(sphere) && right.Intersects(sphere) && bottom.Intersects(sphere) && top.Intersects(sphere) && near.Intersects(sphere) && far.Intersects(sphere);

    private readonly struct Face(Vector4 coefficients)
    {
        private readonly Vec3 normal = new(coefficients.X, coefficients.Y, coefficients.Z);
        private readonly Vec3 absolute = Vec3.Abs(new(coefficients.X, coefficients.Y, coefficients.Z));
        private readonly float distance = coefficients.W;
        private readonly float length = new Vec3(coefficients.X, coefficients.Y, coefficients.Z).Length();

        internal bool Intersects(in BoundingBox3D box) => Intersects(box.Center, Vec3.Dot(absolute, box.Extent));
        internal bool Intersects(in BoundingSphere3D sphere) => Intersects(sphere.Center, length * sphere.Radius);
        private bool Intersects(Vec3 center, float radius)
        {
            float tolerance = 1e-6f * (Vec3.Dot(absolute, Vec3.Abs(center)) + MathF.Abs(distance) + radius + 1f);
            return Vec3.Dot(normal, center) + distance + radius >= -tolerance;
        }
    }
}
