using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Text;
using WindEngine.Textures;

namespace WindEngine.Graphics.Vulkan;

public unsafe sealed partial class VulkanGraphicsDriver
{
    private bool computeQueueSupported;
    private readonly VulkanComputeDevice computeDevice;
    private ulong computeDescriptorPool;
    private FrameResources lastSubmittedFrame;
    private readonly List<Action> pendingGpuReleases = [];

    public ComputeDevice? ComputeDevice => disposed ? null : computeDevice;

    private VkComputeLimits GetComputeLimits()
    {
        ulong* properties = stackalloc ulong[128];
        vk.VkGetPhysicalDeviceProperties(physicalDevice, properties);
        return ((VkPhysicalDeviceComputeProperties*)properties)->Limits;
    }

    private void DeferGpuRelease(Action release)
    {
        if (disposed)
            release(); // Device shutdown drains the queue before releasing live compute resources.
        else if (commandBufferOpen)
            pendingGpuReleases.Add(release);
        else if (lastSubmittedFrame is { FenceSubmitted: true } frame)
            frame.GpuReleases.Add(release);
        else
            release();
    }

    private static void ReleaseGpuActions(List<Action> releases)
    {
        foreach (var release in releases)
            release();
        releases.Clear();
    }

    private ulong GetComputeDescriptorPool()
    {
        if (computeDescriptorPool != 0)
            return computeDescriptorPool;

        VkDescriptorPoolSize* sizes = stackalloc VkDescriptorPoolSize[3]
        {
            new() { Type = VkDescriptorType.UniformBuffer, DescriptorCount = DescriptorCapacity },
            new() { Type = VkDescriptorType.StorageBuffer, DescriptorCount = DescriptorCapacity },
            new() { Type = VkDescriptorType.StorageImage, DescriptorCount = DescriptorCapacity }
        };
        VkDescriptorPoolCreateInfo info = new()
        {
            SType = VkStructureType.DescriptorPoolCreateInfo,
            Flags = VkDescriptorPoolCreateFlags.FreeDescriptorSet,
            MaxSets = DescriptorCapacity,
            PoolSizeCount = 3,
            PPoolSizes = sizes
        };
        ulong pool = 0;
        VulkanNative.Check(vk.VkCreateDescriptorPool(device, &info, null, &pool), "vkCreateDescriptorPool(compute)");
        return computeDescriptorPool = pool;
    }

