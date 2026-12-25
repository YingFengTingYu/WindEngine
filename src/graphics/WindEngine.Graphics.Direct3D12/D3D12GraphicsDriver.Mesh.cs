using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Direct3D12.Interop;
using WindEngine.Graphics.Direct3D12.Bindings;
using D3D12Range = WindEngine.Graphics.Direct3D12.Bindings.Range;
using DxgiFormat = WindEngine.Graphics.Direct3D12.Bindings.Format;

namespace WindEngine.Graphics.Direct3D12;

public unsafe sealed partial class D3D12GraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<NativeMesh> ownedMeshes = new();
    private ComPtr<ID3D12RootSignature> meshSignature;
    private enum MeshProgram { Static, Skinned, Instanced }
    private readonly ComPtr<ID3D12PipelineState>[] opaquePipelines = new ComPtr<ID3D12PipelineState>[6];
    private readonly ComPtr<ID3D12PipelineState>[] blendedPipelines = new ComPtr<ID3D12PipelineState>[6];
    private ComPtr<ID3D12DescriptorHeap> depthHeap;
    private ComPtr<ID3D12Resource> screenDepth;
    private int depthDescriptorSize;
    private bool meshTargetBound;

    public int MaxSkinJoints => 256;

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

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        return UploadMesh(vertices, indices, false, weights, jointCount);
    }

    private IStaticMesh UploadMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        EnsureMeshPipeline();
        if (jointCount != 0 && !HasHandle(opaquePipelines[(int)MeshProgram.Skinned]))
            opaquePipelines[(int)MeshProgram.Skinned] = CreateMeshPipeline(true);
        NativeMesh mesh = new(this, checked((uint)indices.Length), jointCount);
        try
        {
            if (dynamic) mesh.DynamicVertices = vertices.ToArray();
            else
            {
                mesh.Vertices = UploadGeometry(MemoryMarshal.AsBytes(vertices), ResourceStates.VertexAndConstantBuffer);
                mesh.VertexView = new(mesh.Vertices.GetGPUVirtualAddress(), checked((uint)vertices.Length * (uint)sizeof(MeshVertex3D)), (uint)sizeof(MeshVertex3D));
            }
            if (jointCount != 0)
            {
                var bytes = MemoryMarshal.AsBytes(weights);
                mesh.Weights = UploadGeometry(bytes, ResourceStates.VertexAndConstantBuffer);
                mesh.WeightView = new(mesh.Weights.GetGPUVirtualAddress(), (uint)bytes.Length, (uint)sizeof(MeshSkinWeights));
            }
            mesh.Indices = UploadGeometry(MemoryMarshal.AsBytes(indices), ResourceStates.IndexBuffer);
            mesh.IndexView = new(mesh.Indices.GetGPUVirtualAddress(), checked(mesh.IndexCount * sizeof(uint)), DxgiFormat.FormatR32Uint);
            ownedMeshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, indices.Length, jointCount != 0);
            return mesh;
        }
        catch
        {
            RetireMesh(mesh);
            throw;
        }
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(!HasHandle(geometry.Indices), mesh);
        if (geometry.DynamicVertices == null) throw new ArgumentException("Mesh was created as static.", nameof(mesh));
        if (geometry.DynamicVertices.Length != vertices.Length)
            throw new ArgumentException("Updated vertex count must match the original mesh.", nameof(vertices));
        vertices.CopyTo(geometry.DynamicVertices);
        geometry.UploadGeneration = 0;
    }

    private void PrepareDynamicVertices(NativeMesh mesh)
    {
        EnsureCommandList();
        if (mesh.UploadGeneration == commandListGeneration) return;
        var bytes = MemoryMarshal.AsBytes(mesh.DynamicVertices.AsSpan());
        ref var page = ref ReserveUpload(bytes.Length, sizeof(float), out int offset);
        bytes.CopyTo(new Span<byte>(page.Data + offset, bytes.Length));
        mesh.VertexView = new(page.Resource.GetGPUVirtualAddress() + (ulong)offset, (uint)bytes.Length, (uint)sizeof(MeshVertex3D));
        mesh.UploadGeneration = commandListGeneration;
    }

    private ComPtr<ID3D12Resource> UploadGeometry(ReadOnlySpan<byte> bytes, ResourceStates finalState)
    {
        var description = CreateBufferDescription((ulong)bytes.Length);
        var staging = CreateCommittedResource(HeapType.Upload, description, ResourceStates.GenericRead, null);
        ComPtr<ID3D12Resource> result = default;
        try
        {
            void* mapped = null;
            Check(staging.Map(0, (D3D12Range*)null, &mapped));
            bytes.CopyTo(new Span<byte>(mapped, bytes.Length));
            staging.Unmap(0, (D3D12Range*)null);
            result = CreateCommittedResource(HeapType.Default, description, ResourceStates.CopyDest, null);
            EnsureCommandList();
            commandList.CopyBuffer(result, staging, (ulong)bytes.Length);
            TransitionResource(result, ResourceStates.CopyDest, finalState);
            return result;
        }
        catch
        {
            DeferResourceRelease(result);
            throw;
        }
        finally { DeferResourceRelease(staging); }
    }

    public void ClearDepth(float depth = 1)
    {
        CheckMeshThread();
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        EnsureMeshPipeline();
        Flush();
        EnsureCommandList();
        commandList.ClearDepthView(CurrentDepthView(), depth);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0)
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

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image? texture, Vector4 tint, float alphaCutoff = 0)
    {
        if (palette.IsEmpty) throw new ArgumentException("Skinned meshes require a joint palette.", nameof(palette));
        DrawMeshCore(mesh, palette, worldViewProjection, texture, tint, alphaCutoff);
    }

    private void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection,
        Image texture, Vector4 tint, float alphaCutoff, ReadOnlySpan<Matrix4x4> instances = default)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(!HasHandle(geometry.Indices), mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
        texture ??= GetWhitePixelImage();
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        D3D12Texture source = GetTexture(texture);
        if (source.Owner != this) throw new ArgumentException("Texture belongs to a different graphics device.", nameof(texture));
        ObjectDisposedException.ThrowIf(source.IsDisposed, texture);
        if (!currentContext.IsScreen && ReferenceEquals(source, GetTexture(currentContext.Image)))
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));
        Flush();
        // Reserve before binding state: exhausting a frame page closes the current command list.
        if (geometry.DynamicVertices != null) PrepareDynamicVertices(geometry);
        ulong paletteAddress = 0;
        var matrices = instances.IsEmpty ? palette : instances;
        if (!matrices.IsEmpty)
        {
            var bytes = MemoryMarshal.AsBytes(matrices);
            // Each draw keeps its own 256-byte-aligned CBV until this upload page's fence completes.
            ref var page = ref ReserveUpload(bytes.Length, 256, out int offset);
            bytes.CopyTo(new Span<byte>(page.Data + offset, bytes.Length));
            paletteAddress = page.Resource.GetGPUVirtualAddress() + (ulong)offset;
        }
        Transition(source, ResourceStates.PixelShaderResource);
        EnsureRenderTargetBound(forMeshes: true);
        bool blended = alphaCutoff == MeshMaterial3D.Blended;
        MeshProgram program = !instances.IsEmpty ? MeshProgram.Instanced : palette.IsEmpty ? MeshProgram.Static : MeshProgram.Skinned;
        int pipelineIndex = (int)program + (CurrentSampleCount > 1 ? 3 : 0);
        ref var pipeline = ref (blended ? blendedPipelines : opaquePipelines)[pipelineIndex];
        if (!HasHandle(pipeline)) pipeline = CreateMeshPipeline(!palette.IsEmpty, !instances.IsEmpty, blended, CurrentSampleCount);
        ApplyPipelineState(pipeline, D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
        ApplySrv(source.Srv);
        commandList.IASetVertexBuffers(0, 1, ref geometry.VertexView);
        if (!palette.IsEmpty)
            commandList.IASetVertexBuffers(1, 1, ref geometry.WeightView);
        if (!matrices.IsEmpty)
            commandList.SetGraphicsRootConstantBufferView(2, paletteAddress);
        commandList.IASetIndexBuffer(ref geometry.IndexView);
        TextureRegion region = GetTextureRegion(texture, source);
        MeshConstants constants = new()
        {
            ViewProjection = worldViewProjection,
            Tint = tint,
            Region = new(region.OffsetX, region.OffsetY, region.ScaleX, region.ScaleY),
            Sampling = new(alphaCutoff, region.TexelX * 0.5f, region.TexelY * 0.5f,
                region.OffsetX != 0 || region.OffsetY != 0 || region.ScaleX != 1 || region.ScaleY != 1 ? 1 : 0)
        };
        commandList.SetGraphicsRoot32BitConstants(0, (uint)sizeof(MeshConstants) / 4, &constants, 0);
        commandList.DrawIndexedInstanced(geometry.IndexCount, (uint)Math.Max(1, instances.Length), 0, 0, 0);
        RenderDevice.Recorder?.RecordDraw((long)geometry.IndexCount / 3 * Math.Max(1, instances.Length), source);
    }

    private CpuDescriptorHandle CurrentDepthView()
    {
        D3D12Texture target = currentContext.IsScreen ? null : GetTexture(currentContext.Image);
        if (target != null && (target.Owner != this || !target.IsRenderTarget || target.IsDisposed))
            throw new InvalidOperationException("Static meshes require a live render target from this device.");
        // Each offscreen color target owns its matching DSV slot until its retirement fence.
        CpuDescriptorHandle handle = Offset(depthHeap.GetCPUDescriptorHandleForHeapStart(), target?.RtvIndex ?? 0, depthDescriptorSize);
        ref var depth = ref (target == null ? ref screenDepth : ref target.Depth);
        if (!HasHandle(depth))
        {
            var desc = CreateTexture2DDescription(DxgiFormat.FormatD32Float, GetCurrentTargetWidth(), GetCurrentTargetHeight(), ResourceFlags.AllowDepthStencil);
            desc.SampleDesc = new SampleDesc(CurrentSampleCount, 0);
            ClearValue clear = new() { Format = DxgiFormat.FormatD32Float };
            clear.Anonymous.DepthStencil.Depth = 1;
            depth = CreateCommittedResource(HeapType.Default, desc, ResourceStates.DepthWrite, &clear);
            device.CreateDepthView(depth, handle);
        }
        return handle;
    }

    private void EnsureMeshPipeline()
    {
        if (HasHandle(opaquePipelines[(int)MeshProgram.Static])) return;
        try
        {
            meshSignature = CreateRootSignature(true);
            DescriptorHeapDesc heap = new(DescriptorHeapType.Dsv, RtvCapacity);
            Check(device.CreateDescriptorHeap(ref heap, out depthHeap));
            depthDescriptorSize = (int)device.GetDescriptorHandleIncrementSize(DescriptorHeapType.Dsv);
            opaquePipelines[(int)MeshProgram.Static] = CreateMeshPipeline(false);
        }
        catch
        {
            ReleaseMeshResources();
            throw;
        }
    }

    private ComPtr<ID3D12PipelineState> CreateMeshPipeline(bool skinned, bool instanced = false, bool blended = false, uint samples = 1)
    {
        byte[] vs = instanced ? D3D12MeshShaderBytecode.InstancedVertexShader : skinned ? D3D12MeshShaderBytecode.SkinnedVertexShader : D3D12MeshShaderBytecode.MeshVertexShader;
        byte[] ps = D3D12MeshShaderBytecode.MeshPixelShader;
        fixed (byte* vertex = vs, pixel = ps, position = "POSITION\0"u8, uv = "TEXCOORD\0"u8, normal = "NORMAL\0"u8, color = "COLOR\0"u8,
            joints = "BLENDINDICES\0"u8, weights = "BLENDWEIGHT\0"u8)
        {
            InputElementDesc* elements = stackalloc InputElementDesc[6]
            {
                new(position, 0, DxgiFormat.FormatR32G32B32Float, 0, 0, InputClassification.PerVertexData, 0),
                new(normal, 0, DxgiFormat.FormatR32G32B32Float, 0, 12, InputClassification.PerVertexData, 0),
                new(uv, 0, DxgiFormat.FormatR32G32Float, 0, 24, InputClassification.PerVertexData, 0),
                new(color, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 32, InputClassification.PerVertexData, 0),
                new(joints, 0, DxgiFormat.FormatR16G16B16A16Uint, 1, 0, InputClassification.PerVertexData, 0),
                new(weights, 0, DxgiFormat.FormatR32G32B32A32Float, 1, 8, InputClassification.PerVertexData, 0)
            };
            var desc = CreatePipelineStateDescription(elements, vertex, vs.Length, pixel, ps.Length, PrimitiveTopologyType.Triangle, samples);
            desc.InputLayout.NumElements = skinned ? 6u : 4u;
            desc.PRootSignature = meshSignature.Handle;
            desc.BlendState.RenderTarget[0].BlendEnable = blended;
            desc.DSVFormat = DxgiFormat.FormatD32Float;
            desc.DepthStencilState = new(true, blended ? DepthWriteMask.Zero : DepthWriteMask.All, ComparisonFunc.Less, false, 0, 0);
            Check(device.CreateGraphicsPipelineState(ref desc, out var result));
            return result;
        }
    }

    private void CheckMeshThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!host.IsRenderThread) throw new InvalidOperationException("D3D12 mesh operations run on the render thread.");
    }

    private void RetireMesh(NativeMesh mesh)
    {
        ownedMeshes.Remove(mesh);
        mesh.Allocation.Release();
        DeferResourceRelease(mesh.Vertices);
        DeferResourceRelease(mesh.Indices);
        DeferResourceRelease(mesh.Weights);
        mesh.DynamicVertices = null;
        mesh.Vertices = mesh.Indices = mesh.Weights = default;
    }

    private void ReleaseMeshResources()
    {
        foreach (NativeMesh mesh in ownedMeshes)
        {
            mesh.Allocation.Release();
            DisposeIfSet(mesh.Vertices);
            DisposeIfSet(mesh.Indices);
            DisposeIfSet(mesh.Weights);
            mesh.DynamicVertices = null;
            mesh.Vertices = mesh.Indices = mesh.Weights = default;
        }
        ownedMeshes.Clear();
        foreach (var state in opaquePipelines) DisposeIfSet(state);
        Array.Clear(opaquePipelines);
        foreach (var state in blendedPipelines) DisposeIfSet(state);
        Array.Clear(blendedPipelines);
        DisposeIfSet(meshSignature);
        DisposeIfSet(depthHeap);
        meshSignature = default;
        depthHeap = default;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MeshConstants
    {
        public Matrix4x4 ViewProjection;
        public Vector4 Tint, Region, Sampling;
    }

    private sealed class NativeMesh(D3D12GraphicsDriver owner, uint indexCount, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        internal readonly D3D12GraphicsDriver Owner = owner;
        internal readonly uint IndexCount = indexCount;
        internal readonly int JointCount = jointCount;
        internal MeshVertex3D[] DynamicVertices;
        internal ulong UploadGeneration;
        internal ComPtr<ID3D12Resource> Vertices, Indices, Weights;
        internal VertexBufferView VertexView, WeightView;
        internal IndexBufferView IndexView;
        public void Dispose()
        {
            if (!HasHandle(Indices)) return;
            Owner.CheckMeshThread();
            Owner.RetireMesh(this);
        }
    }
}
