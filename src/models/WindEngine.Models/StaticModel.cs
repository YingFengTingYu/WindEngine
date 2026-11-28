using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

/// <summary>Uploaded indexed geometry and default-scene instances. The owning resource lease keeps all textures alive.</summary>
public sealed class StaticModel : IDisposable
{
    internal readonly record struct Material(Image Texture, Vector4 Tint, float AlphaCutoff);
    internal readonly record struct Geometry(IStaticMesh Mesh, int Material, Box Bounds);
    internal readonly record struct Instance(string Name, int Geometry, Matrix4x4 World, Box Bounds);
    internal readonly record struct Box(Vec3 Center, Vec3 Extent)
    {
        internal Box Transform(in Matrix4x4 m) => new(Vec3.Transform(Center, m),
            Vec3.Abs(new Vec3(m.M11, m.M12, m.M13)) * Extent.X +
            Vec3.Abs(new Vec3(m.M21, m.M22, m.M23)) * Extent.Y +
            Vec3.Abs(new Vec3(m.M31, m.M32, m.M33)) * Extent.Z);
    }

    private readonly struct ClipPlane(Vector4 coefficients)
    {
        private readonly Vec3 normal = new(coefficients.X, coefficients.Y, coefficients.Z);
        private readonly Vec3 absolute = Vec3.Abs(new(coefficients.X, coefficients.Y, coefficients.Z));
        private readonly float distance = coefficients.W;

        internal bool Excludes(in Box box)
        {
            float projectedCenter = Vec3.Dot(normal, box.Center);
            float radius = Vec3.Dot(absolute, box.Extent);
            // Keep boxes touching the clip plane, including cancellation at large world coordinates.
            float tolerance = 1e-6f * (Vec3.Dot(absolute, Vec3.Abs(box.Center)) + MathF.Abs(distance) + radius + 1f);
            return projectedCenter + distance + radius < -tolerance;
        }
    }

    private readonly IStaticMeshDevice device;
    private readonly Material[] materials;
    private readonly Geometry[] geometry;
    private readonly Instance[] instances;
    private bool disposed;

    internal StaticModel(IStaticMeshDevice device, Material[] materials, Geometry[] geometry, Instance[] instances, Vec3 minimum, Vec3 maximum)
    {
        this.device = device;
        this.materials = materials;
        this.geometry = geometry;
        this.instances = instances;
        BoundsMin = minimum;
        BoundsMax = maximum;
    }

    public Vec3 BoundsMin { get; }
    public Vec3 BoundsMax { get; }
    /// <summary>Number of primitive instances in draw order. Instances may share immutable mesh buffers.</summary>
    public int PrimitiveCount => instances.Length;
    public string GetPrimitiveName(int index) => instances[index].Name;

    public void Draw(in Matrix4x4 viewProjection, Vector4? tint = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Vector4 multiplier = tint ?? Vector4.One;
        foreach (ref readonly Instance instance in instances.AsSpan())
            DrawInstance(instance, viewProjection, multiplier);
    }

    /// <summary>Draws primitive instances whose model-space bounds intersect the view frustum.
    /// Accepts a view-projection matrix (or world * viewProjection) and returns the submitted count.</summary>
    public int DrawVisible(in Matrix4x4 viewProjection, Vector4? tint = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ref readonly Matrix4x4 m = ref viewProjection;
        Vector4 x = new(m.M11, m.M21, m.M31, m.M41), y = new(m.M12, m.M22, m.M32, m.M42);
        Vector4 z = new(m.M13, m.M23, m.M33, m.M43), w = new(m.M14, m.M24, m.M34, m.M44);
        // Row-vector clip space: -w <= x,y <= w and 0 <= z <= w.
        ReadOnlySpan<ClipPlane> planes = [new(w + x), new(w - x), new(w + y), new(w - y), new(z), new(w - z)];
        int submitted = 0;
        Vector4 multiplier = tint ?? Vector4.One;
        foreach (ref readonly Instance instance in instances.AsSpan())
        {
            if (!Intersects(instance.Bounds, planes)) continue;
            DrawInstance(instance, viewProjection, multiplier);
            ++submitted;
        }
        return submitted;
    }

    private static bool Intersects(in Box bounds, ReadOnlySpan<ClipPlane> planes)
    {
        foreach (ref readonly ClipPlane plane in planes)
            if (plane.Excludes(bounds)) return false;
        return true;
    }

    /// <summary>Draws this model at an instance transform using its existing uploaded geometry.
    /// Each imported node transform is applied before world, followed by viewProjection.</summary>
    public void Draw(in Matrix4x4 world, in Matrix4x4 viewProjection, Vector4? tint = null)
    {
        Matrix4x4 worldViewProjection = world * viewProjection;
        Draw(worldViewProjection, tint);
    }

    public void DrawPrimitive(int index, in Matrix4x4 viewProjection, Vector4? tint = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        DrawInstance(instances[index], viewProjection, tint ?? Vector4.One);
    }

    private void DrawInstance(in Instance instance, in Matrix4x4 viewProjection, Vector4 tint)
    {
        ref readonly Geometry primitive = ref geometry[instance.Geometry];
        ref readonly Material material = ref materials[primitive.Material];
        Matrix4x4 transform = instance.World * viewProjection;
        device.DrawMesh(primitive.Mesh, transform, material.Texture, material.Tint * tint, material.AlphaCutoff);
    }

    internal static void ReleaseGeometry(Geometry[] geometry)
    {
        DisposalBatch cleanup = new();
        foreach (ref readonly Geometry primitive in geometry.AsSpan())
            cleanup.Dispose(primitive.Mesh);
        cleanup.ThrowIfFailed();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ReleaseGeometry(geometry);
    }
}
