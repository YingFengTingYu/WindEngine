using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

/// <summary>Closest triangle hit in model space. Barycentric weights follow the triangle index order.</summary>
public readonly record struct ModelPick3D(int Primitive, int Triangle, float Distance, Vec3 Barycentric);

/// <summary>Uploaded indexed geometry and default-scene instances. The owning resource lease keeps all textures alive.</summary>
public sealed class StaticModel : IDisposable
{
    internal readonly record struct Material(Image Texture, Vector4 Tint, float AlphaCutoff);
    internal sealed class PickingMesh
    {
        internal readonly Vec3[] Positions;
        internal readonly uint[] Indices;
        internal PickingMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        {
            Positions = new Vec3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++) Positions[i] = PortableLibraryCompat.ReadAt(vertices, i).Position;
            Indices = indices.ToArray();
        }
    }
    internal readonly record struct Geometry(IStaticMesh Mesh, int Material, BoundingBox3D Bounds, PickingMesh Picking);
    internal readonly record struct Instance(string Name, int Geometry, Matrix4x4 World, BoundingBox3D Bounds);

    private readonly IStaticMeshDevice device;
    private readonly Material[] materials;
    private readonly Geometry[] geometry;
    private readonly Instance[] instances;
    private readonly (float Depth, int Instance)[] blended;
    private bool disposed;

    internal StaticModel(IStaticMeshDevice device, Material[] materials, Geometry[] geometry, Instance[] instances, Vec3 minimum, Vec3 maximum)
    {
        this.device = device;
        this.materials = materials;
        this.geometry = geometry;
        this.instances = instances;
        int translucent = 0;
        foreach (ref readonly var i in instances.AsSpan())
            if (materials[geometry[i.Geometry].Material].AlphaCutoff == MeshMaterial3D.Blended) translucent++;
        blended = translucent == 0 ? [] : new (float, int)[translucent];
        BoundsMin = minimum;
        BoundsMax = maximum;
    }

    public Vec3 BoundsMin { get; }
    public Vec3 BoundsMax { get; }
    /// <summary>Number of primitive instances in draw order. Instances may share immutable mesh buffers.</summary>
    public int PrimitiveCount => instances.Length;
    public BoundingBox3D GetPrimitiveBounds(int index) => instances[index].Bounds;

    /// <summary>Finds the closest primitive bounds hit, with ray and result expressed in model space.</summary>
    public bool TryPickBounds(in Ray3D ray, out int primitive, out float distance)
    {
        PortableLibraryCompat.ThrowIfDisposed(disposed, this);
        primitive = -1;
        distance = 0;
        for (int i = 0; i < instances.Length; i++)
        {
            if (instances[i].Bounds.TryIntersect(ray, out float hit) && (primitive < 0 || hit < distance))
            {
                primitive = i;
                distance = hit;
            }
        }
        return primitive >= 0;
    }

    /// <summary>Tests triangles of primitives whose model-space bounds intersect the ray. Requires enablePicking at registration.</summary>
    public bool TryPick(in Ray3D ray, out ModelPick3D hit)
    {
        PortableLibraryCompat.ThrowIfDisposed(disposed, this);
        if (geometry.Length > 0 && geometry[0].Picking == null)
            throw new InvalidOperationException("Register StaticModelModule with enablePicking for triangle queries.");
        hit = default;
        bool found = false;
        var segment = ray;
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var instance = ref instances[i];
            if (!instance.Bounds.TryIntersect(segment, out _)) continue;
            var mesh = geometry[instance.Geometry].Picking;
            for (int j = 0; j < mesh.Indices.Length; j += 3)
            {
                var a = Vec3.Transform(mesh.Positions[mesh.Indices[j]], instance.World);
                var b = Vec3.Transform(mesh.Positions[mesh.Indices[j + 1]], instance.World);
                var c = Vec3.Transform(mesh.Positions[mesh.Indices[j + 2]], instance.World);
                if (!segment.TryIntersectTriangle(a, b, c, out float distance, out var weights) || (found && distance >= hit.Distance)) continue;
                hit = new(i, j / 3, distance, weights);
                segment = ray with { MaxDistance = distance };
                found = true;
            }
        }
        return found;
    }

    public string GetPrimitiveName(int index) => instances[index].Name;

    public void Draw(in Matrix4x4 viewProjection, Vector4? tint = null)
        => DrawScene(Matrix4x4.Identity, viewProjection, tint ?? Vector4.One, null, false);

    /// <summary>Submits only primitives intersecting the clip volume and returns the submitted count.</summary>
    public int DrawVisible(in Matrix4x4 viewProjection, Vector4? tint = null)
        => DrawScene(Matrix4x4.Identity, viewProjection, tint ?? Vector4.One, null, true);

    public void Draw(in Matrix4x4 world, in Matrix4x4 viewProjection, Vector4? tint = null)
        => DrawScene(world, viewProjection, tint ?? Vector4.One, null, false);

    /// <summary>Lights a model registered with enableLighting. Fog and lighting use world coordinates.</summary>
    public void Draw(in Matrix4x4 world, in Matrix4x4 viewProjection, in MeshLighting3D lighting, Vector4? tint = null)
        => DrawScene(world, viewProjection, tint ?? Vector4.One, lighting, false);

    private int DrawScene(in Matrix4x4 world, in Matrix4x4 viewProjection, Vector4 tint, MeshLighting3D? lighting, bool cull)
    {
        PortableLibraryCompat.ThrowIfDisposed(disposed, this);
        if (lighting.HasValue && geometry.Length > 0 && geometry[0].Mesh is not LitMesh3D)
            throw new InvalidOperationException("Register StaticModelModule with enableLighting to draw lit models.");
        var clip = world * viewProjection;
        var frustum = cull ? new BoundingFrustum3D(clip) : default;
        int visible = 0, transparent = 0;
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var instance = ref instances[i];
            if (cull && !frustum.Intersects(instance.Bounds)) continue;
            visible++;
            if (materials[geometry[instance.Geometry].Material].AlphaCutoff == MeshMaterial3D.Blended)
            {
                Vector4 center = Vector4.Transform(new Vector4(instance.Bounds.Center, 1), clip);
                blended[transparent++] = (center.W > 0 ? -center.Z / center.W : float.PositiveInfinity, i);
            }
            else DrawInstance(instance, world, viewProjection, tint, lighting);
        }
        PortableLibraryCompat.SortPrefix(blended, transparent);
        var order = blended.AsSpan(0, transparent);
        foreach (ref readonly var item in order) DrawInstance(instances[item.Instance], world, viewProjection, tint, lighting);
        return visible;
    }

    public void DrawPrimitive(int index, in Matrix4x4 viewProjection, Vector4? tint = null)
    {
        PortableLibraryCompat.ThrowIfDisposed(disposed, this);
        DrawInstance(instances[index], Matrix4x4.Identity, viewProjection, tint ?? Vector4.One, null);
    }

    private void DrawInstance(in Instance instance, in Matrix4x4 world, in Matrix4x4 viewProjection, Vector4 tint, MeshLighting3D? lighting)
    {
        ref readonly Geometry primitive = ref geometry[instance.Geometry];
        ref readonly Material material = ref materials[primitive.Material];
        var localToWorld = instance.World * world;
        if (primitive.Mesh is LitMesh3D lit)
        {
            var mode = material.AlphaCutoff == MeshMaterial3D.Blended ? MeshAlphaMode.Blend : MeshAlphaMode.Mask;
            lit.Draw(localToWorld, viewProjection, new(material.Texture, material.Tint * tint, mode, material.AlphaCutoff), lighting ?? MeshLighting3D.Unlit);
        }
        else device.DrawMesh(primitive.Mesh, localToWorld * viewProjection, material.Texture, material.Tint * tint, material.AlphaCutoff);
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
