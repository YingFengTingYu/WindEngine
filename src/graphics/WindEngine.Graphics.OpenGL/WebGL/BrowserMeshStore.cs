using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.OpenGL.WebGL;

// Both browser drivers use the same synchronous WASM memory layout.
[StructLayout(LayoutKind.Sequential)]
internal struct BrowserMeshConstants(Matrix4x4 matrix, Vector4 tint, float cutoff)
{
    public Matrix4x4 Matrix = matrix;
    public Vector4 Tint = tint;
    public Vector4 Region = new(0, 0, 1, 1);
    public Vector4 Sampling = new(cutoff, 0.5f, 0.5f, 0);

    public void SetRegion(int width, int height, int x, int y, double w, double h, bool flipped)
    {
        Region = new((float)x / width, (float)y / height, (float)(w / width), (float)(h / height));
        Sampling.Y = 0.5f / width;
        Sampling.Z = 0.5f / height;
        Sampling.W = x != 0 || y != 0 || w != width || h != height ? 1 : 0;
        if (flipped)
        {
            Region.Y = 1 - Region.Y;
            Region.W = -Region.W;
        }
    }
}

internal sealed class BrowserMeshStore(GraphicsMemory memory, Func<nint, int, nint, int, int> upload,
    Func<nint, int, nint, int, int> uploadDynamic, Action<int, nint, int> update, Action<int> delete) : IDisposable
{
    private readonly HashSet<Handle> owned = [];

    public unsafe IStaticMesh Create(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic)
    {
        MeshVertex3D.Validate(vertices, indices);
        fixed (MeshVertex3D* v = &BclCompat.PinReadOnly(vertices))
        fixed (uint* i = &BclCompat.PinReadOnly(indices))
        {
            var handle = new Handle(this, dynamic ? vertices.Length : 0, 0);
            int id = (dynamic ? uploadDynamic : upload)((nint)v, vertices.Length, (nint)i, indices.Length);
            return Own(handle, id, vertices.Length, indices.Length);
        }
    }

    public unsafe IStaticMesh CreateSkinned(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount, int maxSkinJoints, Func<nint,int,nint,int,nint,int,int> uploadSkin)
    {
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, maxSkinJoints);
        var handle = new Handle(this, 0, jointCount);
        fixed (MeshVertex3D* v = &BclCompat.PinReadOnly(vertices))
        fixed (uint* i = &BclCompat.PinReadOnly(indices))
        fixed (MeshSkinWeights* w = &BclCompat.PinReadOnly(weights))
        {
            int id = uploadSkin((nint)v, vertices.Length, (nint)i, indices.Length, (nint)w, jointCount);
            if (id == -1) throw new NotSupportedException("The device cannot compile this skin palette.");
            return Own(handle, id, vertices.Length, indices.Length);
        }
    }

    private Handle Own(Handle handle, int id, int vertices, int indices)
    {
        if (id <= 0) throw new InvalidOperationException("Browser could not upload mesh geometry.");
        handle.Id = id;
        try { owned.Add(handle); }
        catch { handle.Release(); throw; }
        handle.IndexCount = indices;
        handle.Allocation = memory.TrackMesh(vertices, indices, handle.JointCount != 0);
        return handle;
    }

    public int GetId(IStaticMesh mesh)
    {
        var handle = RequireHandle(mesh);
        if (handle.JointCount != 0) throw new ArgumentException("A skinned mesh requires a palette.", nameof(mesh));
        return handle.Id;
    }

    public int GetSkinnedId(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette)
    {
        var handle = RequireHandle(mesh);
        if (handle.JointCount == 0) throw new ArgumentException("A skinned mesh is required.", nameof(mesh));
        MeshSkinWeights.ValidatePalette(palette, handle.JointCount);
        return handle.Id;
    }

    public unsafe void Update(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        Handle handle = RequireHandle(mesh);
        if (handle.DynamicVertexCount == 0) throw new ArgumentException("Mesh is immutable.", nameof(mesh));
        if (vertices.Length != handle.DynamicVertexCount) throw new ArgumentException("Dynamic mesh vertex count changed.", nameof(vertices));
        fixed (MeshVertex3D* data = &BclCompat.PinReadOnly(vertices)) update(handle.Id, (nint)data, vertices.Length);
    }

    internal int IndexCount(IStaticMesh mesh) => RequireHandle(mesh).IndexCount;

    private Handle RequireHandle(IStaticMesh mesh)
    {
        if (mesh is not Handle handle || handle.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        BclCompat.ThrowIfDisposed(handle.Id == 0, handle);
        return handle;
    }

    public void Dispose()
    {
        foreach (var handle in owned) handle.Release();
        owned.Clear();
    }

    private sealed class Handle(BrowserMeshStore owner, int dynamicVertexCount, int jointCount) : IStaticMesh
    {
        public readonly BrowserMeshStore Owner = owner;
        public int DynamicVertexCount => dynamicVertexCount;
        public int JointCount => jointCount;
        internal int IndexCount;
        public int Id;
        internal GraphicsMemory.BufferAllocation Allocation;
        public void Release()
        {
            if (Id == 0) return;
            Allocation.Release();
            Owner.Delete(Id);
            Id = 0;
        }
        public void Dispose()
        {
            Owner.owned.Remove(this);
            Release();
        }
    }

    private void Delete(int id) => delete(id);
}
