using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Vulkan
{
    internal enum VkResult : int
    {
        Success = 0,
        NotReady = 1,
        Timeout = 2,
        SuboptimalKhr = 1000001003,
        ErrorOutOfHostMemory = -1,
        ErrorOutOfDeviceMemory = -2,
        ErrorInitializationFailed = -3,
        ErrorDeviceLost = -4,
        ErrorMemoryMapFailed = -5,
        ErrorLayerNotPresent = -6,
        ErrorExtensionNotPresent = -7,
        ErrorFeatureNotPresent = -8,
        ErrorIncompatibleDriver = -9,
        ErrorSurfaceLostKhr = -1000000000,
        ErrorNativeWindowInUseKhr = -1000000001,
        ErrorOutOfDateKhr = -1000001004
    }

    internal enum VkStructureType : uint
    {
        ApplicationInfo = 0,
        InstanceCreateInfo = 1,
        DeviceQueueCreateInfo = 2,
        DeviceCreateInfo = 3,
        SubmitInfo = 4,
        MemoryAllocateInfo = 5,
        MappedMemoryRange = 6,
        FenceCreateInfo = 8,
        SemaphoreCreateInfo = 9,
        BufferCreateInfo = 12,
        ImageCreateInfo = 14,
        ImageViewCreateInfo = 15,
        ShaderModuleCreateInfo = 16,
        PipelineShaderStageCreateInfo = 18,
        PipelineVertexInputStateCreateInfo = 19,
        PipelineInputAssemblyStateCreateInfo = 20,
        PipelineViewportStateCreateInfo = 22,
        PipelineRasterizationStateCreateInfo = 23,
        PipelineMultisampleStateCreateInfo = 24,
        PipelineDepthStencilStateCreateInfo = 25,
        PipelineColorBlendStateCreateInfo = 26,
        PipelineDynamicStateCreateInfo = 27,
        GraphicsPipelineCreateInfo = 28,
        ComputePipelineCreateInfo = 29,
        PipelineLayoutCreateInfo = 30,
        SamplerCreateInfo = 31,
        DescriptorSetLayoutCreateInfo = 32,
        DescriptorPoolCreateInfo = 33,
        DescriptorSetAllocateInfo = 34,
        WriteDescriptorSet = 35,
        FramebufferCreateInfo = 37,
        RenderPassCreateInfo = 38,
        CommandPoolCreateInfo = 39,
        CommandBufferAllocateInfo = 40,
        CommandBufferBeginInfo = 42,
        RenderPassBeginInfo = 43,
        BufferMemoryBarrier = 44,
        ImageMemoryBarrier = 45,
        SwapchainCreateInfoKhr = 1000001000,
        PresentInfoKhr = 1000001001
    }

    [Flags]
    internal enum VkQueueFlags : uint
    {
        Graphics = 0x00000001,
        Compute = 0x00000002,
        Transfer = 0x00000004
    }

    [Flags]
    internal enum VkMemoryPropertyFlags : uint
    {
        DeviceLocal = 0x00000001,
        HostVisible = 0x00000002,
        HostCoherent = 0x00000004,
        HostCached = 0x00000008
    }

    [Flags]
    internal enum VkBufferUsageFlags : uint
    {
        TransferSrc = 0x00000001,
        TransferDst = 0x00000002,
        UniformBuffer = 0x00000010,
        StorageBuffer = 0x00000020,
        IndexBuffer = 0x00000040,
        VertexBuffer = 0x00000080
    }

    [Flags]
    internal enum VkImageUsageFlags : uint
    {
        TransferSrc = 0x00000001,
        TransferDst = 0x00000002,
        Sampled = 0x00000004,
        Storage = 0x00000008,
        ColorAttachment = 0x00000010,
        DepthStencilAttachment = 0x00000020
    }

    [Flags]
    internal enum VkImageAspectFlags : uint
    {
        Color = 0x00000001,
        Depth = 0x00000002
    }

    [Flags]
    internal enum VkAccessFlags : uint
    {
        None = 0,
        UniformRead = 0x00000008,
        ShaderRead = 0x00000020,
        ShaderWrite = 0x00000040,
        ColorAttachmentRead = 0x00000080,
        ColorAttachmentWrite = 0x00000100,
        DepthStencilAttachmentRead = 0x00000200,
        DepthStencilAttachmentWrite = 0x00000400,
        TransferRead = 0x00000800,
        TransferWrite = 0x00001000,
        HostRead = 0x00002000,
        HostWrite = 0x00004000
    }

    [Flags]
    internal enum VkPipelineStageFlags : uint
    {
        TopOfPipe = 0x00000001,
        VertexInput = 0x00000004,
        FragmentShader = 0x00000080,
        EarlyFragmentTests = 0x00000100,
        LateFragmentTests = 0x00000200,
        ColorAttachmentOutput = 0x00000400,
        ComputeShader = 0x00000800,
        Transfer = 0x00001000,
        BottomOfPipe = 0x00002000,
        Host = 0x00004000,
        AllCommands = 0x00010000
    }

    [Flags]
    internal enum VkShaderStageFlags : uint
    {
        Vertex = 0x00000001,
        Fragment = 0x00000010,
        Compute = 0x00000020,
        AllGraphics = 0x0000001F
    }

    [Flags]
    internal enum VkColorComponentFlags : uint
    {
        R = 1,
        G = 2,
        B = 4,
        A = 8,
        All = R | G | B | A
    }

    [Flags]
    internal enum VkFormatFeatureFlags : uint
    {
        SampledImageFilterLinear = 0x1000,
        SampledImage = 0x00000001,
        StorageImage = 0x00000002,
        ColorAttachment = 0x00000080,
        DepthStencilAttachment = 0x00000200
    }

    internal enum VkFormat : uint
    {
        Undefined = 0,
        R4G4B4A4UnormPack16 = 2,
        B4G4R4A4UnormPack16 = 3,
        R5G6B5UnormPack16 = 4,
        B5G6R5UnormPack16 = 5,
        R5G5B5A1UnormPack16 = 6,
        A1R5G5B5UnormPack16 = 8,
        R8G8B8A8Unorm = 37,
        B8G8R8A8Unorm = 44,
        R16G16B16A16Uint = 95,
        R32G32Sfloat = 103,
        R32G32B32Sfloat = 106,
        R32G32B32A32Sfloat = 109,
        D16Unorm = 124,
        X8D24UnormPack32 = 125,
        D32Sfloat = 126,
        Bc1RgbUnormBlock = 131,
        Bc1RgbaUnormBlock = 133,
        Bc2UnormBlock = 135,
        Bc3UnormBlock = 137,
        Bc4UnormBlock = 139,
        Bc5UnormBlock = 141,
        Bc6HUfloatBlock = 143,
        Bc6HSfloatBlock = 144,
        Bc7UnormBlock = 145,
        Etc2R8G8B8UnormBlock = 147,
        Etc2R8G8B8A1UnormBlock = 149,
        Etc2R8G8B8A8UnormBlock = 151,
        EacR11UnormBlock = 153,
        EacR11G11UnormBlock = 155,
        Astc4x4UnormBlock = 157,
        Astc5x5UnormBlock = 161,
        Astc6x6UnormBlock = 165,
        Astc8x8UnormBlock = 171,
        Pvrtc1_2BppUnormBlockImg = 1000054000,
        Pvrtc1_4BppUnormBlockImg = 1000054001,
        Pvrtc2_2BppUnormBlockImg = 1000054002,
        Pvrtc2_4BppUnormBlockImg = 1000054003
    }

    internal enum VkImageLayout : uint
    {
        Undefined = 0,
        General = 1,
        ColorAttachmentOptimal = 2,
        DepthStencilAttachmentOptimal = 3,
        ShaderReadOnlyOptimal = 5,
        TransferSrcOptimal = 6,
        TransferDstOptimal = 7,
        PresentSrcKhr = 1000001002
    }

    internal enum VkImageType : uint
    {
        Image2D = 1
    }

    internal enum VkImageViewType : uint
    {
        Image2D = 1
    }

    internal enum VkImageTiling : uint
    {
        Optimal = 0
    }

    internal enum VkSharingMode : uint
    {
        Exclusive = 0
    }

    internal enum VkSampleCountFlags : uint
    {
        Count1 = 1,
        Count4 = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageFormatProperties
    {
        public VkExtent3D MaxExtent;
        public uint MaxMipLevels;
        public uint MaxArrayLayers;
        public VkSampleCountFlags SampleCounts;
        public ulong MaxResourceSize;
    }

    internal enum VkAttachmentLoadOp : uint
    {
        Load = 0,
        Clear = 1,
        DontCare = 2
    }

    internal enum VkAttachmentStoreOp : uint
    {
        Store = 0,
        DontCare = 1
    }

    internal enum VkPipelineBindPoint : uint
    {
        Graphics = 0,
        Compute = 1
    }

    internal enum VkPrimitiveTopology : uint
    {
        LineList = 1,
        TriangleList = 3
    }

    internal enum VkPolygonMode : uint
    {
        Fill = 0
    }

    internal enum VkCullModeFlags : uint
    {
        None = 0
    }

    internal enum VkFrontFace : uint
    {
        CounterClockwise = 0
    }

    internal enum VkCompareOp : uint
    {
        Never = 0,
        Less = 1,
        Always = 7
    }

    internal enum VkBlendFactor : uint
    {
        Zero = 0,
        One = 1,
        OneMinusSrcColor = 3,
        DstColor = 4,
        SrcAlpha = 6,
        OneMinusSrcAlpha = 7,
        DstAlpha = 8
    }

    internal enum VkBlendOp : uint
    {
        Add = 0
    }

    internal enum VkLogicOp : uint
    {
        Copy = 3
    }

    internal enum VkDynamicState : uint
    {
        Viewport = 0,
        Scissor = 1
    }

    internal enum VkDescriptorType : uint
    {
        Sampler = 0,
        CombinedImageSampler = 1,
        SampledImage = 2,
        StorageImage = 3,
        UniformBuffer = 6,
        StorageBuffer = 7,
        UniformBufferDynamic = 8
    }

    internal enum VkFilter : uint
    {
        Nearest = 0,
        Linear = 1
    }

    internal enum VkSamplerMipmapMode : uint
    {
        Nearest = 0,
        Linear = 1
    }

    internal enum VkSamplerAddressMode : uint
    {
        Repeat = 0,
        ClampToEdge = 2
    }

    internal enum VkBorderColor : uint
    {
        FloatTransparentBlack = 0
    }

    internal enum VkCommandBufferLevel : uint
    {
        Primary = 0
    }

    [Flags]
    internal enum VkCommandPoolCreateFlags : uint
    {
        Transient = 0x00000001,
        ResetCommandBuffer = 0x00000002
    }

    [Flags]
    internal enum VkCommandBufferUsageFlags : uint
    {
        OneTimeSubmit = 0x00000001
    }

    [Flags]
    internal enum VkFenceCreateFlags : uint
    {
        Signaled = 0x00000001
    }

    [Flags]
    internal enum VkDescriptorPoolCreateFlags : uint
    {
        FreeDescriptorSet = 0x00000001
    }

    internal enum VkPresentModeKhr : uint
    {
        Immediate = 0,
        Mailbox = 1,
        Fifo = 2,
        FifoRelaxed = 3
    }

    [Flags]
    internal enum VkCompositeAlphaFlagsKhr : uint
    {
        Opaque = 0x00000001,
        PreMultiplied = 0x00000002,
        PostMultiplied = 0x00000004,
        Inherit = 0x00000008
    }

    internal enum VkColorSpaceKhr : uint
    {
        SrgbNonlinear = 0
    }

    internal enum VkIndexType : uint
    {
        UInt16 = 0,
        UInt32 = 1
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkApplicationInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public byte* PApplicationName;
        public uint ApplicationVersion;
        public byte* PEngineName;
        public uint EngineVersion;
        public uint ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkInstanceCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkApplicationInfo* PApplicationInfo;
        public uint EnabledLayerCount;
        public byte** PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** PpEnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkDeviceQueueCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint QueueFamilyIndex;
        public uint QueueCount;
        public float* PQueuePriorities;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPhysicalDeviceAstcHdrFeatures
    {
        public VkStructureType SType;
        public void* PNext;
        public uint TextureCompressionAstcHdr;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPhysicalDeviceFeatures2
    {
        public VkStructureType SType;
        public void* PNext;
        public fixed uint Features[55];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkDeviceCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint QueueCreateInfoCount;
        public VkDeviceQueueCreateInfo* PQueueCreateInfos;
        public uint EnabledLayerCount;
        public byte** PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** PpEnabledExtensionNames;
        public void* PEnabledFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkQueueFamilyProperties
    {
        public VkQueueFlags QueueFlags;
        public uint QueueCount;
        public uint TimestampValidBits;
        public VkExtent3D MinImageTransferGranularity;
    }

    // Prefix of VkPhysicalDeviceProperties through VkPhysicalDeviceLimits.maxComputeWorkGroupSize.
    // vkGetPhysicalDeviceProperties still needs storage for the whole native struct.
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPhysicalDeviceComputeProperties
    {
        private fixed uint header[5];
        private fixed byte deviceName[256];
        private fixed byte pipelineCacheUuid[16];
        public VkComputeLimits Limits;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkComputeLimits
    {
        private uint maxImageDimension1D;
        public uint MaxImageDimension2D;
        private fixed uint otherImageAndTexelBufferLimits[4];
        public uint MaxUniformBufferRange;
        public uint MaxStorageBufferRange;
        private fixed uint pushConstantAndAllocationLimits[3];
        private ulong bufferImageGranularity;
        private ulong sparseAddressSpaceSize;
        private uint maxBoundDescriptorSets;
        private uint maxPerStageDescriptorSamplers;
        public uint MaxPerStageDescriptorUniformBuffers;
        public uint MaxPerStageDescriptorStorageBuffers;
        private uint maxPerStageDescriptorSampledImages;
        public uint MaxPerStageDescriptorStorageImages;
        private uint maxPerStageDescriptorInputAttachments;
        public uint MaxPerStageResources;
        private uint maxDescriptorSetSamplers;
        public uint MaxDescriptorSetUniformBuffers;
        private uint maxDescriptorSetUniformBuffersDynamic;
        public uint MaxDescriptorSetStorageBuffers;
        private uint maxDescriptorSetStorageBuffersDynamic;
        private uint maxDescriptorSetSampledImages;
        public uint MaxDescriptorSetStorageImages;
        private uint maxDescriptorSetInputAttachments;
        private fixed uint graphicsAndSharedMemoryLimits[23];
        public fixed uint MaxComputeWorkGroupCount[3];
        public uint MaxComputeWorkGroupInvocations;
        public fixed uint MaxComputeWorkGroupSize[3];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPhysicalDeviceMemoryProperties
    {
        public uint MemoryTypeCount;
        public fixed uint MemoryTypes[64];
        public uint MemoryHeapCount;
        public fixed byte MemoryHeaps[256];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkFormatProperties
    {
        public VkFormatFeatureFlags LinearTilingFeatures;
        public VkFormatFeatureFlags OptimalTilingFeatures;
        public VkFormatFeatureFlags BufferFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkExtensionProperties
    {
        public fixed byte ExtensionName[256];
        public uint SpecVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkExtent2D
    {
        public uint Width;
        public uint Height;
        public VkExtent2D(uint width, uint height)
        {
            Width = width;
            Height = height;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkExtent3D
    {
        public uint Width;
        public uint Height;
        public uint Depth;
        public VkExtent3D(uint width, uint height, uint depth)
        {
            Width = width;
            Height = height;
            Depth = depth;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkOffset2D
    {
        public int X;
        public int Y;
        public VkOffset2D(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkOffset3D
    {
        public int X;
        public int Y;
        public int Z;
        public VkOffset3D(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkRect2D
    {
        public VkOffset2D Offset;
        public VkExtent2D Extent;
        public VkRect2D(int x, int y, uint width, uint height)
        {
            Offset = new VkOffset2D(x, y);
            Extent = new VkExtent2D(width, height);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSurfaceCapabilitiesKhr
    {
        public uint MinImageCount;
        public uint MaxImageCount;
        public VkExtent2D CurrentExtent;
        public VkExtent2D MinImageExtent;
        public VkExtent2D MaxImageExtent;
        public uint MaxImageArrayLayers;
        public VkImageUsageFlags SupportedUsageFlags;
        public uint SupportedTransforms;
        public uint CurrentTransform;
        public VkCompositeAlphaFlagsKhr SupportedCompositeAlpha;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSurfaceFormatKhr
    {
        public VkFormat Format;
        public VkColorSpaceKhr ColorSpace;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkSwapchainCreateInfoKhr
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public ulong Surface;
        public uint MinImageCount;
        public VkFormat ImageFormat;
        public VkColorSpaceKhr ImageColorSpace;
        public VkExtent2D ImageExtent;
        public uint ImageArrayLayers;
        public VkImageUsageFlags ImageUsage;
        public VkSharingMode ImageSharingMode;
        public uint QueueFamilyIndexCount;
        public uint* PQueueFamilyIndices;
        public uint PreTransform;
        public VkCompositeAlphaFlagsKhr CompositeAlpha;
        public VkPresentModeKhr PresentMode;
        public uint Clipped;
        public ulong OldSwapchain;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPresentInfoKhr
    {
        public VkStructureType SType;
        public void* PNext;
        public uint WaitSemaphoreCount;
        public ulong* PWaitSemaphores;
        public uint SwapchainCount;
        public ulong* PSwapchains;
        public uint* PImageIndices;
        public VkResult* PResults;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkBufferCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public ulong Size;
        public VkBufferUsageFlags Usage;
        public VkSharingMode SharingMode;
        public uint QueueFamilyIndexCount;
        public uint* PQueueFamilyIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkImageCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkImageType ImageType;
        public VkFormat Format;
        public VkExtent3D Extent;
        public uint MipLevels;
        public uint ArrayLayers;
        public VkSampleCountFlags Samples;
        public VkImageTiling Tiling;
        public VkImageUsageFlags Usage;
        public VkSharingMode SharingMode;
        public uint QueueFamilyIndexCount;
        public uint* PQueueFamilyIndices;
        public VkImageLayout InitialLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryRequirements
    {
        public ulong Size;
        public ulong Alignment;
        public uint MemoryTypeBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkMemoryAllocateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public ulong AllocationSize;
        public uint MemoryTypeIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkMappedMemoryRange
    {
        public VkStructureType SType;
        public void* PNext;
        public ulong Memory;
        public ulong Offset;
        public ulong Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkComponentMapping
    {
        public uint R;
        public uint G;
        public uint B;
        public uint A;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageSubresourceRange
    {
        public VkImageAspectFlags AspectMask;
        public uint BaseMipLevel;
        public uint LevelCount;
        public uint BaseArrayLayer;
        public uint LayerCount;
        public static VkImageSubresourceRange Color => new()
        {
            AspectMask = VkImageAspectFlags.Color,
            LevelCount = 1,
            LayerCount = 1
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkImageViewCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public ulong Image;
        public VkImageViewType ViewType;
        public VkFormat Format;
        public VkComponentMapping Components;
        public VkImageSubresourceRange SubresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkSamplerCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkFilter MagFilter;
        public VkFilter MinFilter;
        public VkSamplerMipmapMode MipmapMode;
        public VkSamplerAddressMode AddressModeU;
        public VkSamplerAddressMode AddressModeV;
        public VkSamplerAddressMode AddressModeW;
        public float MipLodBias;
        public uint AnisotropyEnable;
        public float MaxAnisotropy;
        public uint CompareEnable;
        public VkCompareOp CompareOp;
        public float MinLod;
        public float MaxLod;
        public VkBorderColor BorderColor;
        public uint UnnormalizedCoordinates;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorSetLayoutBinding
    {
        public uint Binding;
        public VkDescriptorType DescriptorType;
        public uint DescriptorCount;
        public VkShaderStageFlags StageFlags;
        public nint PImmutableSamplers;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkDescriptorSetLayoutCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint BindingCount;
        public VkDescriptorSetLayoutBinding* PBindings;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorPoolSize
    {
        public VkDescriptorType Type;
        public uint DescriptorCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkDescriptorPoolCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public VkDescriptorPoolCreateFlags Flags;
        public uint MaxSets;
        public uint PoolSizeCount;
        public VkDescriptorPoolSize* PPoolSizes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkDescriptorSetAllocateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public ulong DescriptorPool;
        public uint DescriptorSetCount;
        public ulong* PSetLayouts;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorImageInfo
    {
        public ulong Sampler;
        public ulong ImageView;
        public VkImageLayout ImageLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorBufferInfo
    {
        public ulong Buffer;
        public ulong Offset;
        public ulong Range;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkWriteDescriptorSet
    {
        public VkStructureType SType;
        public void* PNext;
        public ulong DstSet;
        public uint DstBinding;
        public uint DstArrayElement;
        public uint DescriptorCount;
        public VkDescriptorType DescriptorType;
        public VkDescriptorImageInfo* PImageInfo;
        public void* PBufferInfo;
        public void* PTexelBufferView;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAttachmentDescription
    {
        public uint Flags;
        public VkFormat Format;
        public VkSampleCountFlags Samples;
        public VkAttachmentLoadOp LoadOp;
        public VkAttachmentStoreOp StoreOp;
        public VkAttachmentLoadOp StencilLoadOp;
        public VkAttachmentStoreOp StencilStoreOp;
        public VkImageLayout InitialLayout;
        public VkImageLayout FinalLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAttachmentReference
    {
        public uint Attachment;
        public VkImageLayout Layout;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkSubpassDescription
    {
        public uint Flags;
        public VkPipelineBindPoint PipelineBindPoint;
        public uint InputAttachmentCount;
        public VkAttachmentReference* PInputAttachments;
        public uint ColorAttachmentCount;
        public VkAttachmentReference* PColorAttachments;
        public VkAttachmentReference* PResolveAttachments;
        public VkAttachmentReference* PDepthStencilAttachment;
        public uint PreserveAttachmentCount;
        public uint* PPreserveAttachments;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSubpassDependency
    {
        public uint SrcSubpass;
        public uint DstSubpass;
        public VkPipelineStageFlags SrcStageMask;
        public VkPipelineStageFlags DstStageMask;
        public VkAccessFlags SrcAccessMask;
        public VkAccessFlags DstAccessMask;
        public uint DependencyFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkRenderPassCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint AttachmentCount;
        public VkAttachmentDescription* PAttachments;
        public uint SubpassCount;
        public VkSubpassDescription* PSubpasses;
        public uint DependencyCount;
        public VkSubpassDependency* PDependencies;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkFramebufferCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public ulong RenderPass;
        public uint AttachmentCount;
        public ulong* PAttachments;
        public uint Width;
        public uint Height;
        public uint Layers;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkShaderModuleCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public nuint CodeSize;
        public uint* PCode;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineShaderStageCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkShaderStageFlags Stage;
        public ulong Module;
        public byte* PName;
        public void* PSpecializationInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkComputePipelineCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkPipelineShaderStageCreateInfo Stage;
        public ulong Layout;
        public ulong BasePipelineHandle;
        public int BasePipelineIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkBufferMemoryBarrier
    {
        public VkStructureType SType;
        public void* PNext;
        public VkAccessFlags SrcAccessMask;
        public VkAccessFlags DstAccessMask;
        public uint SrcQueueFamilyIndex;
        public uint DstQueueFamilyIndex;
        public ulong Buffer;
        public ulong Offset;
        public ulong Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferCopy
    {
        public ulong SrcOffset;
        public ulong DstOffset;
        public ulong Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkVertexInputBindingDescription
    {
        public uint Binding;
        public uint Stride;
        public uint InputRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkVertexInputAttributeDescription
    {
        public uint Location;
        public uint Binding;
        public VkFormat Format;
        public uint Offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineVertexInputStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint VertexBindingDescriptionCount;
        public VkVertexInputBindingDescription* PVertexBindingDescriptions;
        public uint VertexAttributeDescriptionCount;
        public VkVertexInputAttributeDescription* PVertexAttributeDescriptions;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineInputAssemblyStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkPrimitiveTopology Topology;
        public uint PrimitiveRestartEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineViewportStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint ViewportCount;
        public VkViewport* PViewports;
        public uint ScissorCount;
        public VkRect2D* PScissors;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineRasterizationStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint DepthClampEnable;
        public uint RasterizerDiscardEnable;
        public VkPolygonMode PolygonMode;
        public VkCullModeFlags CullMode;
        public VkFrontFace FrontFace;
        public uint DepthBiasEnable;
        public float DepthBiasConstantFactor;
        public float DepthBiasClamp;
        public float DepthBiasSlopeFactor;
        public float LineWidth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineMultisampleStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public VkSampleCountFlags RasterizationSamples;
        public uint SampleShadingEnable;
        public float MinSampleShading;
        public uint* PSampleMask;
        public uint AlphaToCoverageEnable;
        public uint AlphaToOneEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineDepthStencilStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint DepthTestEnable;
        public uint DepthWriteEnable;
        public VkCompareOp DepthCompareOp;
        public uint DepthBoundsTestEnable;
        public uint StencilTestEnable;
        public fixed uint FrontAndBackStencilOpStates[14];
        public float MinDepthBounds;
        public float MaxDepthBounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineColorBlendAttachmentState
    {
        public uint BlendEnable;
        public VkBlendFactor SrcColorBlendFactor;
        public VkBlendFactor DstColorBlendFactor;
        public VkBlendOp ColorBlendOp;
        public VkBlendFactor SrcAlphaBlendFactor;
        public VkBlendFactor DstAlphaBlendFactor;
        public VkBlendOp AlphaBlendOp;
        public VkColorComponentFlags ColorWriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineColorBlendStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint LogicOpEnable;
        public VkLogicOp LogicOp;
        public uint AttachmentCount;
        public VkPipelineColorBlendAttachmentState* PAttachments;
        public fixed float BlendConstants[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineDynamicStateCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint DynamicStateCount;
        public VkDynamicState* PDynamicStates;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPushConstantRange
    {
        public VkShaderStageFlags StageFlags;
        public uint Offset;
        public uint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkPipelineLayoutCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint SetLayoutCount;
        public ulong* PSetLayouts;
        public uint PushConstantRangeCount;
        public VkPushConstantRange* PPushConstantRanges;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkGraphicsPipelineCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
        public uint StageCount;
        public VkPipelineShaderStageCreateInfo* PStages;
        public VkPipelineVertexInputStateCreateInfo* PVertexInputState;
        public VkPipelineInputAssemblyStateCreateInfo* PInputAssemblyState;
        public void* PTessellationState;
        public VkPipelineViewportStateCreateInfo* PViewportState;
        public VkPipelineRasterizationStateCreateInfo* PRasterizationState;
        public VkPipelineMultisampleStateCreateInfo* PMultisampleState;
        public void* PDepthStencilState;
        public VkPipelineColorBlendStateCreateInfo* PColorBlendState;
        public VkPipelineDynamicStateCreateInfo* PDynamicState;
        public ulong Layout;
        public ulong RenderPass;
        public uint Subpass;
        public ulong BasePipelineHandle;
        public int BasePipelineIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkCommandPoolCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public VkCommandPoolCreateFlags Flags;
        public uint QueueFamilyIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkCommandBufferAllocateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public ulong CommandPool;
        public VkCommandBufferLevel Level;
        public uint CommandBufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkCommandBufferBeginInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public VkCommandBufferUsageFlags Flags;
        public void* PInheritanceInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkFenceCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public VkFenceCreateFlags Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkSemaphoreCreateInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkSubmitInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public uint WaitSemaphoreCount;
        public ulong* PWaitSemaphores;
        public VkPipelineStageFlags* PWaitDstStageMask;
        public uint CommandBufferCount;
        public nint* PCommandBuffers;
        public uint SignalSemaphoreCount;
        public ulong* PSignalSemaphores;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageSubresourceLayers
    {
        public VkImageAspectFlags AspectMask;
        public uint MipLevel;
        public uint BaseArrayLayer;
        public uint LayerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferImageCopy
    {
        public ulong BufferOffset;
        public uint BufferRowLength;
        public uint BufferImageHeight;
        public VkImageSubresourceLayers ImageSubresource;
        public VkOffset3D ImageOffset;
        public VkExtent3D ImageExtent;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkImageMemoryBarrier
    {
        public VkStructureType SType;
        public void* PNext;
        public VkAccessFlags SrcAccessMask;
        public VkAccessFlags DstAccessMask;
        public VkImageLayout OldLayout;
        public VkImageLayout NewLayout;
        public uint SrcQueueFamilyIndex;
        public uint DstQueueFamilyIndex;
        public ulong Image;
        public VkImageSubresourceRange SubresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkViewport
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;
        public float MinDepth;
        public float MaxDepth;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal unsafe struct VkClearValue
    {
        [FieldOffset(0)]
        public fixed float Color[4];
        [FieldOffset(0)]
        public float Depth;
        [FieldOffset(4)]
        public uint Stencil;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkClearAttachment
    {
        public VkImageAspectFlags AspectMask;
        public uint ColorAttachment;
        public VkClearValue ClearValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkClearRect
    {
        public VkRect2D Rect;
        public uint BaseArrayLayer;
        public uint LayerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct VkRenderPassBeginInfo
    {
        public VkStructureType SType;
        public void* PNext;
        public ulong RenderPass;
        public ulong Framebuffer;
        public VkRect2D RenderArea;
        public uint ClearValueCount;
        public VkClearValue* PClearValues;
    }
}
