using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using static WindEngine.Graphics.Gnm.GnmNative;

namespace WindEngine.Graphics.Gnm;

public sealed unsafe partial class GnmGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<Mesh> meshes = new();
    public int MaxSkinJoints => 256;
    public int MaxInstancesPerDraw => 256;

    private sealed class Mesh(GnmGraphicsDriver owner, int editableCount, int jointCount = 0) : IStaticMesh
    {
        internal readonly GnmGraphicsDriver Owner = owner;
        internal readonly int EditableCount = editableCount;
        internal readonly int JointCount = jointCount;
        internal GraphicsMemory.BufferAllocation Allocation;
        internal nint Handle;

        public void Dispose()
        {
            if (Handle == 0) return;
            Owner.CheckRenderThread();
            Owner.meshes.Remove(this);
            Release();
        }

        internal void Release()
        {
            Allocation.Release();
            var geometry = Handle;
            Handle = 0;
            if (!Owner.disposed)
                Check(FreeMesh(Owner.device, geometry), "free mesh");
        }
    }

    private void CheckRenderThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Environment.CurrentManagedThreadId != renderThread)
            throw new InvalidOperationException("Use the GNM render thread.");
    }

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) =>
        UploadMesh(vertices, indices, false);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) =>
        UploadMesh(vertices, indices, true);

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckRenderThread();
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        var mesh = new Mesh(this, 0, jointCount);
        fixed (MeshVertex3D* data = vertices)
        fixed (MeshSkinWeights* skin = weights)
        fixed (uint* order = indices)
            Check(GnmNative.CreateSkinnedMesh(device, data, vertices.Length, order, indices.Length, skin, jointCount,
                out mesh.Handle), "create skinned mesh");
        return OwnMesh(mesh, vertices.Length, indices.Length);
    }

    private Mesh UploadMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool editable)
    {
        CheckRenderThread();
        MeshVertex3D.Validate(vertices, indices);
        var mesh = new Mesh(this, editable ? vertices.Length : 0);
        fixed (MeshVertex3D* data = vertices)
        fixed (uint* order = indices)
            Check(GnmNative.CreateMesh(device, data, vertices.Length, order, indices.Length, out mesh.Handle), "create mesh");
        return OwnMesh(mesh, vertices.Length, indices.Length);
    }

    private Mesh OwnMesh(Mesh mesh, int vertexCount, int indexCount)
    {
        try
        {
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertexCount, indexCount, mesh.JointCount != 0);
            meshes.Add(mesh);
            return mesh;
        }
        catch
        {
            mesh.Release();
            throw;
        }
    }

    private Mesh RequireMesh(IStaticMesh mesh)
    {
        CheckRenderThread();
        if (mesh is not Mesh geometry || geometry.Owner != this)
            throw new ArgumentException("Expected a mesh owned by this GNM device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Handle == 0, geometry);
        return geometry;
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        var geometry = RequireMesh(mesh);
        if (vertices.IsEmpty || vertices.Length != geometry.EditableCount)
            throw new ArgumentException("Expected a dynamic mesh with the original vertex count.", nameof(mesh));
        fixed (MeshVertex3D* data = vertices)
            Check(UpdateMesh(device, geometry.Handle, data, vertices.Length), "update mesh");
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckRenderThread();
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        var white = (Surface)RequireDevice(Context.WhiteImage);
        FlushDraws();
        Check(GnmNative.ClearDepth(device, target?.Handle ?? 0, white.Handle, depth), "clear depth");
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f) =>
        DrawMeshCore(mesh, default, default, worldViewProjection, texture, tint, alphaCutoff);

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (palette.IsEmpty) throw new ArgumentException("A skinned draw requires a joint palette.", nameof(palette));
        DrawMeshCore(mesh, palette, default, worldViewProjection, texture, tint, alphaCutoff);
    }

    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection,
        Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (!worlds.IsEmpty) DrawMeshCore(mesh, default, worlds, viewProjection, texture, tint, alphaCutoff);
    }

    private void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, ReadOnlySpan<Matrix4x4> instances,
        in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff)
    {
        var geometry = RequireMesh(mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
        texture ??= Context.WhiteImage;
        var image = (Surface)RequireDevice(texture);
        if (image == target || image == secondTarget)
            throw new ArgumentException("Cannot sample the active GNM target.", nameof(texture));

        Span<float> constants = stackalloc float[28];
        MemoryMarshal.Write(MemoryMarshal.AsBytes(constants), in worldViewProjection);
        var vectors = MemoryMarshal.Cast<float, Vector4>(constants);
        bool prepared = tint.W <= -1f;
        if (prepared) tint.W = -1 - tint.W;
        vectors[4] = tint;
        float sx = texture.Width * texture.InvScale / texture.TextureWidth;
        float sy = texture.Height * texture.InvScale / texture.TextureHeight;
        vectors[5] = new((float)texture.TextureX / texture.TextureWidth, (float)texture.TextureY / texture.TextureHeight, sx, sy);
        bool atlas = sx != 1 || sy != 1;
        vectors[6] = new(alphaCutoff, prepared ? 1 : 0, atlas ? .5f / texture.TextureWidth : 0,
            atlas ? .5f / texture.TextureHeight : 0);
        FlushDraws();
        fixed (float* data = constants)
        fixed (Matrix4x4* transforms = instances.IsEmpty ? palette : instances)
        {
            nint dst = target?.Handle ?? 0;
            if (!instances.IsEmpty)
            {
                for (int first = 0; first < instances.Length;)
                {
                    int count = Math.Min(instances.Length - first, MaxInstancesPerDraw);
                    Check(GnmNative.DrawInstances(device, dst, image.Handle, geometry.Handle, data, transforms + first,
                        count), "draw mesh instances");
                    first += count;
                }
            }
            else if (!palette.IsEmpty)
                Check(GnmNative.DrawSkinnedMesh(device, dst, image.Handle, geometry.Handle, data, transforms, palette.Length),
                    "draw skinned mesh");
            else
                Check(GnmNative.DrawMesh(device, dst, image.Handle, geometry.Handle, data), "draw mesh");
        }
    }
}
