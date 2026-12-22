using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Vulkan;

public unsafe sealed partial class VulkanGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private readonly HashSet<NativeMesh> ownedMeshes = [];
    private bool meshPassOpen;
    private VkFormat meshDepthFormat;
    private ulong meshSampler;
    private ulong meshPipelineLayout;
    private ulong skinDescriptorLayout, skinPipelineLayout;
    private MeshPass targetMeshPass;
    private MeshPass screenMeshPass;
    private DeferredTextureResources[] screenDepth = [];
    private const VkShaderStageFlags MeshStages = VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment;
    // Vulkan guarantees a 16 KiB uniform range and a dynamic-offset alignment requirement of at most 256 bytes.
    private const int SkinPaletteBytes = 16384;
    public int MaxSkinJoints => SkinPaletteBytes / sizeof(Matrix4x4);

    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, false, default, 0);

    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        => CreateMesh(vertices, indices, true, default, 0);

    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        MeshSkinWeights.Validate(vertices, indices, weights, jointCount, MaxSkinJoints);
        return CreateMesh(vertices, indices, false, weights, jointCount);
    }

    private IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic,
        ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        CheckMeshThread();
        if (jointCount == 0) MeshVertex3D.Validate(vertices, indices);
        var mesh = new NativeMesh(this, checked((uint)indices.Length), jointCount);
        try
        {
            if (dynamic) mesh.DynamicVertices = vertices.ToArray();
            else mesh.Vertices = UploadMeshBuffer(MemoryMarshal.AsBytes(vertices), VkBufferUsageFlags.VertexBuffer);
            if (jointCount != 0) mesh.Weights = UploadMeshBuffer(MemoryMarshal.AsBytes(weights), VkBufferUsageFlags.VertexBuffer);
            mesh.Indices = UploadMeshBuffer(MemoryMarshal.AsBytes(indices), VkBufferUsageFlags.IndexBuffer);
            ownedMeshes.Add(mesh);
            mesh.Allocation = RenderDevice.Memory.TrackMesh(vertices.Length, indices.Length, jointCount != 0);
            return mesh;
        }
        catch
        {
            mesh.Destroy();
            throw;
        }
    }

    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        CheckMeshThread();
        if (mesh is not NativeMesh geometry || geometry.Owner != this)
            throw new ArgumentException("Mesh belongs to a different graphics device.", nameof(mesh));
        BclCompat.ThrowIfDisposed(geometry.Indices.Buffer == 0, mesh);
        if (geometry.DynamicVertices == null) throw new ArgumentException("Mesh was created as static.", nameof(mesh));
        if (geometry.DynamicVertices.Length != vertices.Length)
            throw new ArgumentException("Updated vertex count must match the original mesh.", nameof(vertices));
        vertices.CopyTo(geometry.DynamicVertices);
        geometry.UploadGeneration = 0;
    }

    private void PrepareDynamicVertices(NativeMesh mesh, out ulong buffer, out ulong offset)
    {
        if (IsScreenTarget) AcquireSwapchainImage();
        EnsureCommandBuffer();
        if (mesh.UploadGeneration != commandBufferGeneration)
        {
            var bytes = MemoryMarshal.AsBytes(mesh.DynamicVertices.AsSpan());
            var frame = ReserveUpload(bytes.Length, sizeof(float), out int start);
            bytes.CopyTo(new Span<byte>(frame.UploadData + start, bytes.Length));
            FlushUpload(frame);
            mesh.UploadOffset = (ulong)start;
            mesh.UploadGeneration = commandBufferGeneration;
        }
        buffer = frameResources[currentFrameIndex].Upload.Buffer;
        offset = mesh.UploadOffset;
    }

    private VulkanBuffer UploadMeshBuffer(ReadOnlySpan<byte> bytes, VkBufferUsageFlags usage)
    {
        var buffer = CreateBuffer((ulong)bytes.Length, usage, VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent);
        try
        {
            CopyToMappedBuffer(buffer, bytes);
            return buffer;
        }
        catch
        {
            DestroyBuffer(buffer);
            throw;
        }
    }

    private void CheckMeshThread()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!host.IsRenderThread) throw new InvalidOperationException("Vulkan mesh operations run on the render thread.");
    }

    public void ClearDepth(float depth = 1f)
    {
        CheckMeshThread();
        if (!(depth >= 0f && depth <= 1f)) throw new ArgumentOutOfRangeException(nameof(depth));
        SubmitPendingDraws();
        EnsureMeshPass(depth);
    }

    public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image? texture, Vector4 tint, float alphaCutoff = 0f)
        => DrawMeshCore(mesh, default, worldViewProjection, texture, tint, alphaCutoff);

    public int MaxInstancesPerDraw => MaxSkinJoints;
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
        BclCompat.ThrowIfDisposed(geometry.Indices.Buffer == 0, mesh);
        MeshSkinWeights.ValidatePalette(palette, geometry.JointCount);
        if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
        texture ??= whitePixel;
        BclCompat.ThrowIfDisposed(texture.IsDisposed, texture);
        VulkanTexture source = GetTexture(texture);
        if (source.Owner != this) throw new ArgumentException("Texture belongs to a different graphics device.", nameof(texture));
        if (ReferenceEquals(source, GetCurrentRenderTargetTexture()))
            throw new ArgumentException("Cannot sample the active render target.", nameof(texture));

        SubmitPendingDraws();
        EnsureTextureShaderRead(source);
        // A full upload page may submit and end the render pass before new state is bound.
        ulong buffer = geometry.Vertices.Buffer, offset = 0;
        if (geometry.DynamicVertices != null) PrepareDynamicVertices(geometry, out buffer, out offset);
        uint paletteOffset = 0;
        var matrices = instances.IsEmpty ? palette : instances;
        ulong paletteSet = matrices.IsEmpty ? 0 : UploadSkinPalette(matrices, out paletteOffset);
        EnsureMeshPass(null);
        ulong set = source.MeshResources.DescriptorSet;
        if (set == 0)
        {
            set = AllocateTextureDescriptor(source.ImageView, meshSampler);
            source.MeshResources = source.MeshResources with { DescriptorSet = set };
        }
        TextureRegion region = GetTextureRegion(texture, source);
        float cosine = 1f, sine = 0f;
        ApplySurfaceTransformCompensation(ref cosine, ref sine);
        MeshConstants constants = new()
        {
            WorldViewProjection = worldViewProjection,
            Tint = tint,
            UvOffsetScale = new(region.OffsetX, region.OffsetY, region.ScaleX, region.ScaleY),
            Sampling = new(alphaCutoff, region.TexelX * .5f, region.TexelY * .5f,
                region.OffsetX != 0 || region.OffsetY != 0 || region.ScaleX != 1 || region.ScaleY != 1 ? 1f : 0f),
            SurfaceRotation = new(cosine, sine, 0, 0)
        };
        ref MeshPass pass = ref GetMeshPass(GetCurrentRenderTargetTexture());
        ulong layout = matrices.IsEmpty ? meshPipelineLayout : skinPipelineLayout;
        vk.VkCmdBindPipeline(commandBuffer, VkPipelineBindPoint.Graphics, GetMeshVariant(ref pass, !palette.IsEmpty, !instances.IsEmpty, alphaCutoff == MeshMaterial3D.Blended));
        ulong* buffers = stackalloc ulong[2] { buffer, geometry.Weights.Buffer };
        ulong* offsets = stackalloc ulong[2] { offset, 0 };
        uint count = palette.IsEmpty ? 1u : 2u;
        vk.VkCmdBindVertexBuffers(commandBuffer, 0, count, buffers, offsets);
        vk.VkCmdBindIndexBuffer(commandBuffer, geometry.Indices.Buffer, 0, VkIndexType.UInt32);
        ulong* sets = stackalloc ulong[2] { set, paletteSet };
        uint* dynamicOffsets = stackalloc uint[2] { 0, paletteOffset };
        vk.VkCmdBindDescriptorSets(commandBuffer, VkPipelineBindPoint.Graphics, layout, 0, matrices.IsEmpty ? 1u : 2u, sets, matrices.IsEmpty ? 1u : 2u, dynamicOffsets);
        vk.VkCmdPushConstants(commandBuffer, layout, MeshStages, 0, (uint)sizeof(MeshConstants), &constants);
        vk.VkCmdDrawIndexed(commandBuffer, geometry.IndexCount, (uint)Math.Max(1, instances.Length), 0, 0, 0);
        RenderDevice.Recorder?.RecordDraw((long)geometry.IndexCount / 3 * Math.Max(1, instances.Length), source);
    }

    private void EnsureMeshPass(float? clearDepth)
    {
        if (currentContext != RenderDevice.CurrentTargets)
            throw new InvalidOperationException("Static meshes require a Vulkan render target.");
        VulkanTexture target = GetCurrentRenderTargetTexture();
        if (target != null && (target.Owner != this || target.IsDisposed || !target.IsRenderTarget))
            throw new InvalidOperationException("Static meshes require a live render target from this graphics device.");
        if (target == null) AcquireSwapchainImage();
        EnsureCommandBuffer();
        int width = target?.Width ?? checked((int)swapchainExtent.Width);
        int height = target?.Height ?? checked((int)swapchainExtent.Height);
        if (!meshPassOpen)
        {
            EndRenderPass();
            EnsureMeshPipelineResources();
            ref MeshPass pass = ref GetMeshPass(target);
            if (target?.HasMultisample == true)
            {
                if (pass.Pass == 0)
                    pass = CreateMeshPass(target.Format, multisampleDepthFormat, VkSampleCountFlags.Count4);
                TransitionTexture(target, VkImageLayout.ColorAttachmentOptimal);
                BeginMultisamplePass(target, pass.Pass);
                if (!target.MultisampleDepthInitialized)
                {
                    target.MultisampleDepthInitialized = true;
                    clearDepth ??= 1f;
                }
            }
            else
            {
                if (pass.Pass == 0) pass = CreateMeshPass(target?.Format ?? swapchainFormat, meshDepthFormat);
                if (target == null)
                {
                    TransitionSwapchainImage(VkImageLayout.ColorAttachmentOptimal);
                    if (screenDepth.Length == 0) screenDepth = new DeferredTextureResources[swapchainImages.Length];
                }
                else TransitionTexture(target, VkImageLayout.ColorAttachmentOptimal);
                ref DeferredTextureResources resources = ref (target == null ? ref screenDepth[acquiredImageIndex] : ref target.MeshResources);
                if (resources.Framebuffer == 0)
                {
                    var depth = CreateMeshDepth(pass.Pass, target?.ImageView ?? swapchainImageViews[acquiredImageIndex], width, height);
                    resources = depth with { DescriptorSet = resources.DescriptorSet };
                    RecordImageBarrier(depth.Image, VkImageLayout.Undefined, VkImageLayout.DepthStencilAttachmentOptimal, aspect: VkImageAspectFlags.Depth);
                    clearDepth ??= 1f;
                }
                BeginRenderPass(pass.Pass, resources.Framebuffer, width, height, target, target == null ? acquiredImageIndex : 0);
            }
            meshPassOpen = true;
        }
        if (clearDepth is float depthValue)
        {
            VkClearAttachment attachment = new() { AspectMask = VkImageAspectFlags.Depth, ClearValue = new() { Depth = depthValue } };
            VkClearRect rect = new() { Rect = new(0, 0, (uint)width, (uint)height), LayerCount = 1 };
            vk.VkCmdClearAttachments(commandBuffer, 1, &attachment, 1, &rect);
        }
    }

    private void EnsureMeshPipelineResources()
    {
        if (meshPipelineLayout != 0) return;
        VkFormat[] candidates = [VkFormat.D32Sfloat, VkFormat.X8D24UnormPack32, VkFormat.D16Unorm];
        foreach (var candidate in candidates)
        {
            VkFormatProperties properties;
            vk.VkGetPhysicalDeviceFormatProperties(physicalDevice, candidate, &properties);
            if ((properties.OptimalTilingFeatures & VkFormatFeatureFlags.DepthStencilAttachment) == 0) continue;
            meshDepthFormat = candidate;
            break;
        }
        if (meshDepthFormat == VkFormat.Undefined) throw new NotSupportedException("Vulkan device has no supported depth attachment format.");
        VkSamplerCreateInfo samplerInfo = new()
        {
            SType = VkStructureType.SamplerCreateInfo,
            MagFilter = VkFilter.Linear, MinFilter = VkFilter.Linear, MipmapMode = VkSamplerMipmapMode.Linear,
            AddressModeU = VkSamplerAddressMode.Repeat, AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.Repeat, MaxLod = 16f
        };
        ulong sampler = 0, layout = 0, descriptorLayout = descriptorSetLayout;
        VulkanNative.Check(vk.VkCreateSampler(device, &samplerInfo, null, &sampler), "vkCreateSampler(mesh)");
        try
        {
            VkPushConstantRange range = new() { StageFlags = MeshStages, Size = (uint)sizeof(MeshConstants) };
            VkPipelineLayoutCreateInfo layoutInfo = new()
            {
                SType = VkStructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &descriptorLayout,
                PushConstantRangeCount = 1, PPushConstantRanges = &range
            };
            VulkanNative.Check(vk.VkCreatePipelineLayout(device, &layoutInfo, null, &layout), "vkCreatePipelineLayout(mesh)");
            meshPipelineLayout = layout;
            meshSampler = sampler;
        }
        catch
        {
            vk.VkDestroySampler(device, sampler, null);
            throw;
        }
    }

    private ref MeshPass GetMeshPass(VulkanTexture target)
    {
        if (target == null) return ref screenMeshPass;
        if (target.HasMultisample) return ref multisampleMeshPass;
        return ref targetMeshPass;
    }

    private MeshPass CreateMeshPass(VkFormat colorFormat, VkFormat depthFormat, VkSampleCountFlags samples = VkSampleCountFlags.Count1)
    {
        ulong pass = CreateRenderPass(colorFormat, VkAttachmentLoadOp.Load, VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ColorAttachmentOptimal, depthFormat, samples: samples);
        ulong vs = 0, ps = 0;
        try
        {
            vs = CreateShaderModule(ReadShaderResource("Mesh.vert.spv"));
            ps = CreateShaderModule(ReadShaderResource("Mesh.frag.spv"));
            return new(pass, CreateGraphicsPipeline(pass, vs, ps, VkPrimitiveTopology.TriangleList, mesh: true, samples: samples));
        }
        catch
        {
            vk.VkDestroyRenderPass(device, pass, null);
            throw;
        }
        finally
        {
            if (ps != 0) vk.VkDestroyShaderModule(device, ps, null);
            if (vs != 0) vk.VkDestroyShaderModule(device, vs, null);
        }
    }

    private DeferredTextureResources CreateMeshDepth(ulong pass, ulong colorView, int width, int height)
    {
        var depth = CreateAttachment(meshDepthFormat, width, height, VkSampleCountFlags.Count1, VkImageAspectFlags.Depth);
        try { return depth with { Framebuffer = CreateFramebuffer(pass, colorView, width, height, depth.ImageView) }; }
        catch { DestroyDeferredTexture(depth); throw; }
    }

    private DeferredTextureResources CreateAttachment(VkFormat format, int width, int height, VkSampleCountFlags samples, VkImageAspectFlags aspect)
    {
        VkImageCreateInfo imageInfo = new()
        {
            SType = VkStructureType.ImageCreateInfo, ImageType = VkImageType.Image2D, Format = format,
            Extent = new((uint)width, (uint)height, 1), MipLevels = 1, ArrayLayers = 1,
            Samples = samples, Tiling = VkImageTiling.Optimal,
            Usage = aspect == VkImageAspectFlags.Depth ? VkImageUsageFlags.DepthStencilAttachment : VkImageUsageFlags.ColorAttachment,
            SharingMode = VkSharingMode.Exclusive, InitialLayout = VkImageLayout.Undefined
        };
        ulong image = 0, memory = 0, view = 0;
        VulkanNative.Check(vk.VkCreateImage(device, &imageInfo, null, &image), "vkCreateImage(mesh depth)");
        try
        {
            VkMemoryRequirements requirements;
            vk.VkGetImageMemoryRequirements(device, image, &requirements);
            VkMemoryAllocateInfo alloc = new()
            {
                SType = VkStructureType.MemoryAllocateInfo, AllocationSize = requirements.Size,
                MemoryTypeIndex = FindMemoryType(requirements.MemoryTypeBits, VkMemoryPropertyFlags.DeviceLocal)
            };
            VulkanNative.Check(vk.VkAllocateMemory(device, &alloc, null, &memory), "vkAllocateMemory(mesh depth)");
            VulkanNative.Check(vk.VkBindImageMemory(device, image, memory, 0), "vkBindImageMemory(mesh depth)");
            view = CreateImageView(image, format, aspect: aspect);
            return new(0, 0, view, image, memory);
        }
        catch
        {
            DestroyDeferredTexture(new(0, 0, view, image, memory));
            throw;
        }
    }

    private void DestroyMeshSwapchainResources()
    {
        foreach (var depth in screenDepth) DestroyDeferredTexture(depth);
        screenDepth = [];
        DestroyMeshPass(ref screenMeshPass);
    }

    private void DestroyMeshPass(ref MeshPass pass)
    {
        if (pass.Blended != null)
            foreach (ulong state in pass.Blended) if (state != 0) vk.VkDestroyPipeline(device, state, null);
        if (pass.InstancePipeline != 0) vk.VkDestroyPipeline(device, pass.InstancePipeline, null);
        if (pass.SkinPipeline != 0) vk.VkDestroyPipeline(device, pass.SkinPipeline, null);
        if (pass.Pipeline != 0) vk.VkDestroyPipeline(device, pass.Pipeline, null);
        if (pass.Pass != 0) vk.VkDestroyRenderPass(device, pass.Pass, null);
        pass = default;
    }

    private void DestroyMeshPipelineResources()
    {
        DestroyMeshPass(ref targetMeshPass);
        DestroyMeshPass(ref multisampleMeshPass);
        if (skinPipelineLayout != 0) vk.VkDestroyPipelineLayout(device, skinPipelineLayout, null);
        if (skinDescriptorLayout != 0) vk.VkDestroyDescriptorSetLayout(device, skinDescriptorLayout, null);
        if (meshPipelineLayout != 0) vk.VkDestroyPipelineLayout(device, meshPipelineLayout, null);
        if (meshSampler != 0) vk.VkDestroySampler(device, meshSampler, null);
    }

    private readonly record struct MeshPass(ulong Pass, ulong Pipeline, ulong SkinPipeline = 0, ulong InstancePipeline = 0, ulong[] Blended = null);

    [StructLayout(LayoutKind.Sequential)]
    private struct MeshConstants
    {
        public Matrix4x4 WorldViewProjection;
        public Vector4 Tint, UvOffsetScale, Sampling, SurfaceRotation;
    }

    private sealed class NativeMesh(VulkanGraphicsDriver owner, uint indexCount, int jointCount) : IStaticMesh
    {
        internal GraphicsMemory.BufferAllocation Allocation;
        public readonly VulkanGraphicsDriver Owner = owner;
        public readonly uint IndexCount = indexCount;
        public readonly int JointCount = jointCount;
        public MeshVertex3D[] DynamicVertices;
        public ulong UploadGeneration, UploadOffset;
        public VulkanBuffer Vertices, Weights, Indices;

        public void Dispose()
        {
            if (Indices.Buffer == 0) return;
            if (!Owner.host.IsRenderThread)
            {
                Owner.InvokeOnRenderThread(Dispose);
                return;
            }
            Owner.ownedMeshes.Remove(this);
            Allocation.Release();
            // Buffers referenced in earlier frames are safe after this queue's next submission fence.
            if (Vertices.Buffer != 0) Owner.commandBuffersToRelease.Add(Vertices);
            if (Weights.Buffer != 0) Owner.commandBuffersToRelease.Add(Weights);
            Owner.commandBuffersToRelease.Add(Indices);
            DynamicVertices = null;
            Vertices = Weights = Indices = default;
        }

        public void Destroy()
        {
            Allocation.Release();
            Owner.DestroyBuffer(Indices);
            Owner.DestroyBuffer(Vertices);
            Owner.DestroyBuffer(Weights);
            DynamicVertices = null;
            Vertices = Weights = Indices = default;
        }
    }
}
