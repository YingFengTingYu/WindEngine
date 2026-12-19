using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using static WindEngine.Graphics.Gnm.GnmNative;

namespace WindEngine.Graphics.Gnm;

public sealed unsafe partial class GnmGraphicsDriver : IDynamicMeshDevice
{
    private readonly HashSet<Mesh> meshes = new();

    private sealed class Mesh(GnmGraphicsDriver owner, int editableCount) : IStaticMesh
    {
        internal readonly GnmGraphicsDriver Owner = owner;
        internal readonly int EditableCount = editableCount;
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

    private Mesh UploadMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool editable)
    {
        CheckRenderThread();
        MeshVertex3D.Validate(vertices, indices);
        var mesh = new Mesh(this, editable ? vertices.Length : 0);
        fixed (MeshVertex3D* data = vertices)
        fixed (uint* order = indices)
            Check(GnmNative.CreateMesh(device, data, vertices.Length, order, indices.Length, out mesh.Handle), "create mesh");
        try
        {
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, indices.Length, false);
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

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff = 0f)
    {
        var geometry = RequireMesh(mesh);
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
            Check(GnmNative.DrawMesh(device, target?.Handle ?? 0, image.Handle, geometry.Handle, data), "draw mesh");
    }
}
