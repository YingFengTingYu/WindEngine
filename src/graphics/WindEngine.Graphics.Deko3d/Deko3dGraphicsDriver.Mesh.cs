using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Deko3d;

public unsafe sealed partial class Deko3dGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<NativeMesh> ownedMeshes = new();

    public int MaxSkinJoints => 256;

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        var packed = GC.AllocateUninitializedArray<SkinnedVertex>(vertices.Length);
        for (int j = 0; j < packed.Length; j++) packed[j] = new(vertices[j], weights[j]);
        var mesh = new NativeMesh(this, 0, jointCount);
        fixed (SkinnedVertex* v = packed)
        fixed (uint* i = indices)
            mesh.Handle = Deko3dNative.CreateSkinnedMesh(v, checked((uint)vertices.Length * (uint)sizeof(SkinnedVertex)), i,
                (uint)indices.Length, (uint)jointCount);
        return OwnMesh(mesh, vertices.Length, indices.Length);
    }

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, false);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, true);

    private NativeMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamicVertices)
    {
        CheckMeshThread();
        MeshVertex3D.Validate(vertices, indices);
        var mesh = new NativeMesh(this, dynamicVertices ? vertices.Length : 0, 0);
        fixed (MeshVertex3D* v = vertices)
        fixed (uint* i = indices)
            mesh.Handle = Deko3dNative.CreateMesh(v, checked((uint)vertices.Length * (uint)sizeof(MeshVertex3D)), i, (uint)indices.Length);
        return OwnMesh(mesh, vertices.Length, indices.Length);
    }

    private NativeMesh OwnMesh(NativeMesh mesh, int vertices, int indices)
    {
        if (mesh.Handle == 0) throw new InvalidOperationException("deko3d mesh upload failed.");
        try
        {
            ownedMeshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices, indices, mesh.JointCount != 0);
            return mesh;
        }
        catch
        {
            mesh.Release();
            throw;
        }
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Driver != this)
            throw new ArgumentException("Mesh belongs to another deko3d device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Handle == 0, mesh);
        if (vertices.IsEmpty || geometry.EditableVertexCount != vertices.Length)
            throw new ArgumentException("Expected a dynamic mesh with the same vertex count.", nameof(mesh));
        fixed (MeshVertex3D* data = vertices)
            if (Deko3dNative.UpdateMesh(geometry.Handle, data, checked((uint)vertices.Length * (uint)sizeof(MeshVertex3D))) == 0)
                throw new InvalidOperationException("deko3d mesh update failed.");
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckMeshThread();
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        SubmitPendingDraws();
        ApplyScissor(false, default);
        if (Deko3dNative.ClearDepth(depth) == 0) throw new InvalidOperationException("deko3d depth attachment failed.");
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
        => DrawMeshCore(mesh, default, worldViewProjection, texture, tint, alphaCutoff);

    public int MaxInstancesPerDraw => 256;
    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(worlds.Length, MaxInstancesPerDraw);
            DrawMeshCore(mesh, default, viewProjection, texture, tint, alphaCutoff, worlds[..count]);
            worlds = worlds[count..];
        }
    }

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette,
        in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (palette.IsEmpty) throw new ArgumentException("A skinned draw requires a joint palette.", nameof(palette));
        DrawMeshCore(mesh, palette, worldViewProjection, texture, tint, alphaCutoff);
    }

    private void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette,
        in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff, ReadOnlySpan<Matrix4x4> instances = default)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Driver != this)
            throw new ArgumentException("Mesh belongs to another deko3d device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Handle == 0, mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));

        texture ??= GetWhitePixelImage();
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        Deko3dTexture source = GetTexture(texture);
        if (source.Owner != this) throw new ArgumentException("Texture belongs to another deko3d device.", nameof(texture));
        if (!IsScreenTarget && source == GetTexture(currentContext.Image))
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));

        SubmitPendingDraws();
        ApplyScissor(false, default);
        Span<float> constants = stackalloc float[64];
        constants.Clear();
        MemoryMarshal.Write(MemoryMarshal.AsBytes(constants), in worldViewProjection);
        var vectors = MemoryMarshal.Cast<float, Vector4>(constants);
        vectors[4] = tint;
        TextureRegion region = GetTextureRegion(texture, source);
        vectors[5] = new(region.OffsetX, source.IsRenderTarget ? 1 - region.OffsetY : region.OffsetY,
            region.ScaleX, source.IsRenderTarget ? -region.ScaleY : region.ScaleY);
        bool atlas = region.ScaleX != 1 || region.ScaleY != 1;
        vectors[6] = new(alphaCutoff, atlas ? region.ScaleX * source.Width : 0, region.ScaleY * source.Height, 0);
        fixed (float* data = constants)
        fixed (Matrix4x4* matrices = instances.IsEmpty ? palette : instances)
        {
            int result = !instances.IsEmpty ? Deko3dNative.DrawInstances(geometry.Handle, source.TextureId, data, matrices, (uint)instances.Length) :
                palette.IsEmpty ? Deko3dNative.DrawMesh(geometry.Handle, source.TextureId, data) :
                Deko3dNative.DrawSkinnedMesh(geometry.Handle, source.TextureId, data, matrices, (uint)palette.Length);
            if (result == 0) throw new InvalidOperationException("deko3d mesh draw failed.");
        }
    }

    private void CheckMeshThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!host.IsRenderThread) throw new InvalidOperationException("Use the graphics thread for static meshes.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SkinnedVertex(MeshVertex3D vertex, MeshSkinWeights skin)
    {
        public readonly MeshVertex3D Vertex = vertex;
        public readonly MeshSkinWeights Skin = skin;
    }

    private sealed class NativeMesh(Deko3dGraphicsDriver driver, int editableVertexCount, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        public Deko3dGraphicsDriver Driver => driver;
        internal readonly int EditableVertexCount = editableVertexCount;
        internal readonly int JointCount = jointCount;
        public nint Handle;

        public void Dispose()
        {
            if (Handle == 0) return;
            if (!driver.host.IsRenderThread)
            {
                driver.InvokeOnRenderThread(Dispose);
                return;
            }
            driver.ownedMeshes.Remove(this);
            Release();
        }

        public void Release()
        {
            Allocation.Release();
            Deko3dNative.DestroyMesh(Handle);
            Handle = 0;
        }
    }
}
