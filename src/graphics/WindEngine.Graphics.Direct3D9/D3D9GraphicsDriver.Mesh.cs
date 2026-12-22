using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Direct3D9.Bindings;

namespace WindEngine.Graphics.Direct3D9;

public unsafe sealed partial class D3D9GraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<NativeMesh> ownedMeshes = new();
    private VertexDeclaration meshDeclaration;
    private VertexShader meshVs;
    private VertexDeclaration instanceDeclaration;
    private VertexShader instanceVs;
    private VertexBuffer instanceBuffer;
    public int MaxInstancesPerDraw => HasShaders && hardwareVertexProcessing && (textureCaps.VertexShaderVersion & 0xffffu) >= 0x300 &&
        textureCaps.MaxStreams >= 2 && textureCaps.MaxStreamStride >= 64 ? 256 : 1;

    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(worlds.Length, MaxInstancesPerDraw);
            if (count == 1) DrawMesh(mesh, worlds[0] * viewProjection, texture, tint, alphaCutoff);
            else DrawMeshCore(mesh, default, viewProjection, texture, tint, alphaCutoff, worlds[..count]);
            worlds = worlds[count..];
        }
    }
    private VertexDeclaration skinDeclaration;
    private VertexShader skinVs;
    private bool hardwareVertexProcessing, skinShaderRejected;
    private const int SkinRegister = 8, SkinJointLimit = 62;
    public int MaxSkinJoints => HasShaders && hardwareVertexProcessing && !skinShaderRejected &&
        (textureCaps.VertexShaderVersion & 0xffffu) >= 0x200 && (textureCaps.PixelShaderVersion & 0xffffu) >= 0x200 &&
        textureCaps.MaxStreams >= 2 && textureCaps.MaxStreamStride >= sizeof(MeshVertex3D) &&
        textureCaps.MaxVertexShaderConst >= SkinRegister + 4 * SkinJointLimit ? SkinJointLimit : 0;
    private PixelShader meshPs;
    private Surface screenDepth;
    private Surface boundDepth;
    private NativeMesh boundMesh;
    private bool meshActive;
    private TextureFilter DefaultMipFilter => (textureCaps.TextureFilterCaps & 0x20000) != 0 ? TextureFilter.Linear
        : (textureCaps.TextureFilterCaps & 0x10000) != 0 ? TextureFilter.Point : TextureFilter.None;

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, false, default, 0);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, true, default, 0);

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        if (MaxSkinJoints == 0) throw new NotSupportedException("D3D9 hardware vertex skinning is unavailable.");
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        EnsureSkinShader();
        return CreateMesh(vertices, indices, false, weights, jointCount);
    }

    private IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        if (jointCount == 0) MeshVertex3D.Validate(vertices, indices);
        if ((uint)(vertices.Length - 1) > textureCaps.MaxVertexIndex || (uint)(indices.Length / 3) > textureCaps.MaxPrimitiveCount)
            throw new NotSupportedException("Mesh exceeds D3D9 device index or triangle limits.");
        EnsureMeshShaders();
        var mesh = new NativeMesh(this, vertices.Length, indices.Length / 3, dynamic, jointCount);
        try
        {
            mesh.Vertices = device.CreateVertexBuffer(checked(vertices.Length * sizeof(MeshVertex3D)),
                dynamic ? Usage.WriteOnly | Usage.Dynamic : Usage.WriteOnly, dynamic ? Pool.Default : Pool.Managed);
            mesh.Vertices.SetData(0, vertices, dynamic ? LockFlags.Discard : LockFlags.None);
            if (dynamic) mesh.LastVertices = vertices.ToArray();
            if (jointCount > 0)
            {
                mesh.Skin = device.CreateVertexBuffer(checked(weights.Length * sizeof(MeshSkinWeights)), Usage.WriteOnly, Pool.Managed);
                mesh.Skin.SetData(0, weights, LockFlags.None);
            }
            mesh.Indices = device.CreateIndexBuffer(checked(indices.Length * sizeof(uint)), Usage.WriteOnly, Format.Index32, Pool.Managed);
            mesh.Indices.SetData(0, indices, LockFlags.None);
            ownedMeshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, indices.Length, jointCount != 0);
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
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Vertices == null, mesh);
        if (!geometry.Dynamic) throw new ArgumentException("Mesh was created as static.", nameof(mesh));
        if (vertices.Length != geometry.VertexCount)
            throw new ArgumentException("Updated vertex count must match the original mesh.", nameof(vertices));
        geometry.Vertices.SetData(0, vertices, LockFlags.Discard);
        vertices.CopyTo(geometry.LastVertices);
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckMeshThread();
        if (!(depth >= 0f && depth <= 1f)) throw new ArgumentOutOfRangeException(nameof(depth));
        Flush();
        PrepareMeshTarget();
        device.Clear(ClearFlags.ZBuffer, default, depth, 0);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
        => DrawMeshCore(mesh, default, worldViewProjection, texture, tint, alphaCutoff);

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (palette.IsEmpty) throw new ArgumentException("A skinned draw requires a joint palette.", nameof(palette));
        DrawMeshCore(mesh, palette, worldViewProjection, texture, tint, alphaCutoff);
    }

    private void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image texture, Vector4 tint, float alphaCutoff, ReadOnlySpan<Matrix4x4> instances = default)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Vertices == null, mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));

        Flush();
        texture ??= whitePixel;
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        D3D9Texture source = GetTexture(texture);
        if (source.Owner != this) throw new ArgumentException("Texture belongs to a different graphics device.", nameof(texture));
        ObjectDisposedException.ThrowIf(source.IsDisposed, texture);
        if (!currentContext.IsScreen && ReferenceEquals(source, GetTexture(currentContext.Image)))
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));
        EnsureScene();
        PrepareMeshTarget();
        if (!meshActive)
        {
            meshActive = true;
            InvalidateBatchDeviceState();
            device.SetRenderState(RenderState.ZEnable, true);

            device.PixelShader = meshPs;
        }
        bool blended = alphaCutoff == MeshMaterial3D.Blended;
        device.SetRenderState(RenderState.ZWriteEnable, !blended);
        device.SetRenderState(RenderState.AlphaBlendEnable, blended);
        if (blended) ApplyBlendMode((int)DrawMode.Normal);
        if (!ReferenceEquals(boundMesh, geometry))
        {
            if (boundMesh == null || (boundMesh.Skin == null) != (geometry.Skin == null))
            {
                device.VertexDeclaration = geometry.Skin == null ? meshDeclaration : skinDeclaration;
                device.VertexShader = geometry.Skin == null ? meshVs : skinVs;
            }
            device.SetStreamSource(0, geometry.Vertices, 0, sizeof(MeshVertex3D));
            if (geometry.Skin != null || boundMesh?.Skin != null)
                device.SetStreamSource(1, geometry.Skin, 0, geometry.Skin == null ? 0 : sizeof(MeshSkinWeights));
            device.SetIndices(geometry.Indices);
            boundMesh = geometry;
        }
        device.SetTexture(0, source.Texture);
        Vector4 region = GetMeshTextureRegion(texture, source);
        bool atlas = region != new Vector4(0, 0, 1, 1) ||
            TextureLimits.Query(source.Width, source.Height).Support == FeatureSupport.Limited;
        var address = atlas ? TextureAddress.Clamp : TextureAddress.Wrap;
        device.SetSamplerState(0, SamplerState.AddressU, address);
        device.SetSamplerState(0, SamplerState.AddressV, address);
        device.SetSamplerState(0, SamplerState.MipFilter, atlas ? TextureFilter.None : DefaultMipFilter);
        Span<Vector4> vs = stackalloc Vector4[6];
        MemoryMarshal.Write(MemoryMarshal.AsBytes(vs), in worldViewProjection);
        vs[4] = tint;
        vs[5] = new(-1f / GetCurrentTargetWidth(), 1f / GetCurrentTargetHeight(), 0, 0);
        SetShaderConstants(MemoryMarshal.Cast<Vector4, RawVector4>(vs), true);
        if (!palette.IsEmpty)
            device.SetVertexShaderConstant(SkinRegister, MemoryMarshal.Cast<Matrix4x4, RawVector4>(palette));
        Span<Vector4> ps = stackalloc Vector4[2];
        ps[0] = region;
        ps[1] = new(alphaCutoff, .5f / source.StorageWidth, .5f / source.StorageHeight, atlas ? 1 : 0);
        SetShaderConstants(MemoryMarshal.Cast<Vector4, RawVector4>(ps), false);
        if (instances.IsEmpty)
        {
            device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, geometry.VertexCount, 0, geometry.TriangleCount);
            return;
        }
        EnsureInstanceStream();
        instanceBuffer.SetData(0, instances, LockFlags.None);
        device.VertexDeclaration = instanceDeclaration;
        device.VertexShader = instanceVs;
        try
        {
            device.SetStreamSource(1, instanceBuffer, 0, sizeof(Matrix4x4));
            device.SetStreamFrequency(0, 0x40000000u | (uint)instances.Length);
            device.SetStreamFrequency(1, 0x80000001u);
            device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, geometry.VertexCount, 0, geometry.TriangleCount);
        }
        finally
        {
            boundMesh = null;
            device.SetStreamFrequency(0, 1);
            device.SetStreamFrequency(1, 1);
            device.SetStreamSource(1, null, 0, 0);
        }
    }

    private static Vector4 GetMeshTextureRegion(Image image, D3D9Texture backing)
    {
        int x = 0, y = 0;
        Image source = image.GetRenderSource();
        for (Image view = image; view != null; view = view.ParentImage)
        {
            x += view.S;
            y += view.T;
            if (ReferenceEquals(view, source)) break;
        }
        return new(x / (float)backing.StorageWidth, y / (float)backing.StorageHeight,
            image.PixelWidth / (float)backing.StorageWidth, image.PixelHeight / (float)backing.StorageHeight);
    }

    private void CheckMeshThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!host.IsRenderThread) throw new InvalidOperationException("D3D9 mesh operations run on the render thread.");
    }

    private void PrepareMeshTarget()
    {
        if (currentContext != RenderDevice.CurrentTargets)
            throw new InvalidOperationException("Static meshes require a D3D9 render target.");
        ApplyScissor(false, default);
        if (currentContext.IsScreen)
        {
            BindDepth(ref screenDepth, presentParameters.BackBufferWidth, presentParameters.BackBufferHeight);
            return;
        }
        D3D9Texture target = GetTexture(currentContext.Image);
        if (!target.IsRenderTarget || target.Owner != this || target.IsDisposed)
            throw new InvalidOperationException("Static meshes require a live render target from this graphics device.");
        BindDepth(ref target.DepthSurface, target.StorageWidth, target.StorageHeight);
    }

    private void BindDepth(ref Surface surface, int width, int height)
    {
        bool initialize = surface == null;
        if (initialize) surface = device.CreateDepthSurface(width, height);
        if (!ReferenceEquals(boundDepth, surface))
        {
            device.SetDepthSurface(surface);
            boundDepth = surface;
        }
        if (initialize) device.Clear(ClearFlags.ZBuffer, default, 1f, 0);
    }

    private void UnbindDepth()
    {
        if (boundDepth == null) return;
        device.SetDepthSurface(null);
        boundDepth = null;
    }

    private void ReleaseTargetDepth(D3D9Texture texture)
    {
        if (texture.DepthSurface == null) return;
        if (ReferenceEquals(texture.DepthSurface, boundDepth)) UnbindDepth();
        texture.DepthSurface.Dispose();
        texture.DepthSurface = null;
    }

    private void EndMeshState()
    {
        if (!meshActive) return;
        device.SetRenderState(RenderState.ZEnable, false);
        device.SetRenderState(RenderState.ZWriteEnable, true);
        device.SetRenderState(RenderState.AlphaBlendEnable, true);
        device.SetSamplerState(0, SamplerState.AddressU, TextureAddress.Clamp);
        device.SetSamplerState(0, SamplerState.AddressV, TextureAddress.Clamp);
        device.SetSamplerState(0, SamplerState.MipFilter, DefaultMipFilter);
        device.SetTexture(0, null);
        device.VertexShader = null;
        device.PixelShader = null;
        device.SetStreamSource(0, null, 0, 0);
        if (boundMesh?.Skin != null) device.SetStreamSource(1, null, 0, 0);
        device.SetIndices(null);
        boundMesh = null;
        meshActive = false;
    }

    private void EnsureMeshShaders()
    {
        if (meshPs != null) return;
        if (!HasShaders)
            throw new NotSupportedException("Static meshes require D3D9 shader model 2.0.");
        try
        {
            meshDeclaration = device.CreateVertexDeclaration([
                new(0, 0, DeclarationType.Float3, DeclarationMethod.Default, DeclarationUsage.Position, 0),
                new(0, 12, DeclarationType.Float3, DeclarationMethod.Default, DeclarationUsage.Normal, 0),
                new(0, 24, DeclarationType.Float2, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 0),
                new(0, 32, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.Color, 0),
                VertexElement.VertexDeclarationEnd
            ]);
            meshVs = CreateVertexShader(D3D9MeshShaderBytecode.MeshVertexShader);
            meshPs = CreatePixelShader(D3D9MeshShaderBytecode.MeshPixelShader);
        }
        catch
        {
            ReleaseMeshShaders();
            throw;
        }
    }

    private void EnsureInstanceStream()
    {
        if (instanceBuffer != null) return;
        try
        {
            instanceDeclaration = device.CreateVertexDeclaration([
                new(0, 0, DeclarationType.Float3, DeclarationMethod.Default, DeclarationUsage.Position, 0),
                new(0, 12, DeclarationType.Float3, DeclarationMethod.Default, DeclarationUsage.Normal, 0),
                new(0, 24, DeclarationType.Float2, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 0),
                new(0, 32, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.Color, 0),
                new(1, 0, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 1),
                new(1, 16, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 2),
                new(1, 32, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 3),
                new(1, 48, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 4),
                VertexElement.VertexDeclarationEnd]);
            instanceVs = CreateVertexShader(D3D9MeshShaderBytecode.InstancedVertexShader);
            instanceBuffer = device.CreateVertexBuffer(256 * sizeof(Matrix4x4), Usage.WriteOnly, Pool.Managed);
        }
        catch
        {
            ReleaseInstanceStream();
            throw;
        }
    }

    private void ReleaseInstanceStream()
    {
        instanceBuffer?.Dispose(); instanceBuffer = null;
        instanceVs?.Dispose(); instanceVs = null;
        instanceDeclaration?.Dispose(); instanceDeclaration = null;
    }

    private void DeleteMesh(NativeMesh mesh)
    {
        if (ReferenceEquals(boundMesh, mesh))
        {
            device.SetIndices(null);
            device.SetStreamSource(0, null, 0, 0);
            if (mesh.Skin != null) device.SetStreamSource(1, null, 0, 0);
            boundMesh = null;
        }
        ownedMeshes.Remove(mesh);
        mesh.Release();
    }

    private void ReleaseMeshShaders()
    {
        ReleaseInstanceStream();
        skinVs?.Dispose();
        skinDeclaration?.Dispose();
        skinVs = null;
        skinDeclaration = null;
        meshPs?.Dispose();
        meshVs?.Dispose();
        meshDeclaration?.Dispose();
        meshPs = null;
        meshVs = null;
        meshDeclaration = null;
    }

    private void DisposeMeshResources()
    {
        EndMeshState();
        UnbindDepth();
        screenDepth?.Dispose();
        screenDepth = null;
        foreach (var target in resettableTextures) ReleaseTargetDepth(target);
        foreach (var mesh in ownedMeshes) mesh.Release();
        ownedMeshes.Clear();
        ReleaseMeshShaders();
    }

    private void EnsureSkinShader()
    {
        if (skinVs != null) return;
        VertexDeclaration declaration = null;
        try
        {
            // SHORT4 expands the four indices to exact floats. MaxSkinJoints fits within signed Int16.
            declaration = device.CreateVertexDeclaration([
                new(0, 0, DeclarationType.Float3, DeclarationMethod.Default, DeclarationUsage.Position, 0),
                new(0, 12, DeclarationType.Float3, DeclarationMethod.Default, DeclarationUsage.Normal, 0),
                new(0, 24, DeclarationType.Float2, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 0),
                new(0, 32, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.Color, 0),
                new(1, 0, DeclarationType.Short4, DeclarationMethod.Default, DeclarationUsage.BlendIndices, 0),
                new(1, 8, DeclarationType.Float4, DeclarationMethod.Default, DeclarationUsage.BlendWeight, 0),
                VertexElement.VertexDeclarationEnd
            ]);
            skinVs = CreateVertexShader(D3D9MeshShaderBytecode.SkinnedVertexShader);
            skinDeclaration = declaration;
        }
        catch (D3D9Exception error) when (unchecked((uint)error.HResult) is 0x8876086a or 0x8876086c)
        {
            skinShaderRejected = true;
            throw new NotSupportedException("The D3D9 driver rejected the skinned vertex format or shader.", error);
        }
        finally { if (skinVs == null) declaration?.Dispose(); }
    }

    private sealed class NativeMesh(D3D9GraphicsDriver owner, int vertexCount, int triangleCount, bool dynamic, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        public readonly bool Dynamic = dynamic;
        public readonly D3D9GraphicsDriver Owner = owner;
        public readonly int VertexCount = vertexCount;
        public readonly int TriangleCount = triangleCount;
        public readonly int JointCount = jointCount;
        public VertexBuffer Vertices;
        // Only dynamic vertex buffers live in D3DPOOL_DEFAULT. Static buffers survive Reset.
        public MeshVertex3D[] LastVertices;
        public VertexBuffer Skin;
        public IndexBuffer Indices;

        public void Dispose()
        {
            if (Indices == null) return;
            if (Owner.host.IsRenderThread) Owner.DeleteMesh(this);
            else Owner.InvokeOnD3D9Thread(Dispose);
        }

        public void Release()
        {
            Allocation.Release();
            Vertices?.Dispose();
            Skin?.Dispose();
            Indices?.Dispose();
            Vertices = null;
            LastVertices = null;
            Skin = null;
            Indices = null;
        }
    }
}
