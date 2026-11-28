using System.Numerics;

namespace WindEngine;

public sealed partial class WebGPUGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly BrowserMeshStore meshStore;
    private int? maxSkinJoints;
    public int MaxSkinJoints => maxSkinJoints ??= host.GetMaxSkinJoints();

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return meshStore.CreateSkinned(vertices, indices, weights, jointCount, MaxSkinJoints, host.CreateSkinnedMesh);
    }

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return meshStore.Create(vertices, indices, false);
    }

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return meshStore.Create(vertices, indices, true);
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        meshStore.Update(mesh, vertices);
    }

    public void ClearDepth(float depth = 1)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        SubmitPendingDraws();
        var target = ResolveTarget(renderDevice.GetCurrentContext(), true);
        host.ClearMeshDepth(target.Id, target.Width, target.Height, depth);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff = 0)
        => DrawMeshCore(mesh, default, false, worldViewProjection, texture, tint, alphaCutoff);

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image texture, Vector4 tint, float alphaCutoff = 0)
        => DrawMeshCore(mesh, palette, true, worldViewProjection, texture, tint, alphaCutoff);

    private unsafe void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, bool skinned,
        in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!(alphaCutoff >= 0 && alphaCutoff <= 1)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
        int id = skinned ? meshStore.GetSkinnedId(mesh, palette) : meshStore.GetId(mesh);
        var target = ResolveTarget(renderDevice.GetCurrentContext(), true);
        var constants = new BrowserMeshConstants(worldViewProjection, tint, alphaCutoff);
        int imageId = 0;
        if (texture != null)
        {
            ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
            if (!TryResolveDeviceImage(texture, out var owner, out _, out _) || owner!.GraphicsDriver != this
                || !TryResolveTextureSource(texture, out var source))
                throw new ArgumentException("Texture belongs to a different graphics device.", nameof(texture));
            imageId = source.TextureId;
            if (target.Id == imageId) throw new ArgumentException("Cannot sample the active render target.", nameof(texture));
            constants.SetRegion(source.Width, source.Height, source.OffsetX, source.OffsetY, source.SourceWidth, source.SourceHeight, source.FlipY);
        }
        SubmitPendingDraws();
        if (skinned)
        {
            fixed (Matrix4x4* joints = palette)
                host.DrawSkinnedMesh(id, target.Id, target.Width, target.Height, imageId, (nint)(&constants), (nint)joints, palette.Length);
        }
        else host.DrawMesh(id, target.Id, target.Width, target.Height, imageId, (nint)(&constants));
        MarkTargetWritten(target);
    }
}
