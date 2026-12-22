using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;

namespace WindEngine.Graphics.OpenGL.WebGL;

public sealed partial class WebGLGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly BrowserMeshStore meshStore;
    private int? maxInstances;
    public int MaxInstancesPerDraw => maxInstances ??= Math.Max(1, host.GetMaxMeshInstances());
    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(worlds.Length, MaxInstancesPerDraw);
            if (count == 1) DrawMesh(mesh, BclCompat.ReadAt(worlds,0) * viewProjection, texture, tint, alphaCutoff);
            else DrawMeshCore(mesh, meshStore.GetId(mesh), worlds[..count], viewProjection, texture, tint, alphaCutoff, true);
            worlds = worlds[count..];
        }
    }

    private int? maxSkinJoints;
    public int MaxSkinJoints => maxSkinJoints ??= host.GetMaxSkinJoints();

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        return meshStore.CreateSkinned(vertices, indices, weights, jointCount, MaxSkinJoints, host.CreateSkinnedMesh);
    }

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        return meshStore.Create(vertices, indices, false);
    }

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        return meshStore.Create(vertices, indices, true);
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        meshStore.Update(mesh, vertices);
    }

    public void ClearDepth(float depth = 1)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        SubmitPendingDraws();
        var target = ResolveTarget(renderDevice.CurrentTargets, true);
        host.ClearMeshDepth(target.Id, target.Width, target.Height, depth);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        DrawMeshCore(mesh, meshStore.GetId(mesh), default, worldViewProjection, texture, tint, alphaCutoff);
    }

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        DrawMeshCore(mesh, meshStore.GetSkinnedId(mesh, palette), palette, worldViewProjection, texture, tint, alphaCutoff);
    }

    private unsafe void DrawMeshCore(IStaticMesh mesh, int id, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff, bool instanced = false)
    {
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
        var target = ResolveTarget(renderDevice.CurrentTargets, true);
        var constants = new BrowserMeshConstants(worldViewProjection, tint, alphaCutoff);
        int imageId = 0;
        if (texture != null)
        {
            BclCompat.ThrowIfDisposed(texture.IsDisposed, texture);
            if (!TryResolveDeviceImage(texture, out var owner, out _, out _) || owner!.GraphicsDriver != this
                || !TryResolveTextureSource(texture, out var source))
                throw new ArgumentException("Texture belongs to a different graphics device.", nameof(texture));
            imageId = source.TextureId;
            if (renderDevice.CurrentTargets.ContainsTarget(texture)) throw new ArgumentException("Cannot sample the active render target.", nameof(texture));
            constants.SetRegion(source.Width, source.Height, source.OffsetX, source.OffsetY, source.SourceWidth, source.SourceHeight, source.FlipY);
        }
        SubmitPendingDraws();
        if (instanced)
        {
            fixed (Matrix4x4* transforms = &BclCompat.PinReadOnly(palette))
                host.DrawMeshInstances(id, target.Id, target.Width, target.Height, imageId, (nint)(&constants), (nint)transforms, palette.Length);
        }
        else if (palette.IsEmpty) host.DrawMesh(id, target.Id, target.Width, target.Height, imageId, (nint)(&constants));
        else fixed (Matrix4x4* p = &BclCompat.PinReadOnly(palette))
            host.DrawSkinnedMesh(id, target.Id, target.Width, target.Height, imageId, (nint)(&constants), (nint)p, palette.Length);
        RenderDevice.Recorder?.RecordDraw((long)meshStore.IndexCount(mesh) / 3 * (instanced ? palette.Length : 1), imageId);
        MarkTargetWritten(target);
    }
}
