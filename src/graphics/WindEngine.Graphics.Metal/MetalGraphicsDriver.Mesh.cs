using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
#if !VISIONOS
using Foundation;
using global::Metal;
#endif
using System.Numerics;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Metal;

public unsafe sealed partial class MetalGraphicsDriver : ISkinnedMeshDevice
{
    private HashSet<NativeMesh>? meshes;
    private IMTLTexture? screenMeshDepth;
    private IMTLRenderPipelineState? meshPipeline;
    private IMTLRenderPipelineState? skinnedPipeline, instancePipeline;
    private IMTLDepthStencilState? meshDepthState, readOnlyDepth;
    private readonly IMTLRenderPipelineState?[] blendedPipelines = new IMTLRenderPipelineState?[3];
    private readonly IMTLRenderPipelineState?[] multisampleMeshes = new IMTLRenderPipelineState?[6];
    private IMTLSamplerState? meshSampler;
    private bool meshPass;

    public int MaxSkinJoints => ShaderApiVersion >= 200 ? 256 : 0;

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        if (MaxSkinJoints == 0) throw new NotSupportedException("Metal GPU skinning requires MSL 2.0 or later.");
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        return UploadMesh(vertices, indices, false, weights, jointCount);
    }

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, false);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, true);

    private NativeMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamicVertices)
    {
        CheckMeshThread();
        MeshVertex3D.Validate(vertices, indices);
        return UploadMesh(vertices, indices, dynamicVertices, default, 0);
    }

    private NativeMesh UploadMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        bool dynamicVertices, ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        EnsureMeshPipeline();
        if (jointCount != 0) skinnedPipeline ??= CreateMeshPipeline(true);
        meshes ??= [];
        NativeMesh mesh = new(this, (nuint)indices.Length, jointCount);
        try
        {
            if (dynamicVertices) mesh.EditableVertices = vertices.ToArray();
            else mesh.Vertices = UploadMeshBuffer(vertices);
            mesh.Indices = UploadMeshBuffer(indices);
            if (jointCount != 0) mesh.SkinWeights = UploadMeshBuffer(weights);
            meshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, indices.Length, jointCount != 0);
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different Metal device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Indices == null, mesh);
        if (geometry.EditableVertices == null || geometry.EditableVertices.Length != vertices.Length)
            throw new ArgumentException("Expected a dynamic mesh with the same vertex count.", nameof(mesh));
        vertices.CopyTo(geometry.EditableVertices);
        geometry.UploadGeneration = -1;
    }

    private IMTLBuffer UploadMeshBuffer<T>(ReadOnlySpan<T> values) where T : unmanaged
    {
        nuint size = checked((nuint)values.Length * (nuint)sizeof(T));
        var buffer = device.CreateBuffer(size, MTLResourceOptions.StorageModeShared | MTLResourceOptions.CpuCacheModeWriteCombined)
            ?? throw new InvalidOperationException("Metal failed to allocate static mesh geometry.");
        values.CopyTo(new Span<T>((void*)buffer.Contents, values.Length));
        return buffer;
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckMeshThread();
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        Flush(MetalFlushReason.Clear);
        SubmitPendingDraws();
        BeginMeshPass(depth);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff = 0f)
        => DrawMeshCore(mesh, default, worldViewProjection, texture, tint, alphaCutoff);

    // The generated instance shader uses [[base_instance]], unavailable on Apple1/2.
    public int MaxInstancesPerDraw => features.Instancing ? 256 : 1;

    public void DrawInstances(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, Image texture, Vector4 tint, float alphaCutoff = 0)
    {
        if (MaxInstancesPerDraw == 1)
        {
            foreach (ref readonly var world in worlds)
                DrawMesh(mesh, world * viewProjection, texture, tint, alphaCutoff);
            return;
        }
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(worlds.Length, MaxInstancesPerDraw);
            DrawMeshCore(mesh, default, viewProjection, texture, tint, alphaCutoff, worlds[..count]);
            worlds = worlds[count..];
        }
    }

    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette,
        in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff = 0f)
    {
        if (palette.IsEmpty) throw new ArgumentException("A skinned draw requires a joint palette.", nameof(palette));
        DrawMeshCore(mesh, palette, worldViewProjection, texture, tint, alphaCutoff);
    }

    private void DrawMeshCore(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette,
        in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff, ReadOnlySpan<Matrix4x4> instances = default)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different Metal device.", nameof(mesh));
        ObjectDisposedException.ThrowIf(geometry.Indices == null, mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
        texture ??= GetWhitePixelImage();
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        if (texture.GetRenderSource() is not MetalDeviceImage source || source.Owner != this)
            throw new ArgumentException("Texture belongs to a different Metal device.", nameof(texture));
        ObjectDisposedException.ThrowIf(source.IsDisposed, texture);
        if (!IsScreenTarget && ReferenceEquals(source.Texture, GetTexture(currentContext.Image)))
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));

        Flush(MetalFlushReason.DrawBoundary);
        SubmitPendingDraws();
        if (!meshPass) BeginMeshPass(null);
        if (encoder == null) return;
        var pipeline = !instances.IsEmpty ? (instancePipeline ??= CreateMeshPipeline(false, true)) : palette.IsEmpty ? meshPipeline : skinnedPipeline;
        bool blended = alphaCutoff == MeshMaterial3D.Blended;
        if (blended)
            pipeline = blendedPipelines[!instances.IsEmpty ? 2 : palette.IsEmpty ? 0 : 1] ??= CreateMeshPipeline(!palette.IsEmpty, !instances.IsEmpty, true);
        if (this.multisampleTarget != null)
        {
            int index = (!instances.IsEmpty ? 2 : palette.IsEmpty ? 0 : 1) + (blended ? 3 : 0);
            pipeline = multisampleMeshes[index] ??= CreateMeshPipeline(!palette.IsEmpty, !instances.IsEmpty, blended, CurrentSampleCount);
        }
        if (!ReferenceEquals(appliedPipelineState, pipeline))
        {
            ApplyPipelineState(pipeline!);
            encoder.SetDepthStencilState(blended ? readOnlyDepth! : meshDepthState!);
        }
        ApplyFragmentTexture(source.Texture.Texture);
        ApplyFragmentSampler(meshSampler!);
        var matrices = instances.IsEmpty ? palette : instances;
        if (matrices.IsEmpty) BindMeshVertices(geometry);
        else
        {
            // Queued draws retain distinct, aligned palette slices until their command buffer completes.
            var buffer = AllocateVertexUploadBuffer(checked(matrices.Length * sizeof(Matrix4x4)), out var offset);
            matrices.CopyTo(new Span<Matrix4x4>((byte*)buffer.Contents + offset, matrices.Length));
            encoder.SetVertexBuffer(buffer, offset, 1);
            BindMeshVertices(geometry, 2);
            if (!palette.IsEmpty) encoder.SetVertexBuffer(geometry.SkinWeights!, 0, 3);
        }
        TextureRegion region = GetTextureRegion(texture, source.Texture);
        MeshConstants constants = new()
        {
            Matrix = worldViewProjection,
            Tint = tint,
            UvOffsetScale = new(region.OffsetX, region.OffsetY, region.ScaleX, region.ScaleY),
            Sampling = new(alphaCutoff, region.TexelX * 0.5f, region.TexelY * 0.5f,
                region.OffsetX != 0 || region.OffsetY != 0 || region.ScaleX != 1 || region.ScaleY != 1 ? 1 : 0)
        };
        SetVertexBytes((nint)(&constants), sizeof(MeshConstants), 0);
        SetFragmentBytes((nint)(&constants), sizeof(MeshConstants), 0);
        encoder.DrawIndexedPrimitives(MTLPrimitiveType.Triangle, geometry.Count, MTLIndexType.UInt32, geometry.Indices!, 0, (nuint)Math.Max(instances.Length, 1));
        if (frameStatsInterval > 0)
        {
            frameStats.DrawCalls++;
            frameStats.IndexCount += (long)geometry.Count;
        }
    }

    private void BindMeshVertices(NativeMesh mesh, nuint slot = 1)
    {
        if (mesh.EditableVertices is { } vertices &&
            (vertexUploadFrameIndex < 0 || mesh.UploadGeneration != vertexUploadGeneration))
        {
            int bytes = checked(vertices.Length * sizeof(MeshVertex3D));
            mesh.Vertices = AllocateVertexUploadBuffer(bytes, out mesh.Offset);
            vertices.AsSpan().CopyTo(new Span<MeshVertex3D>((byte*)mesh.Vertices.Contents + mesh.Offset, vertices.Length));
            mesh.UploadGeneration = vertexUploadGeneration;
        }
        encoder!.SetVertexBuffer(mesh.Vertices!, mesh.Offset, slot);
    }

    private void BeginMeshPass(float? clearDepth)
    {
        EndEncoder();
        using var pass = CreateRenderPassDescriptor(MTLLoadAction.Load, Color.Black);
        MetalTexture? target = IsScreenTarget ? null : GetTexture(currentContext.Image);
        IMTLTexture? color = IsScreenTarget ? drawableTexture : target!.Texture;
        if (color == null) return;
        ref IMTLTexture? depth = ref (target == null ? ref screenMeshDepth : ref target.MeshDepth);
        if (depth == null || depth.Width != color.Width || depth.Height != color.Height)
        {
            using var descriptor = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.Depth32Float, color.Width, color.Height, false);
            descriptor.StorageMode = MTLStorageMode.Private;
            descriptor.Usage = MTLTextureUsage.RenderTarget;
            if (CurrentSampleCount > 1)
            {
                descriptor.TextureType = MTLTextureType.k2DMultisample;
                descriptor.SampleCount = CurrentSampleCount;
            }
            var replacement = device.CreateTexture(descriptor) ?? throw new InvalidOperationException("Metal failed to allocate a mesh depth target.");
            depth?.Dispose();
            depth = replacement;
            clearDepth ??= 1f;
        }
        var attachment = pass.DepthAttachment ?? throw new InvalidOperationException("Metal depth attachment descriptor is unavailable.");
        attachment.Texture = depth;
        attachment.LoadAction = clearDepth.HasValue ? MTLLoadAction.Clear : MTLLoadAction.Load;
        attachment.ClearDepth = clearDepth ?? 1;
        attachment.StoreAction = MTLStoreAction.Store;
        encoder = CreateEncoder(pass) ?? throw new InvalidOperationException("Metal failed to begin a mesh render pass.");
        meshPass = true;
    }

    private void EnsureMeshPipeline()
    {
        // Compile during model upload, before normal presentation starts borrowing drawables.
        meshPipeline ??= CreateMeshPipeline(false);
        if (meshDepthState == null)
        {
            using MTLDepthStencilDescriptor state = new() { DepthCompareFunction = MTLCompareFunction.Less, DepthWriteEnabled = true };
            meshDepthState = device.CreateDepthStencilState(state) ?? throw new InvalidOperationException("Metal failed to create mesh depth state.");
            state.DepthWriteEnabled = false;
            readOnlyDepth = device.CreateDepthStencilState(state) ?? throw new InvalidOperationException("Metal failed to create read-only depth state.");
        }
        meshSampler ??= CreateSamplerState(MTLSamplerAddressMode.Repeat);
    }

    private IMTLRenderPipelineState CreateMeshPipeline(bool skinned, bool instanced = false, bool blended = false, nuint samples = 1)
    {
        using var vertex = instanced ? CreateMeshFunction("Mesh.instance.metal", "VSInstanced") : skinned ? CreateMeshFunction("Mesh.skin.metal", "VSSkinned") : CreateMeshFunction("Mesh.vert.metal", "VSMain");
        using var fragment = CreateMeshFunction("Mesh.frag.metal", "PSMain");
        using MTLVertexDescriptor layout = new();
        nint geometrySlot = skinned || instanced ? 2 : 1;
        SetMeshAttribute<MeshVertex3D>(layout, 0, MTLVertexFormat.Float3, geometrySlot, nameof(MeshVertex3D.Position));
        SetMeshAttribute<MeshVertex3D>(layout, 1, MTLVertexFormat.Float2, geometrySlot, nameof(MeshVertex3D.TexCoord));
        SetMeshAttribute<MeshVertex3D>(layout, 2, MTLVertexFormat.Float4, geometrySlot, nameof(MeshVertex3D.Color));
        SetMeshAttribute<MeshVertex3D>(layout, 3, MTLVertexFormat.Float3, geometrySlot, nameof(MeshVertex3D.Normal));
        layout.Layouts[geometrySlot].Stride = (nuint)sizeof(MeshVertex3D);
        layout.Layouts[geometrySlot].StepFunction = MTLVertexStepFunction.PerVertex;
        if (skinned)
        {
            SetMeshAttribute<MeshSkinWeights>(layout, 4, MTLVertexFormat.UShort4, 3, nameof(MeshSkinWeights.A));
            SetMeshAttribute<MeshSkinWeights>(layout, 5, MTLVertexFormat.Float4, 3, nameof(MeshSkinWeights.Weights));
            layout.Layouts[3].Stride = (nuint)sizeof(MeshSkinWeights);
            layout.Layouts[3].StepFunction = MTLVertexStepFunction.PerVertex;
        }
        using MTLRenderPipelineDescriptor descriptor = new()
        {
            VertexFunction = vertex,
            FragmentFunction = fragment,
            VertexDescriptor = layout,
            DepthAttachmentPixelFormat = MTLPixelFormat.Depth32Float,
            RasterSampleCount = samples
        };
        var color = descriptor.ColorAttachments[0];
        ConfigureColorAttachment(color, blended, DrawMode.Normal);
        return device.CreateRenderPipelineState(descriptor, out var error)
            ?? throw new InvalidOperationException("Metal mesh pipeline creation failed: " + error?.LocalizedDescription);
    }

    private IMTLFunction CreateMeshFunction(string resourceFile, string entry)
    {
        using var source = typeof(MetalGraphicsDriver).Assembly.GetManifestResourceStream("WindEngine.Graphics.Metal." + resourceFile)
            ?? throw new InvalidDataException("Missing built-in Metal mesh shader " + resourceFile);
        using StreamReader reader = new(source);
        using var library = CompileShader(reader.ReadToEnd(), "mesh");
        return library.CreateFunction(entry) ?? throw new InvalidOperationException("Missing Metal mesh function " + entry);
    }

    private static void SetMeshAttribute<T>(MTLVertexDescriptor layout, nint index, MTLVertexFormat format, nint slot, string field) where T : unmanaged
    {
        var attribute = layout.Attributes[index];
        attribute.BufferIndex = (nuint)slot;
        attribute.Offset = (nuint)Marshal.OffsetOf<T>(field);
        attribute.Format = format;
    }

    private void CheckMeshThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!NSThread.IsMain) throw new InvalidOperationException("Static meshes require the Metal render thread.");
    }

    private void DisposeMeshResources()
    {
        if (meshes != null)
        {
            foreach (NativeMesh mesh in meshes) mesh.Dispose();
            meshes.Clear();
        }
        screenMeshDepth?.Dispose();
        meshPipeline?.Dispose();
        skinnedPipeline?.Dispose();
        instancePipeline?.Dispose();
        foreach (var pipeline in blendedPipelines) pipeline?.Dispose();
        foreach (var pipeline in multisampleMeshes) pipeline?.Dispose();
        readOnlyDepth?.Dispose();
        meshDepthState?.Dispose();
        meshSampler?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MeshConstants
    {
        internal Matrix4x4 Matrix;
        internal Vector4 Tint, UvOffsetScale, Sampling;
    }

    private sealed class NativeMesh(MetalGraphicsDriver owner, nuint count, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        internal readonly MetalGraphicsDriver Owner = owner;
        internal readonly nuint Count = count;
        internal readonly int JointCount = jointCount;
        internal IMTLBuffer? Vertices, Indices, SkinWeights;
        internal MeshVertex3D[]? EditableVertices;
        internal nuint Offset;
        internal long UploadGeneration = -1;
        public void Dispose()
        {
            if (Vertices == null && Indices == null) return;
            if (!Owner.disposed)
            {
                Owner.CheckMeshThread();
                Owner.meshes?.Remove(this);
            }
            Allocation.Release();
            if (EditableVertices == null) Vertices?.Dispose();
            EditableVertices = null;
            Indices?.Dispose();
            SkinWeights?.Dispose();
            SkinWeights = null;
            Vertices = null;
            Indices = null;
        }
    }
}
