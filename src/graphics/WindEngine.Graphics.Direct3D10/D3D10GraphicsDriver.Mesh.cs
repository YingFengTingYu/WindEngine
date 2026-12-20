using WindEngine.Compatibility;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Direct3D10.Interop;
using WindEngine.Graphics.Direct3D10.Bindings;
using DxgiFormat = WindEngine.Graphics.Direct3D10.Bindings.Format;

namespace WindEngine.Graphics.Direct3D10;

public unsafe sealed partial class D3D10GraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<NativeMesh> ownedMeshes = new();
    private NativeMesh boundMesh;
    private ComPtr<ID3D10VertexShader> meshVertexShader;
    private ComPtr<ID3D10PixelShader> meshPixelShader;
    private ComPtr<ID3D10InputLayout> meshInputLayout;
    private ComPtr<ID3D10VertexShader> skinnedVertexShader;
    private ComPtr<ID3D10InputLayout> skinnedInputLayout;
    private ComPtr<ID3D10Buffer> skinPalette;
    private ComPtr<ID3D10Buffer> meshConstants;
    private MeshConstants lastMeshConstants;
    private bool meshConstantsValid;
    private ComPtr<ID3D10DepthStencilState> readOnlyDepth;
    private ComPtr<ID3D10SamplerState> meshSampler;
    private ComPtr<ID3D10DepthStencilView> screenDepthView;
    private nuint appliedDepthView;

    // Matches the 16 KiB MeshPalette cbuffer in Mesh.hlsl.
    public int MaxSkinJoints => Level9 ? 0 : 256;
    public int MaxInstancesPerDraw => Level9 ? 1 : 256;
    private ComPtr<ID3D10VertexShader> instanceShader;

    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (Level9)
        {
            foreach (ref readonly var world in worlds)
                DrawMesh(mesh, world * viewProjection, texture, tint, alphaCutoff);
            return;
        }
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(MaxInstancesPerDraw, worlds.Length);
            DrawMeshCore(mesh, default, viewProjection, texture, tint, alphaCutoff, worlds[..count]);
            worlds = worlds[count..];
        }
    }

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        if (Level9) throw new NotSupportedException("D3D10 GPU skinning requires feature level 10.0 or higher.");
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        return UploadMesh(vertices, indices, false, weights, jointCount);
    }

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, false);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, true);

    private IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic)
    {
        CheckMeshThread();
        MeshVertex3D.Validate(vertices, indices);
        return UploadMesh(vertices, indices, dynamic, default, 0);
    }

    private IStaticMesh UploadMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        EnsureMeshPipeline();
        NativeMesh mesh = new(this, checked((uint)indices.Length), dynamic ? vertices.Length : 0, jointCount);
        try
        {
            if (selectedFeatureLevel == D3DFeatureLevel.Level91)
            {
                // FL 9.1 has only 16-bit indices. Preserve triangle order for wider meshes
                // by expanding just those meshes and retaining the mapping for dynamic updates.
                if (vertices.Length > ushort.MaxValue)
                {
                    if (dynamic) mesh.ExpandedIndices = indices.ToArray();
                    else
                    {
                        var expanded = new MeshVertex3D[indices.Length];
                        ExpandVertices(vertices, indices, expanded);
                        vertices = expanded;
                    }
                }
                else
                {
                    var narrow = new ushort[indices.Length];
                    for (int i = 0; i < indices.Length; i++) narrow[i] = (ushort)indices[i];
                    mesh.Indices = CreateImmutableBuffer<ushort>(narrow, BindFlag.IndexBuffer);
                }
            }
            else mesh.Indices = CreateImmutableBuffer(indices, BindFlag.IndexBuffer);

            if (jointCount != 0)
            {
                EnsureSkinnedPipeline();
                var packed = GC.AllocateUninitializedArray<SkinnedVertex>(vertices.Length);
                for (int i = 0; i < packed.Length; i++) packed[i] = new(vertices[i], weights[i]);
                mesh.Vertices = CreateImmutableBuffer<SkinnedVertex>(packed, BindFlag.VertexBuffer);
            }
            else if (dynamic)
            {
                int count = mesh.ExpandedIndices?.Length ?? vertices.Length;
                CreateDynamicBuffer(checked((uint)count * (uint)sizeof(MeshVertex3D)), BindFlag.VertexBuffer, out mesh.Vertices);
                UpdateMeshVertices(mesh, vertices);
            }
            else mesh.Vertices = CreateImmutableBuffer(vertices, BindFlag.VertexBuffer);
            ownedMeshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(mesh.ExpandedIndices?.Length ?? vertices.Length,
                HasHandle(mesh.Indices) ? indices.Length : 0, jointCount != 0,
                selectedFeatureLevel == D3DFeatureLevel.Level91 ? sizeof(ushort) : sizeof(uint));
            return mesh;
        }
        catch
        {
            mesh.Release();
            throw;
        }
    }

    private static void ExpandVertices(ReadOnlySpan<MeshVertex3D> source, ReadOnlySpan<uint> indices, Span<MeshVertex3D> destination)
    {
        for (int i = 0; i < indices.Length; i++) destination[i] = source[(int)indices[i]];
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        BclCompat.ThrowIfDisposed(!HasHandle(geometry.Vertices), mesh);
        if (geometry.DynamicVertexCount == 0) throw new ArgumentException("Mesh was created as static.", nameof(mesh));
        if (vertices.Length != geometry.DynamicVertexCount)
            throw new ArgumentException("Updated vertex count must match the original mesh.", nameof(vertices));
        // Discard lets earlier draws keep the old buffer contents while this draw uses the next pose.
        if (geometry.ExpandedIndices is { } indices)
        {
            MappedSubresource mapped = default;
            Check(geometry.Vertices.Map(Bindings.Map.WriteDiscard, ref mapped));
            try { ExpandVertices(vertices, indices, new Span<MeshVertex3D>(mapped.PData, indices.Length)); }
            finally { geometry.Vertices.Unmap(); }
            return;
        }
        int offset = 0;
        UploadDynamicBuffer(geometry.Vertices, ref offset, vertices.Length, vertices);
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckMeshThread();
        if (!(depth >= 0f && depth <= 1f))
            throw new ArgumentOutOfRangeException(nameof(depth));
        Flush();
        device.ClearDepth(GetDepthView(), depth);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
        => DrawMeshCore(mesh, default, worldViewProjection, texture, tint, alphaCutoff);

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
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        BclCompat.ThrowIfDisposed(!HasHandle(geometry.Vertices), mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff))
            throw new ArgumentOutOfRangeException(nameof(alphaCutoff));

        Flush();
        texture ??= GetWhitePixelImage();
        BclCompat.ThrowIfDisposed(texture.IsDisposed, texture);
        D3D10Texture source = GetTexture(texture);
        if (source.Owner != this)
            throw new ArgumentException("Texture belongs to a different graphics device.", nameof(texture));
        BclCompat.ThrowIfDisposed(source.IsDisposed, texture);
        if (!currentContext.IsScreen && ReferenceEquals(source, GetTexture(currentContext.Image)))
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));
        BindRenderTarget(GetDepthView());
        BindMesh(geometry);
        bool blended = alphaCutoff == MeshMaterial3D.Blended;
        if (blended && !HasHandle(readOnlyDepth)) Check(device.CreateReadOnlyDepth(out readOnlyDepth));
        device.SetDepthState(blended ? readOnlyDepth : default);
        ApplyBlendState(blended ? blendState : replaceBlendState);
        ApplyScissor(false, default);
        ApplyShaderResource(source.ShaderView);

        TextureRegion region = GetTextureRegion(texture, source);
        bool atlas = region.OffsetX != 0 || region.OffsetY != 0 || region.ScaleX != 1 || region.ScaleY != 1;
        if (!fullNpot)
        {
            // Repeat in the shader when NPOT samplers are restricted to clamp.
            bool clamp = !BclCompat.IsPow2(source.Width) || !BclCompat.IsPow2(source.Height);
            atlas |= clamp;
            if (clamp) device.PSSetSamplers(0, 1, ref samplerState);
            else device.PSSetSamplers(0, 1, ref meshSampler);
        }
        MeshConstants constants = new()
        {
            WorldViewProjection = worldViewProjection,
            Tint = tint,
            UvOffsetScale = new(region.OffsetX, region.OffsetY, region.ScaleX, region.ScaleY),
            Sampling = atlas ? new(alphaCutoff, region.TexelX * 0.5f, region.TexelY * 0.5f, 1) :
                new(alphaCutoff, 0, 0, 0)
        };
        // The 2D pipeline binds its own constant buffer. Consecutive material draws
        // with identical shader inputs can reuse this buffer even if the texture changes.
        if (!meshConstantsValid || lastMeshConstants.WorldViewProjection != constants.WorldViewProjection ||
            lastMeshConstants.Tint != constants.Tint || lastMeshConstants.UvOffsetScale != constants.UvOffsetScale ||
            lastMeshConstants.Sampling != constants.Sampling)
        {
            MappedSubresource mapped = default;
            Check(meshConstants.Map(Bindings.Map.WriteDiscard, ref mapped));
            *(MeshConstants*)mapped.PData = constants;
            meshConstants.Unmap();
            lastMeshConstants = constants;
            meshConstantsValid = true;
        }
        if (!instances.IsEmpty)
        {
            EnsureSkinnedPipeline();
            if (!HasHandle(instanceShader))
            {
                byte[] code = D3D10MeshShaderBytecode.InstancedVertexShader;
                fixed (byte* data = code) Check(device.CreateVertexShader(data, (nuint)code.Length, ref instanceShader));
            }
            device.VSSetShader(instanceShader.Handle);
            appliedVertexShader = (nuint)instanceShader.Handle;
            device.VSSetConstantBuffers(1, 1, ref skinPalette);
            palette = instances;
        }
        if (!palette.IsEmpty)
        {
            // Discard preserves the pose used by any earlier draw of this shared mesh.
            MappedSubresource mapped = default;
            Check(skinPalette.Map(Bindings.Map.WriteDiscard, ref mapped));
            palette.CopyTo(new Span<Matrix4x4>(mapped.PData, palette.Length));
            skinPalette.Unmap();
        }
        if (Level9)
        {
            // Keep each triangle list within D3D_FL9_*_IA_PRIMITIVE_MAX_COUNT.
            uint maxIndices = selectedFeatureLevel == D3DFeatureLevel.Level91 ? 65535u * 3 : 1048575u * 3;
            for (uint start = 0; start < geometry.IndexCount; start += maxIndices)
            {
                uint count = Math.Min(geometry.IndexCount - start, maxIndices);
                if (HasHandle(geometry.Indices)) device.DrawIndexed(count, start, 0);
                else device.Draw(count, start);
            }
        }
        else if (instances.IsEmpty) device.DrawIndexed(geometry.IndexCount, 0, 0);
        else
        {
            device.DrawIndexedInstanced(geometry.IndexCount, (uint)instances.Length);
            boundMesh = null;
        }
    }

    private void BindMesh(NativeMesh mesh)
    {
        bool skinned = mesh.JointCount != 0;
        if (boundMesh == null || (boundMesh.JointCount != 0) != skinned)
        {
            var vs = skinned ? skinnedVertexShader : meshVertexShader;
            device.IASetInputLayout(skinned ? skinnedInputLayout : meshInputLayout);
            device.VSSetShader(vs.Handle);
            appliedVertexShader = (nuint)vs.Handle;
            if (skinned) device.VSSetConstantBuffers(1, 1, ref skinPalette);
        }
        if (boundMesh == null)
        {
            commonPipelineStateBound = false;
            device.IASetPrimitiveTopology(D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
            appliedPrimitiveTopology = D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist;
            appliedPrimitiveTopologyValid = true;
            device.PSSetShader(meshPixelShader.Handle);
            appliedPixelShader = (nuint)meshPixelShader.Handle;
            device.VSSetConstantBuffers(0, 1, ref meshConstants);
            device.PSSetConstantBuffers(0, 1, ref meshConstants);
            device.PSSetSamplers(0, 1, ref meshSampler);
        }
        if (!ReferenceEquals(boundMesh, mesh))
        {
            uint stride = (uint)(skinned ? sizeof(SkinnedVertex) : sizeof(MeshVertex3D)), offset = 0;
            device.IASetVertexBuffers(0, 1, ref mesh.Vertices, ref stride, ref offset);
            if (HasHandle(mesh.Indices))
                device.IASetIndexBuffer(mesh.Indices, selectedFeatureLevel == D3DFeatureLevel.Level91
                    ? DxgiFormat.FormatR16Uint : DxgiFormat.FormatR32Uint, 0);
            boundMesh = mesh;
        }
    }

    private ComPtr<ID3D10DepthStencilView> GetDepthView()
    {
        if (currentContext != RenderDevice.CurrentTargets)
            throw new InvalidOperationException("Static meshes require a D3D10 render target.");
        if (currentContext.IsScreen && OffscreenBuffer == null)
            return EnsureDepthView(ref screenDepthView, backBuffer);
        var target = GetTexture(currentContext.IsScreen ? OffscreenBuffer : currentContext.Image);
        if (target.Owner != this || !target.IsRenderTarget || target.IsDisposed)
            throw new InvalidOperationException("Static meshes require a live render target from this graphics device.");
        return EnsureDepthView(ref target.DepthView, HasHandle(target.MultisampleTexture) ? target.MultisampleTexture : target.Texture);
    }

    private DxgiFormat DepthFormat => Level9 ? DxgiFormat.FormatD16Unorm : DxgiFormat.FormatD32Float;

    private ComPtr<ID3D10DepthStencilView> EnsureDepthView(ref ComPtr<ID3D10DepthStencilView> view, ComPtr<ID3D10Texture2D> target)
    {
        if (HasHandle(view)) return view;
        Texture2DDesc description = target.GetDescription();
        description.Format = DepthFormat;
        description.MipLevels = 1;
        description.ArraySize = 1;
        description.Usage = Usage.Default;
        description.BindFlags = (uint)BindFlag.DepthStencil;
        description.CPUAccessFlags = 0;
        description.MiscFlags = 0;
        ComPtr<ID3D10Texture2D> depth = default;
        Check(device.CreateTexture2D(ref description, null, ref depth));
        try
        {
            Check(device.CreateDepthStencilView(depth, out view));
            device.ClearDepth(view, 1);
            return view;
        }
        finally { DisposeIfSet(depth); }
    }

    private void EnsureMeshPipeline()
    {
        if (HasHandle(meshConstants)) return;
        var vs = Level9 ? D3D10MeshShaderBytecodeLevel91.MeshVertexShader : D3D10MeshShaderBytecode.MeshVertexShader;
        var ps = Level9 ? D3D10MeshShaderBytecodeLevel91.MeshPixelShader : D3D10MeshShaderBytecode.MeshPixelShader;
        try
        {
            fixed (byte* vertex = vs, pixel = ps, position = "POSITION\0"u8, uv = "TEXCOORD\0"u8, normal = "NORMAL\0"u8, color = "COLOR\0"u8)
            {
                Check(device.CreateVertexShader(vertex, (nuint)vs.Length, ref meshVertexShader));
                Check(device.CreatePixelShader(pixel, (nuint)ps.Length, ref meshPixelShader));
                InputElementDesc* elements = stackalloc InputElementDesc[4]
                {
                    new(position, 0, DxgiFormat.FormatR32G32B32Float, 0, 0, InputClassification.PerVertexData, 0),
                    new(normal, 0, DxgiFormat.FormatR32G32B32Float, 0, 12, InputClassification.PerVertexData, 0),
                    new(uv, 0, DxgiFormat.FormatR32G32Float, 0, 24, InputClassification.PerVertexData, 0),
                    new(color, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 32, InputClassification.PerVertexData, 0)
                };
                Check(device.CreateInputLayout(elements, 4, vertex, (nuint)vs.Length, ref meshInputLayout));
            }
            SamplerDesc sampler = new()
            {
                Filter = Filter.MinMagMipLinear,
                AddressU = TextureAddressMode.Wrap,
                AddressV = TextureAddressMode.Wrap,
                AddressW = TextureAddressMode.Wrap,
                ComparisonFunc = Level9 ? ComparisonFunc.Never : ComparisonFunc.Always,
                MaxAnisotropy = 1,
                MaxLOD = float.MaxValue
            };
            Check(device.CreateSamplerState(ref sampler, ref meshSampler));
            CreateDynamicBuffer((uint)sizeof(MeshConstants), BindFlag.ConstantBuffer, out meshConstants);
        }
        catch
        {
            ReleaseMeshPipeline();
            throw;
        }
    }

    private void EnsureSkinnedPipeline()
    {
        if (HasHandle(skinPalette)) return;
        var vs = D3D10MeshShaderBytecode.SkinnedVertexShader;
        try
        {
            fixed (byte* vertex = vs, position = "POSITION\0"u8, uv = "TEXCOORD\0"u8, normal = "NORMAL\0"u8, color = "COLOR\0"u8,
                joints = "BLENDINDICES\0"u8, weights = "BLENDWEIGHT\0"u8)
            {
                Check(device.CreateVertexShader(vertex, (nuint)vs.Length, ref skinnedVertexShader));
                InputElementDesc* elements = stackalloc InputElementDesc[6]
                {
                    new(position, 0, DxgiFormat.FormatR32G32B32Float, 0, 0, InputClassification.PerVertexData, 0),
                    new(normal, 0, DxgiFormat.FormatR32G32B32Float, 0, 12, InputClassification.PerVertexData, 0),
                    new(uv, 0, DxgiFormat.FormatR32G32Float, 0, 24, InputClassification.PerVertexData, 0),
                    new(color, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 32, InputClassification.PerVertexData, 0),
                    new(joints, 0, DxgiFormat.FormatR16G16B16A16Uint, 0, 48, InputClassification.PerVertexData, 0),
                    new(weights, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 56, InputClassification.PerVertexData, 0)
                };
                Check(device.CreateInputLayout(elements, 6, vertex, (nuint)vs.Length, ref skinnedInputLayout));
            }
            CreateDynamicBuffer((uint)(sizeof(Matrix4x4) * MaxSkinJoints), BindFlag.ConstantBuffer, out skinPalette);
        }
        catch
        {
            ReleaseSkinnedPipeline();
            throw;
        }
    }

    private void ReleaseSkinnedPipeline()
    {
        DisposeIfSet(skinPalette);
        DisposeIfSet(skinnedInputLayout);
        DisposeIfSet(skinnedVertexShader);
        skinPalette = default;
        skinnedInputLayout = default;
        skinnedVertexShader = default;
    }

    private ComPtr<ID3D10Buffer> CreateImmutableBuffer<T>(ReadOnlySpan<T> data, BindFlag flags) where T : unmanaged
    {
        BufferDesc description = new()
        {
            ByteWidth = checked((uint)data.Length * (uint)sizeof(T)),
            Usage = Usage.Immutable,
            BindFlags = (uint)flags
        };
        fixed (T* pointer = data)
        {
            SubresourceData initial = new() { PSysMem = pointer };
            ComPtr<ID3D10Buffer> buffer = default;
            Check(device.CreateBuffer(ref description, &initial, ref buffer));
            return buffer;
        }
    }

    private void CheckMeshThread()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!host.IsRenderThread) throw new InvalidOperationException("D3D10 mesh operations run on the render thread.");
    }

    private void DeleteMesh(NativeMesh mesh)
    {
        if (ReferenceEquals(boundMesh, mesh))
        {
            ComPtr<ID3D10Buffer> empty = default;
            uint stride = 0, offset = 0;
            device.IASetVertexBuffers(0, 1, ref empty, ref stride, ref offset);
            device.IASetIndexBuffer(empty, DxgiFormat.FormatR32Uint, 0);
            boundMesh = null;
        }
        ownedMeshes.Remove(mesh);
        mesh.Release();
    }

    private void ReleaseMeshPipeline()
    {
        ReleaseSkinnedPipeline();
        DisposeIfSet(readOnlyDepth);
        readOnlyDepth = default;
        DisposeIfSet(instanceShader);
        instanceShader = default;
        meshConstantsValid = false;
        DisposeIfSet(meshConstants);
        DisposeIfSet(meshSampler);
        DisposeIfSet(meshInputLayout);
        DisposeIfSet(meshPixelShader);
        DisposeIfSet(meshVertexShader);
        meshConstants = default;
        meshSampler = default;
        meshInputLayout = default;
        meshPixelShader = default;
        meshVertexShader = default;
    }

    private void DisposeMeshResources()
    {
        foreach (var mesh in ownedMeshes) mesh.Release();
        ownedMeshes.Clear();
        boundMesh = null;
        ReleaseMeshPipeline();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MeshConstants
    {
        public Matrix4x4 WorldViewProjection;
        public Vector4 Tint;
        public Vector4 UvOffsetScale;
        public Vector4 Sampling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SkinnedVertex(MeshVertex3D vertex, MeshSkinWeights skin)
    {
        public readonly MeshVertex3D Vertex = vertex;
        public readonly MeshSkinWeights Skin = skin;
    }

    private sealed class NativeMesh(D3D10GraphicsDriver owner, uint indexCount, int dynamicVertexCount, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        public readonly int JointCount = jointCount;
        public readonly int DynamicVertexCount = dynamicVertexCount;
        public readonly D3D10GraphicsDriver Owner = owner;
        public readonly uint IndexCount = indexCount;
        public uint[] ExpandedIndices;
        public ComPtr<ID3D10Buffer> Vertices;
        public ComPtr<ID3D10Buffer> Indices;

        public void Dispose()
        {
            if (!HasHandle(Vertices)) return;
            if (Owner.host.IsRenderThread) Owner.DeleteMesh(this);
            else Owner.InvokeOnD3D10Thread(Dispose);
        }

        public void Release()
        {
            Allocation.Release();
            DisposeIfSet(Indices);
            DisposeIfSet(Vertices);
            Indices = default;
            Vertices = default;
        }
    }
}