    private sealed class VulkanComputeDevice(VulkanGraphicsDriver driver, VkComputeLimits limits) : ComputeDevice(driver, "vulkan", "spirv", 100,
        new(new(limits.MaxComputeWorkGroupSize[0], limits.MaxComputeWorkGroupSize[1], limits.MaxComputeWorkGroupSize[2]),
            limits.MaxComputeWorkGroupInvocations, new(limits.MaxComputeWorkGroupCount[0], limits.MaxComputeWorkGroupCount[1], limits.MaxComputeWorkGroupCount[2])))
    {
        protected internal override bool IsRenderThread => driver.host.IsRenderThread;

        protected internal override bool SupportsStorageImagesCore
        {
            get
            {
                VkFormatProperties properties;
                driver.vk.VkGetPhysicalDeviceFormatProperties(driver.physicalDevice, VkFormat.R8G8B8A8Unorm, &properties);
                const VkFormatFeatureFlags required = VkFormatFeatureFlags.SampledImage | VkFormatFeatureFlags.StorageImage;
                return (properties.OptimalTilingFeatures & required) == required;
            }
        }

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            if ((uint)width > limits.MaxImageDimension2D || (uint)height > limits.MaxImageDimension2D)
                throw new ArgumentOutOfRangeException(nameof(width), "The storage image exceeds the device dimensions.");
            var format = UncompressedUploadFormat((uint)RawTextureFormat.Rgba8888, VkFormat.R8G8B8A8Unorm, 4);
            var texture = driver.CreateTexture(width, height, format, renderTarget: false, storage: true);
            try
            {
                return new VulkanDeviceImage(driver, texture);
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }

        private static VulkanTexture GetStorageTexture(DeviceImage image)
        {
            if (image is not VulkanDeviceImage { OwnsTexture: true, Texture: { IsStorage: true, IsDisposed: false } texture } ||
                image.S != 0 || image.T != 0 || image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        protected internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        protected internal override (object, Action) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Binary || shader.Data.Length < 20 ||
                BinaryPrimitives.ReadUInt32LittleEndian(shader.Data.Span[4..]) != 0x00010000)
                throw new ArgumentException("Vulkan requires SPIR-V 1.0 compute bytecode.", nameof(shader));

            var parameters = shader.Parameters;
            var layoutBindings = new VkDescriptorSetLayoutBinding[parameters.Count];
            var occupied = new HashSet<int>();
            uint uniformBuffers = 0, storageBuffers = 0, storageImages = 0;
            for (int i = 0; i < layoutBindings.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.Space != 0 || parameter.Binding < 0 || !occupied.Add(parameter.Binding))
                    throw new NotSupportedException($"Invalid Vulkan compute binding for '{parameter.Name}'. Use one descriptor set at index zero.");

                layoutBindings[i] = new()
                {
                    Binding = (uint)parameter.Binding,
                    DescriptorCount = 1,
                    DescriptorType = GetDescriptorType(parameter.Type),
                    StageFlags = VkShaderStageFlags.Compute
                };
                switch (layoutBindings[i].DescriptorType)
                {
                    case VkDescriptorType.UniformBuffer: uniformBuffers++; break;
                    case VkDescriptorType.StorageBuffer: storageBuffers++; break;
                    case VkDescriptorType.StorageImage: storageImages++; break;
                }
            }
            if (uniformBuffers > Math.Min(limits.MaxPerStageDescriptorUniformBuffers, limits.MaxDescriptorSetUniformBuffers) ||
                storageBuffers > Math.Min(limits.MaxPerStageDescriptorStorageBuffers, limits.MaxDescriptorSetStorageBuffers) ||
                storageImages > Math.Min(limits.MaxPerStageDescriptorStorageImages, limits.MaxDescriptorSetStorageImages) ||
                (uint)parameters.Count > limits.MaxPerStageResources || (storageImages > 0 && !SupportsStorageImagesCore))
                throw new NotSupportedException("The compute shader resource layout exceeds the Vulkan device limits.");

            var native = new ComputePipelineResource();
            ulong module = 0;
            try
            {
                fixed (VkDescriptorSetLayoutBinding* bindings = layoutBindings)
                {
                    VkDescriptorSetLayoutCreateInfo setInfo = new()
                    {
                        SType = VkStructureType.DescriptorSetLayoutCreateInfo,
                        BindingCount = (uint)layoutBindings.Length,
                        PBindings = bindings
                    };
                    ulong setLayout = 0;
                    var result = driver.vk.VkCreateDescriptorSetLayout(driver.device, &setInfo, null, &setLayout);
                    native.SetLayout = setLayout;
                    VulkanNative.Check(result, "vkCreateDescriptorSetLayout(compute)");
                }

                ulong descriptorLayout = native.SetLayout;
                VkPipelineLayoutCreateInfo layoutInfo = new()
                {
                    SType = VkStructureType.PipelineLayoutCreateInfo,
                    SetLayoutCount = parameters.Count == 0 ? 0u : 1u,
                    PSetLayouts = &descriptorLayout
                };
                ulong layout = 0;
                var layoutResult = driver.vk.VkCreatePipelineLayout(driver.device, &layoutInfo, null, &layout);
                native.Layout = layout;
                VulkanNative.Check(layoutResult, "vkCreatePipelineLayout(compute)");

                module = driver.CreateShaderModule(shader.Data.ToArray());
                fixed (byte* entryPoint = Encoding.UTF8.GetBytes(shader.EntryPoint + '\0'))
                {
                    VkComputePipelineCreateInfo pipelineInfo = new()
                    {
                        SType = VkStructureType.ComputePipelineCreateInfo,
                        Stage = new()
                        {
                            SType = VkStructureType.PipelineShaderStageCreateInfo,
                            Module = module,
                            Stage = VkShaderStageFlags.Compute,
                            PName = entryPoint
                        },
                        Layout = native.Layout,
                        BasePipelineIndex = -1
                    };
                    ulong pipeline = 0;
                    var result = driver.vk.VkCreateComputePipelines(driver.device, 0, 1, &pipelineInfo, null, &pipeline);
                    native.Pipeline = pipeline;
                    VulkanNative.Check(result, "vkCreateComputePipelines");
                }

                return (native, () => driver.DeferGpuRelease(() => DestroyPipeline(native)));
            }
            catch
            {
                DestroyPipeline(native);
                throw;
            }
            finally
            {
                if (module != 0)
                    driver.vk.VkDestroyShaderModule(driver.device, module, null);
            }
        }

        private void DestroyPipeline(ComputePipelineResource native)
        {
            if (native.Pipeline != 0) driver.vk.VkDestroyPipeline(driver.device, native.Pipeline, null);
            if (native.Layout != 0) driver.vk.VkDestroyPipelineLayout(driver.device, native.Layout, null);
            if (native.SetLayout != 0) driver.vk.VkDestroyDescriptorSetLayout(driver.device, native.SetLayout, null);
        }

        protected internal override (object, Action) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            bool constant = kind == ComputeBufferKind.Constant;
            uint maxBytes = constant ? limits.MaxUniformBufferRange : limits.MaxStorageBufferRange;
            if ((uint)sizeInBytes > maxBytes)
                throw new ArgumentOutOfRangeException(nameof(sizeInBytes), "The buffer range exceeds the supported Vulkan descriptor range.");

            var usage = VkBufferUsageFlags.TransferDst | VkBufferUsageFlags.TransferSrc |
                (constant ? VkBufferUsageFlags.UniformBuffer : VkBufferUsageFlags.StorageBuffer);
            var buffer = driver.CreateBuffer((ulong)sizeInBytes, usage, VkMemoryPropertyFlags.DeviceLocal);
            return (buffer, () => driver.DeferGpuRelease(() => driver.DestroyBuffer(buffer)));
        }

        protected internal override (object, Action) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings)
        {
            if (bindings.Length == 0)
                return (0ul, null);

            var native = (ComputePipelineResource)pipeline.Native;
            ulong pool = driver.GetComputeDescriptorPool();
            ulong layout = native.SetLayout;
            VkDescriptorSetAllocateInfo allocateInfo = new()
            {
                SType = VkStructureType.DescriptorSetAllocateInfo,
                DescriptorPool = pool,
                DescriptorSetCount = 1,
                PSetLayouts = &layout
            };
            ulong set = 0;
            VulkanNative.Check(driver.vk.VkAllocateDescriptorSets(driver.device, &allocateInfo, &set), "vkAllocateDescriptorSets(compute)");
            try
            {
                for (int i = 0; i < bindings.Length; i++)
                    WriteDescriptor(set, pipeline.Parameters[i], bindings[i]);

                ulong descriptor = set;
                return (descriptor, () => driver.DeferGpuRelease(() => FreeDescriptor(pool, descriptor)));
            }
            catch
            {
                FreeDescriptor(pool, set);
                throw;
            }
        }

        private void FreeDescriptor(ulong pool, ulong set)
            => driver.vk.VkFreeDescriptorSets(driver.device, pool, 1, &set);

        private static VkDescriptorType GetDescriptorType(WindFxParameterType kind) => kind switch
        {
            WindFxParameterType.ConstantBuffer => VkDescriptorType.UniformBuffer,
            WindFxParameterType.StorageBuffer or WindFxParameterType.ReadWriteStorageBuffer => VkDescriptorType.StorageBuffer,
            WindFxParameterType.StorageImageRgba8 => VkDescriptorType.StorageImage,
            _ => throw new NotSupportedException($"Unsupported Vulkan compute binding '{kind}'.")
        };

        private void WriteDescriptor(ulong set, WindFxShaderParameter parameter, ComputeBinding binding)
        {
            VkWriteDescriptorSet write = new()
            {
                SType = VkStructureType.WriteDescriptorSet,
                DstSet = set,
                DstBinding = (uint)parameter.Binding,
                DescriptorCount = 1,
                DescriptorType = GetDescriptorType(parameter.Type)
            };

            VkDescriptorImageInfo imageInfo = default;
            VkDescriptorBufferInfo bufferInfo = default;
            if (binding.Image != null)
            {
                imageInfo.ImageView = GetStorageTexture(binding.Image).ImageView;
                imageInfo.ImageLayout = VkImageLayout.General;
                write.PImageInfo = &imageInfo;
            }
            else
            {
                var buffer = (VulkanBuffer)binding.Buffer.Native;
                bufferInfo.Buffer = buffer.Buffer;
                bufferInfo.Range = buffer.Size;
                write.PBufferInfo = &bufferInfo;
            }

            driver.vk.VkUpdateDescriptorSets(driver.device, 1, &write, 0, null);
        }

        private void BeginCommands()
        {
            driver.SubmitPendingDraws();
            driver.EndRenderPass();
            driver.EnsureCommandBuffer();
        }

        private void BufferBarrier(VulkanBuffer buffer, VkPipelineStageFlags from, VkAccessFlags source,
            VkPipelineStageFlags to, VkAccessFlags destination)
        {
            VkBufferMemoryBarrier barrier = new()
            {
                SType = VkStructureType.BufferMemoryBarrier,
                SrcAccessMask = source,
                DstAccessMask = destination,
                SrcQueueFamilyIndex = VulkanNative.QueueFamilyIgnored,
                DstQueueFamilyIndex = VulkanNative.QueueFamilyIgnored,
                Buffer = buffer.Buffer,
                Size = buffer.Size
            };
            driver.vk.VkCmdPipelineBarrier(driver.commandBuffer, from, to, 0, 0, null, 1, &barrier, 0, null);
        }

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            var native = (VulkanBuffer)buffer.Native;
            BeginCommands();
            var frame = driver.ReserveUpload(data.Length, 4, out int offset);
            data.CopyTo(new Span<byte>(frame.UploadData + offset, data.Length));
            driver.FlushUpload(frame);

            BufferBarrier(native, VkPipelineStageFlags.ComputeShader | VkPipelineStageFlags.Transfer,
                VkAccessFlags.UniformRead | VkAccessFlags.ShaderRead | VkAccessFlags.ShaderWrite | VkAccessFlags.TransferRead | VkAccessFlags.TransferWrite,
                VkPipelineStageFlags.Transfer, VkAccessFlags.TransferWrite);
            VkBufferCopy copy = new() { SrcOffset = (ulong)offset, Size = native.Size };
            driver.vk.VkCmdCopyBuffer(driver.commandBuffer, frame.Upload.Buffer, native.Buffer, 1, &copy);
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            var native = (VulkanBuffer)buffer.Native;
            BeginCommands();
            var readback = driver.CreateBuffer(native.Size, VkBufferUsageFlags.TransferDst, VkMemoryPropertyFlags.HostVisible);
            try
            {
                BufferBarrier(native, VkPipelineStageFlags.ComputeShader | VkPipelineStageFlags.Transfer,
                    VkAccessFlags.ShaderWrite | VkAccessFlags.TransferWrite, VkPipelineStageFlags.Transfer, VkAccessFlags.TransferRead);
                VkBufferCopy copy = new() { Size = native.Size };
                driver.vk.VkCmdCopyBuffer(driver.commandBuffer, native.Buffer, readback.Buffer, 1, &copy);
                BufferBarrier(readback, VkPipelineStageFlags.Transfer, VkAccessFlags.TransferWrite,
                    VkPipelineStageFlags.Host, VkAccessFlags.HostRead);
                driver.SubmitAndWait();
                driver.CopyFromMappedBuffer(readback, destination.Span);
                return BclCompat.CompletedValueTask;
            }
            finally
            {
                driver.DeferGpuRelease(() => driver.DestroyBuffer(readback));
            }
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            BeginCommands();
            var native = (ComputePipelineResource)bindings.Pipeline.Native;
            for (int i = 0; i < bindings.Resources.Length; i++)
            {
                var resource = bindings.Resources[i];
                if (resource.Image != null)
                {
                    driver.TransitionTexture(GetStorageTexture(resource.Image), VkImageLayout.General);
                    continue;
                }

                var access = bindings.Pipeline.Parameters[i].Type switch
                {
                    WindFxParameterType.ConstantBuffer => VkAccessFlags.UniformRead,
                    WindFxParameterType.StorageBuffer => VkAccessFlags.ShaderRead,
                    _ => VkAccessFlags.ShaderRead | VkAccessFlags.ShaderWrite
                };
                BufferBarrier((VulkanBuffer)resource.Buffer.Native, VkPipelineStageFlags.ComputeShader | VkPipelineStageFlags.Transfer,
                    VkAccessFlags.ShaderRead | VkAccessFlags.ShaderWrite | VkAccessFlags.TransferRead | VkAccessFlags.TransferWrite,
                    VkPipelineStageFlags.ComputeShader, access);
            }

            driver.vk.VkCmdBindPipeline(driver.commandBuffer, VkPipelineBindPoint.Compute, native.Pipeline);
            ulong set = (ulong)bindings.Native;
            if (set != 0)
                driver.vk.VkCmdBindDescriptorSets(driver.commandBuffer, VkPipelineBindPoint.Compute, native.Layout, 0, 1, &set, 0, null);
            driver.vk.VkCmdDispatch(driver.commandBuffer, x, y, z);

            foreach (var resource in bindings.Resources)
                if (resource.Image != null)
                    driver.TransitionTexture(GetStorageTexture(resource.Image), VkImageLayout.ShaderReadOnlyOptimal);
        }

        private sealed class ComputePipelineResource
        {
            public ulong Pipeline;
            public ulong Layout;
            public ulong SetLayout;
        }
    }
}
