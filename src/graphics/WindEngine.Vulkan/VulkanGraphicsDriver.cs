using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    internal enum VulkanPrimitiveType
    {
        IndexedQuads,
        Triangles,
        Lines
    }

    [Flags]
    internal enum VulkanBatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe sealed partial class VulkanGraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public RenderContext Context => RenderDevice.Context;

        private const int InitialVertexCapacity = 16384;
        private const int DescriptorCapacity = 16384;
        private const int MaxQuadIndexVertices = 65532;
        private const int DefaultMaxFramesInFlight = 3;
        private const ulong DynamicVertexBufferFrameSize = 4 * 1024 * 1024;
        private const ulong RenderEffectConstantBufferStride = RenderEffectParameterSnapshot.Capacity * sizeof(float);
        private const ulong RenderEffectConstantBufferFrameSize = DescriptorCapacity * RenderEffectConstantBufferStride;
        private readonly IGraphicsDriverHost host;
        private readonly VulkanNative vk;
        private readonly int maxFramesInFlight;
        private readonly bool preferRgbaSwapchainFormat;
        private IVulkanPlatformSurface platformSurface;
        private readonly HashSet<VulkanTexture> ownedTextures = [];
        private readonly List<VulkanBuffer> commandBuffersToRelease = [];
        private readonly List<DeferredTextureResources> commandTexturesToRelease = [];
        private FrameResources[] frameResources = [];
        private VulkanVertex[] vertices = new VulkanVertex[InitialVertexCapacity];
        private PendingDrawCommand[] pendingDrawCommands = new PendingDrawCommand[1024];
        private RenderEffectParameterSnapshot[] renderEffectParameterSnapshots = new RenderEffectParameterSnapshot[16];
        private readonly Dictionary<(RenderEffectPass Pass, DrawMode Mode, int Colors), RenderEffectPipelineSet> targetRenderEffectPipelines = new();
        private readonly Dictionary<(RenderEffectPass Pass, DrawMode Mode, int Colors), RenderEffectPipelineSet> screenRenderEffectPipelines = new();
        private nint instance;
        private nint physicalDevice;
        private nint device;
        private nint queue;
        private ulong surface;
        private uint queueFamilyIndex;
        private bool pvrtcFormatExtensionEnabled;
        private bool features2ExtensionEnabled;
        private bool astcHdrEnabled;
        private VkPhysicalDeviceMemoryProperties memoryProperties;
        private ulong swapchain;
        private VkFormat swapchainFormat;
        private VkPresentModeKhr swapchainPresentMode;
        private uint swapchainTransform;
        private VkExtent2D swapchainExtent;
        private int screenFramebufferExtraWidth;
        private int screenFramebufferExtraHeight;
        private ulong[] swapchainImages = [];
        private ulong[] swapchainImageViews = [];
        private ulong[] swapchainFramebuffers = [];
        private VkImageLayout[] swapchainImageLayouts = [];
        private bool swapchainDirty;
        private bool imageAcquired;
        private bool acquireSemaphoreConsumed;
        private uint acquiredImageIndex;
        private ulong commandPool;
        private nint commandBuffer;
        private ulong frameFence;
        private ulong imageAvailableSemaphore;
        private ulong renderFinishedSemaphore;
        private bool commandBufferOpen;
        private ulong commandBufferGeneration;
        private int currentFrameIndex;
        private bool renderPassOpen;
        private VulkanTexture renderPassTexture;
        private uint renderPassSwapchainIndex;
        private VulkanBuffer dynamicVertexBuffer;
        private VulkanBuffer renderEffectConstantBuffer;
        private VulkanBuffer quadIndexBuffer;
        private byte* dynamicVertexBufferMapping;
        private byte* renderEffectConstantBufferMapping;
        private ulong dynamicVertexBufferOffset;
        private ulong sampler;
        private ulong descriptorSetLayout;
        private ulong descriptorPool;
        private ulong pipelineLayout;
        private ulong targetRenderPass;
        private ulong targetClearRenderPass;
        private ulong screenRenderPass;
        private ulong screenClearRenderPass;
        private ulong screenDiscardRenderPass;
        private PipelineSet targetPipelines;
        private PipelineSet screenPipelines;
        private HRenderContext currentContext = HRenderContext.Screen;
        public int MaxColorTargets => 4;
        private readonly ulong[] multiTargetPasses = new ulong[5];
        private int activeColorCount;
        private Image[] effectTextures = [];
        private RenderEffectPass activeRenderEffectPass;
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        private VulkanTexture currentTexture;
        private VulkanPrimitiveType currentPrimitiveType = VulkanPrimitiveType.Triangles;
        private int currentDrawMode;
        private bool currentAdditive;
        private bool currentScissorEnabled;
        private Rect currentScissorRect;
        private float currentOffsetX;
        private float currentOffsetY;
        private float vertexProjectionScaleX;
        private float vertexProjectionScaleY;
        private float vertexProjectionOffsetX;
        private float vertexProjectionOffsetY;
        private Transform2D? currentTransform;
        private ulong currentTransformStackVersion;
        private bool cachedBatchClipValid;
        private Rect cachedBatchClipSource;
        private Rect cachedBatchDeviceClip;
        private Image cachedBatchClipTarget;
        private int vertexCount;
        private int batchStartVertex;
        private int pendingDrawCommandCount;
        private int renderEffectParameterSnapshotCount;
        private int renderEffectConstantSlotsUsed;
        private VulkanDeviceImage whitePixel;
        private readonly RenderConstantCache pushConstantCache = new();
        private bool disposed;
        public VulkanGraphicsDriver(IGraphicsDriverHost host, nint vulkanLoaderHandle, IVulkanPlatformSurface platformSurface, int maxFramesInFlight = DefaultMaxFramesInFlight, bool preferRgbaSwapchainFormat = false)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.platformSurface = platformSurface ?? throw new ArgumentNullException(nameof(platformSurface));
            if (maxFramesInFlight <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxFramesInFlight));
            }

            this.maxFramesInFlight = maxFramesInFlight;
            this.preferRgbaSwapchainFormat = preferRgbaSwapchainFormat;
            this.vk = new VulkanNative(vulkanLoaderHandle);
            try
            {
                CreateInstanceAndSurface();
                SelectPhysicalDevice();
                CreateLogicalDevice();
                if (this.computeQueueSupported)
                    this.computeDevice = new VulkanComputeDevice(this, GetComputeLimits());
                VkPhysicalDeviceMemoryProperties selectedMemoryProperties;
                this.vk.VkGetPhysicalDeviceMemoryProperties(this.physicalDevice, &selectedMemoryProperties);
                this.memoryProperties = selectedMemoryProperties;
                CreateDynamicVertexBuffer();
                CreateRenderEffectConstantBuffer();
                CreateQuadIndexBuffer();
                CreateCommandResources();
                CreateSynchronizationResources();
                CreateDescriptorResources();
                this.targetRenderPass = CreateRenderPass(VkFormat.R8G8B8A8Unorm, VkAttachmentLoadOp.Load, VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ColorAttachmentOptimal);
                this.targetClearRenderPass = CreateRenderPass(VkFormat.R8G8B8A8Unorm, VkAttachmentLoadOp.Clear, VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal);
                this.targetPipelines = CreatePipelines(this.targetRenderPass);
                CreateSwapchain();
                RenderDevice = new VulkanRenderDevice(this);
                this.whitePixel = (VulkanDeviceImage)CreateImage(1, 1);
                UploadTextureData(this.whitePixel.Texture, 0, 0, 1, 1, new byte[] { 255, 255, 255, 255 });
                SubmitAndWait();
                LogSelectedDevice();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public RenderDevice RenderDevice { get; private set; }
        public object NativeSpriteBatch => null;
        public object NativeGraphicsDevice => this.device;
        public int BackBufferWidth => this.host.BackBufferWidth;
        public int BackBufferHeight => this.host.BackBufferHeight;
        public int DisplayWidth => this.host.DisplayWidth;
        public int DisplayHeight => this.host.DisplayHeight;
        public bool CanToggleFullScreen => this.host.CanToggleFullScreen;
        public bool IsFullScreen => this.host.IsFullScreen;
        public int PreferredBackBufferWidth { get; private set; } = 800;
        public int PreferredBackBufferHeight { get; private set; } = 600;
        public int ViewportWidth => GetCurrentTargetWidth();
        public int ViewportHeight => GetCurrentTargetHeight();
        public bool SupportsRenderEffects => true;
        public bool HasSurface => this.surface != 0;
        private bool IsScreenTarget => this.currentContext.IsScreen;

        internal void InvokeOnRenderThread(Action action)
        {
            this.host.InvokeOnRenderThread(action);
        }

        internal T InvokeOnRenderThread<T>(Func<T> action)
        {
            return this.host.InvokeOnRenderThread(action);
        }

        private static VulkanUploadFormat AssetFormat(string encoding)
        {
            VkFormat format = encoding switch
            {
                "rgba8888" => VkFormat.R8G8B8A8Unorm, "bgra8888" => VkFormat.B8G8R8A8Unorm, "rgba4444" => VkFormat.R4G4B4A4UnormPack16,
                "bgra4444" => VkFormat.B4G4R4A4UnormPack16, "bgr565" => VkFormat.B5G6R5UnormPack16,
                "rgb565" => VkFormat.R5G6B5UnormPack16, "bc1" => VkFormat.Bc1RgbaUnormBlock, "bc3" => VkFormat.Bc3UnormBlock,
                "bc4" => VkFormat.Bc4UnormBlock, "bc5" => VkFormat.Bc5UnormBlock,
                "bc7" => VkFormat.Bc7UnormBlock, "etc1" => VkFormat.Etc2R8G8B8UnormBlock,
                "rgba5551" => VkFormat.R5G5B5A1UnormPack16, "argb1555" => VkFormat.A1R5G5B5UnormPack16,
                "bc2" => VkFormat.Bc2UnormBlock, "bc6h-ufloat" => VkFormat.Bc6HUfloatBlock, "bc6h-sfloat" => VkFormat.Bc6HSfloatBlock,
                "etc2-rgb" => VkFormat.Etc2R8G8B8UnormBlock, "etc2-rgba1" => VkFormat.Etc2R8G8B8A1UnormBlock,
                "etc2-rgba" => VkFormat.Etc2R8G8B8A8UnormBlock,
                "eac-r11" => VkFormat.EacR11UnormBlock, "eac-rg11" => VkFormat.EacR11G11UnormBlock,
                "pvrtc1-2-rgba" or "pvrtc1-2-rgb" => VkFormat.Pvrtc1_2BppUnormBlockImg,
                "pvrtc1-4" or "pvrtc1-4-rgb" => VkFormat.Pvrtc1_4BppUnormBlockImg,
                "pvrtc2-2" => VkFormat.Pvrtc2_2BppUnormBlockImg, "pvrtc2-4" or "pvrtc2-4-rgb" => VkFormat.Pvrtc2_4BppUnormBlockImg,
                _ when Assets.AssetTextureCodec.TryAstc(encoding, out int index, out bool hdr) =>
                    (VkFormat)(hdr ? 1000066000 + index : 157 + 2 * index),
                _ => default
            };
            if (format == default) return default;
            var layout = Assets.AssetTextureCodec.Format(encoding switch
            {
                "argb1555" => "rgba5551", "bgra8888" => "rgba8888", "bgra4444" => "rgba4444", "bgr565" => "rgb565", _ => encoding
            });
            bool compressed = layout.BlockWidth > 1;
            return new(uint.MaxValue,encoding,format,compressed ? 0 : layout.BytesPerBlock,compressed,
                layout.BlockWidth,layout.BlockHeight,layout.BytesPerBlock);
        }

        public bool ConsumesUploadBeforeReturn => true;

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips)
        {
            var format = AssetFormat(encoding);
            if (format.Format == default || encoding.StartsWith("pvrtc", StringComparison.Ordinal) && !pvrtcFormatExtensionEnabled ||
                encoding.EndsWith("-hdr", StringComparison.Ordinal) && !astcHdrEnabled) return false;
            VkFormatProperties properties;
            vk.VkGetPhysicalDeviceFormatProperties(physicalDevice,format.Format,&properties);
            const VkFormatFeatureFlags required = VkFormatFeatureFlags.SampledImage | VkFormatFeatureFlags.SampledImageFilterLinear;
            return (properties.OptimalTilingFeatures & required) == required;
        }

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread) return InvokeOnRenderThread(() => CreateAssetTexture(encoding,mips,data));
            var format = AssetFormat(encoding);
            var first = mips[0];
            var texture = CreateTexture(first.Width,first.Height,format,false,mips.Count);
            try
            {
                UploadAssetMips(texture, mips, data.Span);
                return new VulkanDeviceImage(this,texture,true,0,0,first.Width,first.Height);
            }
            catch { texture.Dispose(); throw; }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            VulkanTexture texture = CreateNativeTexture(width, height, false);
            return new VulkanDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            VulkanDeviceImage image = (VulkanDeviceImage)CreateImage(width, height);
            try
            {
                UploadTextureData(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            VulkanTexture texture = CreateNativeTexture(width, height, true);
            return new VulkanDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not VulkanTexture texture)
            {
                throw new ArgumentException("Expected a Vulkan texture.", nameof(nativeTexture));
            }

            return new VulkanDeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not VulkanTexture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected a Vulkan render target texture.", nameof(nativeRenderTarget));
            }

            return new VulkanDeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            VulkanTexture source = GetTexture(image);
            VulkanDeviceImage copy = (VulkanDeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            VulkanTexture texture = GetTexture(image);
            byte[] rgba = ReadTextureData(texture);
            int pixelCount = Math.Min(data.Length, texture.Width * texture.Height);
            for (int i = 0, source = 0; i < pixelCount; i++, source += 4)
            {
                data[i] = rgba[source] | rgba[source + 1] << 8 | rgba[source + 2] << 16 | rgba[source + 3] << 24;
            }
        }

        public void SetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Write(this, image, null, data)) return;
            VulkanTexture texture = GetTexture(image);
            byte[] rgba = ConvertPackedAbgrToRgba(data, texture.Width, texture.Height);
            UploadTextureData(texture, 0, 0, texture.Width, texture.Height, rgba);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            VulkanTexture texture = GetTexture(image);
            Rect rect = destination ?? new Rect(0, 0, texture.Width, texture.Height);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            byte[] rgba = data switch
            {
                int[] ints => ConvertPackedAbgrToRgba(ints, rect.Width, rect.Height),
                ushort[] ushorts => ConvertRgb565ToRgba(ushorts, rect.Width, rect.Height),
                byte[] bytes => ImagePixels.GetRgbaBytes(bytes, rect.Width, rect.Height),
                _ => throw new NotSupportedException($"Unsupported texture data type: {data.GetType().FullName}")
            };
            UploadTextureData(texture, rect.X, rect.Y, rect.Width, rect.Height, rgba);
        }

        public void SetPreferredBackBufferSize(int width, int height)
        {
            PreferredBackBufferWidth = Math.Max(1, width);
            PreferredBackBufferHeight = Math.Max(1, height);
        }

        public void SetFullScreen(bool isFullScreen)
        {
            this.host.SetFullScreen(isFullScreen);
        }

        public void SetHardwareModeSwitch(bool hardwareModeSwitch)
        {
        }

        public void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations)
        {
        }

        public void ApplyScreenChanges()
        {
            if (!IsFullScreen)
            {
                this.host.SetPreferredWindowSize(PreferredBackBufferWidth, PreferredBackBufferHeight);
            }
        }

        public void ToggleFullScreen()
        {
            this.host.ToggleFullScreen();
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            this.currentAdditive = drawMode == (int)DrawMode.Additive;
            this.currentTransform = transform;
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            UpdateVertexProjection();
            if (rasterizerMode != RenderRasterizerMode.Scissor)
            {
                SetScissorState(false, default);
            }

            Context.SpriteBatchBegan = true;
        }

        public void EndFrame()
        {
            SubmitPendingDraws();
            if (this.renderPassTexture?.HasMultisample == true) EndRenderPass();
            Context.SpriteBatchBegan = false;
            SetScissorState(false, default);
        }

        public void SetupPrimitiveMatrices()
        {
            RefreshScreenProjection();
        }

        public void SetupPrimitiveMatrices(int width, int height)
        {
            RefreshScreenProjection();
        }

        public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch)
        {
            SubmitPendingDraws();
            if (!startSpriteBatch || graphics == null)
            {
                return;
            }

            Transform2D? transform = GetCurrentTransform();
            SetScissorState(false, default);
            BeginFrame((int)graphics.DrawMode, RenderSortMode.Deferred, RenderRasterizerMode.Default, transform);
        }

        public void OnClientSizeChanged(int framebufferExtraWidth = 0, int framebufferExtraHeight = 0)
        {
            this.screenFramebufferExtraWidth = Math.Max(0, framebufferExtraWidth);
            this.screenFramebufferExtraHeight = Math.Max(0, framebufferExtraHeight);
            this.swapchainDirty = true;
            RefreshScreenProjection();
        }

        public void AttachSurface(IVulkanPlatformSurface newPlatformSurface)
        {
            if (newPlatformSurface == null)
            {
                throw new ArgumentNullException(nameof(newPlatformSurface));
            }

            if (!this.host.IsRenderThread)
            {
                InvokeOnRenderThread(() => AttachSurface(newPlatformSurface));
                return;
            }

            if (this.disposed)
            {
                throw new ObjectDisposedException(nameof(VulkanGraphicsDriver));
            }

            DetachSurface();
            this.platformSurface = newPlatformSurface;
            try
            {
                CreatePlatformSurface();
                uint presentSupported = 0;
                VulkanNative.Check(this.vk.VkGetPhysicalDeviceSurfaceSupportKHR(this.physicalDevice, this.queueFamilyIndex, this.surface, &presentSupported), "vkGetPhysicalDeviceSurfaceSupportKHR(reattach)");
                if (presentSupported == 0)
                {
                    throw new NotSupportedException("The selected Vulkan queue cannot present to the recreated platform surface.");
                }

                this.swapchainDirty = true;
                CreateSwapchain();
            }
            catch
            {
                if (this.surface != 0)
                {
                    this.vk.VkDestroySurfaceKHR(this.instance, this.surface, null);
                    this.surface = 0;
                }

                throw;
            }
        }

        public void DetachSurface()
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnRenderThread(DetachSurface);
                return;
            }

            if (this.surface == 0)
            {
                return;
            }

            if (this.device != 0)
            {
                if (this.commandBufferOpen)
                {
                    SubmitAndWait();
                }

                VulkanNative.Check(this.vk.VkDeviceWaitIdle(this.device), "vkDeviceWaitIdle(detach surface)");
                ReleaseCompletedFrameResources();
                DestroySwapchainResources();
            }

            this.vk.VkDestroySurfaceKHR(this.instance, this.surface, null);
            this.surface = 0;
            this.swapchainDirty = true;
        }

        private void RefreshScreenProjection()
        {
            if (!IsScreenTarget)
            {
                return;
            }

            SubmitPendingDraws();
            UpdateVertexProjection();
            this.cachedBatchClipValid = false;
        }

        internal VulkanTexture CreateNativeTexture(int width, int height, bool renderTarget)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnRenderThread(() => CreateNativeTexture(width, height, renderTarget));
            }

            VulkanUploadFormat format = UncompressedUploadFormat((uint)RawTextureFormat.Rgba8888, VkFormat.R8G8B8A8Unorm, 4);
            return CreateTexture(Math.Max(1, width), Math.Max(1, height), format, renderTarget);
        }

        internal static string GetRawTextureFormatName(uint sourceFormat)
        {
            return RawTextureFormats.TryGetInfo(sourceFormat, out RawTextureFormatInfo info) ? info.Name : $"Unknown_{sourceFormat}";
        }

        internal void UploadTextureData(VulkanTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            if (texture?.HasMultisample == true)
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            if (texture == null || texture.IsDisposed || width <= 0 || height <= 0)
            {
                return;
            }

            int byteCount = checked(width * height * 4);
            if (rgba.Length < byteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the destination region.", nameof(rgba));
            }

            if (!this.host.IsRenderThread)
            {
                byte[] copy = rgba[..byteCount].ToArray();
                InvokeOnRenderThread(() => UploadTextureData(texture, x, y, width, height, copy));
                return;
            }

            if (texture.UploadFormat.Format == VkFormat.B8G8R8A8Unorm)
            {
                var bgra = rgba[..byteCount].ToArray();
                Assets.AssetTextureUpload.SwapRedBlue(bgra);
                UploadTextureBytes(texture, x, y, width, height, bgra, width * 4, texture.UploadFormat);
            }
            else if (texture.UploadFormat.Format is VkFormat.R4G4B4A4UnormPack16 or VkFormat.B4G4R4A4UnormPack16
                or VkFormat.R5G6B5UnormPack16 or VkFormat.B5G6R5UnormPack16)
            {
                // Mutable image edits supply RGBA8 independently of the original bundle layout.
                var format = texture.UploadFormat.Format;
                bool reverse = format is VkFormat.B4G4R4A4UnormPack16 or VkFormat.B5G6R5UnormPack16;
                bool rgb565 = format is VkFormat.R5G6B5UnormPack16 or VkFormat.B5G6R5UnormPack16;
                var words = GC.AllocateUninitializedArray<ushort>(byteCount / 4);
                for (int i = 0; i < words.Length; i++)
                {
                    int offset = i * 4, r = rgba[offset + (reverse ? 2 : 0)], g = rgba[offset + 1], b = rgba[offset + (reverse ? 0 : 2)];
                    words[i] = rgb565 ? (ushort)((r >> 3) << 11 | (g >> 2) << 5 | (b >> 3))
                        : (ushort)((r >> 4) << 12 | (g >> 4) << 8 | (b & 0xF0) | (rgba[offset + 3] >> 4));
                }
                UploadTextureBytes(texture, x, y, width, height, System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()), width * 2, texture.UploadFormat);
            }
            else if (texture.UploadFormat.IsCompressed)
                throw new NotSupportedException("Use the resource image to edit a block-compressed texture.");
            else UploadTextureBytes(texture, x, y, width, height, rgba[..byteCount], width * 4, texture.UploadFormat);
        }

        internal byte[] ReadTextureData(VulkanTexture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return [];
            }

            if (!this.host.IsRenderThread)
            {
                return InvokeOnRenderThread(() => ReadTextureData(texture));
            }

            if (texture.UploadFormat.IsCompressed)
            {
                throw new NotSupportedException("Compressed Vulkan textures cannot be locked for CPU access.");
            }

            SubmitPendingDraws();
            EndRenderPass();
            int nativeByteCount = checked(texture.Width * texture.Height * texture.UploadFormat.SourceBytesPerPixel);
            VulkanBuffer readback = CreateBuffer((ulong)nativeByteCount, VkBufferUsageFlags.TransferDst, VkMemoryPropertyFlags.HostVisible);
            VkImageLayout restoreLayout = texture.Layout == VkImageLayout.Undefined ? VkImageLayout.ShaderReadOnlyOptimal : texture.Layout;
            TransitionTexture(texture, VkImageLayout.TransferSrcOptimal);
            VkBufferImageCopy copyRegion = CreateCopyRegion(0, 0, texture.Width, texture.Height);
            this.vk.VkCmdCopyImageToBuffer(this.commandBuffer, texture.Image, VkImageLayout.TransferSrcOptimal, readback.Buffer, 1, &copyRegion);
            TransitionTexture(texture, restoreLayout);
            SubmitAndWait();
            byte[] native = new byte[nativeByteCount];
            CopyFromMappedBuffer(readback, native);
            DestroyBuffer(readback);
            return ConvertNativeTextureToRgba(texture.UploadFormat, native, texture.Width, texture.Height);
        }

        internal void SetCurrentContext(HRenderContext context)
        {
            if (this.currentContext == context)
            {
                return;
            }

            SubmitPendingDraws();
            EndRenderPass();
            this.currentContext = context;
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            UpdateVertexProjection();
        }

        internal void Clear(Color color)
        {
            SubmitPendingDraws();
            Rect rect = this.currentScissorEnabled ? this.currentScissorRect : new Rect(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight());
            if (TryBeginRenderPassWithClear(rect, color))
            {
                return;
            }

            EnsureTargetRenderPass();
            ClearAttachment(rect, color);
        }

        internal void ClearRect(Rect rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            rect = Context.MapOutputClearRect(this.currentContext, rect);

            SubmitPendingDraws();
            Color clearColor = new(0, 0, 0, 0);
            if (TryBeginRenderPassWithClear(rect, clearColor))
            {
                return;
            }

            EnsureTargetRenderPass();
            ClearAttachment(rect, clearColor);
        }

        internal bool ConfigureBatch(VulkanPrimitiveType primitiveType, Image textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY)
        {
            VulkanTexture texture = textureImage == null ? null : GetTexture(textureImage);
            bool additive = drawMode == (int)DrawMode.Additive;
            // Additive is encoded in vertex alpha and uses the normal blend state.
            drawMode = additive ? (int)DrawMode.Normal : drawMode;
            bool scissorEnabled = clipRect.HasValue;
            ulong transformStackVersion = Context.TransformStackVersion;
            if (this.currentTransformStackVersion != transformStackVersion)
            {
                this.currentTransform = GetCurrentTransform();
                this.currentTransformStackVersion = transformStackVersion;
                this.cachedBatchClipValid = false;
            }

            this.currentOffsetX = offsetX;
            this.currentOffsetY = offsetY;
            Rect scissorRect = default;
            if (scissorEnabled)
            {
                Rect sourceClip = clipRect.Value;
                Image target = this.currentContext.Image;
                if (this.cachedBatchClipValid && this.cachedBatchClipSource == sourceClip && ReferenceEquals(this.cachedBatchClipTarget, target))
                {
                    scissorRect = this.cachedBatchDeviceClip;
                }
                else
                {
                    scissorRect = VulkanRenderDevice.GetDeviceClipRect(Context, sourceClip, this.currentContext, this.currentTransform);
                    this.cachedBatchClipValid = true;
                    this.cachedBatchClipSource = sourceClip;
                    this.cachedBatchDeviceClip = scissorRect;
                    this.cachedBatchClipTarget = target;
                }
            }

            if (this.currentPrimitiveType != primitiveType || !ReferenceEquals(this.currentTexture, texture) || this.currentDrawMode != drawMode || this.currentScissorEnabled != scissorEnabled || scissorEnabled && this.currentScissorRect != scissorRect)
            {
                FlushBatch();
                this.currentPrimitiveType = primitiveType;
                this.currentTexture = texture;
                this.currentDrawMode = drawMode;
                SetScissorState(scissorEnabled, scissorRect);
            }

            this.currentAdditive = additive;
            if (primitiveType == VulkanPrimitiveType.IndexedQuads && this.batchStartVertex == this.vertexCount)
            {
                AlignQuadBatchStart();
            }

            return !scissorEnabled || !scissorRect.IsEmpty();
        }

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, VulkanBatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
        {
            if (image == null || source.Width <= 0 || source.Height <= 0 || destination.Width == 0.0 || destination.Height == 0.0)
            {
                return;
            }

            VulkanTexture texture = GetTexture(image);
            this.currentTexture = texture;
            this.currentAdditive = additive;
            if (extraOffset)
            {
                destination.X -= this.currentOffsetX;
                destination.Y -= this.currentOffsetY;
            }

            float sourceX = source.X;
            float sourceY = source.Y;
            if (sourceOffsetsUsed)
            {
                sourceX += image.S / image.InvScale;
                sourceY += image.T / image.InvScale;
            }

            bool mirrorX = (effects & VulkanBatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & VulkanBatchEffects.MirrorVertically) != 0;
            float u1 = (sourceX + (mirrorX ? source.Width : 0)) / image.TextureWidth * image.InvScale;
            float u2 = (sourceX + (mirrorX ? 0 : source.Width)) / image.TextureWidth * image.InvScale;
            float v1 = (sourceY + (mirrorY ? source.Height : 0)) / image.TextureHeight * image.InvScale;
            float v2 = (sourceY + (mirrorY ? 0 : source.Height)) / image.TextureHeight * image.InvScale;
            VertexColor vertexColor = ToVertexColor(color, additive);
            if (this.vertexCount > MaxQuadIndexVertices - 4)
            {
                SubmitPendingDraws();
            }

            AlignQuadBatchStart();
            EnsureVertexCapacity(4);
            float left = (float)destination.X;
            float top = (float)destination.Y;
            float right = (float)(destination.X + destination.Width);
            float bottom = (float)(destination.Y + destination.Height);
            AddTexturedVertex(left, top, u1, v1, vertexColor, localTransform, center);
            AddTexturedVertex(right, top, u2, v1, vertexColor, localTransform, center);
            AddTexturedVertex(left, bottom, u1, v2, vertexColor, localTransform, center);
            AddTexturedVertex(right, bottom, u2, v2, vertexColor, localTransform, center);
        }

        internal void AddQuadVertices(Span<TriVertex> sourceVertices, Color? overrideColor)
        {
            if (sourceVertices.Length < 4)
            {
                return;
            }

            if (this.vertexCount > MaxQuadIndexVertices - 4)
            {
                SubmitPendingDraws();
            }

            AlignQuadBatchStart();
            EnsureVertexCapacity(4);
            VertexColor defaultColor = ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
            for (int i = 0; i < 4; i++)
            {
                TriVertex vertex = sourceVertices[i];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : defaultColor;
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
            }
        }

        internal void AddTriVertices(Span<TriVertex> sourceVertices, int triangleCount, Color? overrideColor)
        {
            int count = Math.Min(sourceVertices.Length, triangleCount * 3);
            EnsureVertexCapacity(count);
            for (int i = 0; i < count; i++)
            {
                TriVertex vertex = sourceVertices[i];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
            }
        }

        internal void AddColorVertex(float x, float y, Color color, bool halfPixelOffset = false)
        {
            EnsureVertexCapacity(1);
            AddVertex(x, y, 0f, 0f, ToVertexColor(color, this.currentAdditive), halfPixelOffset);
        }

        internal VulkanDeviceImage GetWhitePixelImage()
        {
            return this.whitePixel;
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            FlushBatch();
            this.activeRenderEffectPass = pass;
            effectTextures = pass?.TextureSlots ?? [];
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
        }

        internal static VulkanTexture GetTexture(Image image)
        {
            if (image?.GetRenderSource() is not VulkanDeviceImage deviceImage || deviceImage.Texture == null)
            {
                throw new ArgumentException("Expected a Vulkan device image.", nameof(image));
            }

            return deviceImage.Texture;
        }

        private static byte[] ConvertRgb565ToRgba(ReadOnlySpan<ushort> pixels, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, pixels.Length);
            for (int i = 0, destination = 0; i < count; i++, destination += 4)
            {
                ushort value = pixels[i];
                rgba[destination] = (byte)(((value >> 11) & 0x1F) * 255 / 31);
                rgba[destination + 1] = (byte)(((value >> 5) & 0x3F) * 255 / 63);
                rgba[destination + 2] = (byte)((value & 0x1F) * 255 / 31);
                rgba[destination + 3] = 255;
            }

            return rgba;
        }

        private static TextureRegion GetTextureRegion(Image image, VulkanTexture texture)
        {
            int sourceX = 0;
            int sourceY = 0;
            Image renderSource = image.GetRenderSource();
            Image current = image;
            int depth = 0;
            while (current != null && depth++ < 32)
            {
                sourceX += current.S;
                sourceY += current.T;
                if (ReferenceEquals(current, renderSource))
                {
                    break;
                }

                current = current.ParentImage;
            }

            float invScale = image.InvScale > 0f ? image.InvScale : 1f;
            return new TextureRegion(sourceX / (float)texture.Width, sourceY / (float)texture.Height, image.GetWidth() * invScale / texture.Width, image.GetHeight() * invScale / texture.Height, 1.0f / texture.Width, 1.0f / texture.Height, 0f);
        }

        private void AddTexturedVertex(float x, float y, float u, float v, VertexColor color, Transform2D? localTransform = null, Vector2 center = default)
        {
            AddVertex(x, y, u, v, color, false, localTransform, center);
        }

        private void AddVertex(float x, float y, float u, float v, VertexColor color, bool halfPixelOffset, Transform2D? localTransform = null, Vector2 center = default)
        {
            x += this.currentOffsetX;
            y += this.currentOffsetY;
            if (localTransform.HasValue)
            {
                Vector2 transformed = localTransform.Value.Transform(new Vector2(x - center.X, y - center.Y));
                x = transformed.X;
                y = transformed.Y;
            }

            if (this.currentTransform.HasValue)
            {
                Vector2 transformed = this.currentTransform.Value.Transform(new Vector2(x, y));
                x = transformed.X;
                y = transformed.Y;
            }

            if (halfPixelOffset)
            {
                x -= 0.5f;
                y -= 0.5f;
            }

            float projectedX = x * this.vertexProjectionScaleX + this.vertexProjectionOffsetX;
            float projectedY = y * this.vertexProjectionScaleY + this.vertexProjectionOffsetY;
            ApplySurfaceTransformCompensation(ref projectedX, ref projectedY);
            this.vertices[this.vertexCount++] = new VulkanVertex(projectedX, projectedY, u, v, color.R, color.G, color.B, color.A);
        }

        private void EnsureVertexCapacity(int required)
        {
            int requiredCapacity = checked(this.vertexCount + required);
            if (requiredCapacity <= this.vertices.Length)
            {
                return;
            }

            int newCapacity = this.vertices.Length;
            while (newCapacity < requiredCapacity)
            {
                newCapacity = checked(newCapacity * 2);
            }

            Array.Resize(ref this.vertices, newCapacity);
        }

        private void AlignQuadBatchStart()
        {
            if (this.batchStartVertex != this.vertexCount)
            {
                return;
            }

            int padding = (4 - (this.vertexCount & 3)) & 3;
            if (padding == 0)
            {
                return;
            }

            EnsureVertexCapacity(padding);
            Array.Clear(this.vertices, this.vertexCount, padding);
            this.vertexCount += padding;
            this.batchStartVertex = this.vertexCount;
        }

        private void EnsurePendingDrawCommandCapacity()
        {
            if (this.pendingDrawCommandCount >= this.pendingDrawCommands.Length)
            {
                Array.Resize(ref this.pendingDrawCommands, checked(this.pendingDrawCommands.Length * 2));
            }
        }

        private void EnsureRenderEffectParameterSnapshotCapacity()
        {
            if (this.renderEffectParameterSnapshotCount >= this.renderEffectParameterSnapshots.Length)
            {
                Array.Resize(ref this.renderEffectParameterSnapshots, checked(this.renderEffectParameterSnapshots.Length * 2));
            }
        }

        private void FlushBatch()
        {
            int count = this.vertexCount - this.batchStartVertex;
            if (count == 0)
            {
                return;
            }

            if (this.currentPrimitiveType == VulkanPrimitiveType.IndexedQuads && (count & 3) != 0)
            {
                throw new InvalidOperationException("Vulkan indexed quad batches must contain a multiple of four vertices.");
            }

            bool renderEffectActive = this.activeRenderEffectPass != null && this.currentContext == this.activeRenderEffectContext;
            if (!renderEffectActive && this.pendingDrawCommandCount > 0)
            {
                ref PendingDrawCommand previous = ref this.pendingDrawCommands[this.pendingDrawCommandCount - 1];
                if (previous.RenderEffectPass == null && previous.FirstVertex + previous.VertexCount == this.batchStartVertex && previous.PrimitiveType == this.currentPrimitiveType && ReferenceEquals(previous.Texture, this.currentTexture) && previous.DrawMode == this.currentDrawMode && previous.ScissorEnabled == this.currentScissorEnabled && (!this.currentScissorEnabled || previous.ScissorRect == this.currentScissorRect))
                {
                    previous.VertexCount += count;
                    this.batchStartVertex = this.vertexCount;
                    return;
                }
            }

            EnsurePendingDrawCommandCapacity();
            int parameterSnapshotIndex = -1;
            if (renderEffectActive)
            {
                EnsureRenderEffectParameterSnapshotCapacity();
                parameterSnapshotIndex = this.renderEffectParameterSnapshotCount++;
                this.renderEffectParameterSnapshots[parameterSnapshotIndex] = this.activeRenderEffectParameters;
            }

            this.pendingDrawCommands[this.pendingDrawCommandCount++] = new PendingDrawCommand
            {
                Textures = renderEffectActive ? effectTextures : null,
                RenderEffectPass = renderEffectActive ? this.activeRenderEffectPass : null,
                RenderEffectParameterSnapshotIndex = parameterSnapshotIndex,
                FirstVertex = this.batchStartVertex,
                VertexCount = count,
                PrimitiveType = this.currentPrimitiveType,
                Texture = this.currentTexture,
                DrawMode = this.currentDrawMode,
                ScissorEnabled = this.currentScissorEnabled,
                ScissorRect = this.currentScissorRect
            };
            this.batchStartVertex = this.vertexCount;
        }

        private void SubmitPendingDraws()
        {
            FlushBatch();
            if (this.pendingDrawCommandCount == 0)
            {
                return;
            }

            VulkanTexture fallbackTexture = this.whitePixel?.Texture;
            for (int i = 0; i < this.pendingDrawCommandCount; i++)
            {
                VulkanTexture texture = this.pendingDrawCommands[i].Texture ?? fallbackTexture;
                if (texture == null)
                {
                    throw new InvalidOperationException("The Vulkan white texture has not been initialized.");
                }

                if (ReferenceEquals(texture, GetCurrentRenderTargetTexture()))
                {
                    throw new InvalidOperationException("A Vulkan render target cannot be sampled while it is active.");
                }

                PrepareEffectSample(texture);
                if (pendingDrawCommands[i].Textures is { } slots)
                    foreach (var image in slots) if (image != null) PrepareEffectSample(GetTexture(image));
            }

            EnsureTargetRenderPass(pendingDrawCommands[0].RenderEffectPass != null ? currentContext.TargetCount : 1);
            uint effectConstantOffset = UploadRenderEffectConstants();
            int byteCount = checked(this.vertexCount * sizeof(VulkanVertex));
            VulkanBuffer vertexBuffer = this.dynamicVertexBuffer;
            ulong vertexOffset;
            if (TryUploadDynamicVertices(byteCount, out vertexOffset))
            {
                vertexBuffer = this.dynamicVertexBuffer;
            }
            else
            {
                vertexBuffer = CreateBuffer((ulong)byteCount, VkBufferUsageFlags.VertexBuffer, VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent);
                fixed (VulkanVertex* source = this.vertices)
                {
                    CopyToMappedBuffer(vertexBuffer, new ReadOnlySpan<byte>(source, byteCount));
                }

                this.commandBuffersToRelease.Add(vertexBuffer);
                vertexOffset = 0;
            }

            ulong nativeVertexBuffer = vertexBuffer.Buffer;
            this.vk.VkCmdBindVertexBuffers(this.commandBuffer, 0, 1, &nativeVertexBuffer, &vertexOffset);
            this.vk.VkCmdBindIndexBuffer(this.commandBuffer, this.quadIndexBuffer.Buffer, 0, VkIndexType.UInt16);
            PipelineSet pipelines = IsScreenTarget ? this.screenPipelines
                : IsMultisampleTarget ? this.multisamplePipelines : this.targetPipelines;
            this.pushConstantCache.Invalidate();
            ulong appliedPipeline = 0;
            ulong appliedDescriptorSet = 0;
            uint appliedDynamicOffset = uint.MaxValue;
            for (int i = 0; i < this.pendingDrawCommandCount; i++)
            {
                ref PendingDrawCommand command = ref this.pendingDrawCommands[i];
                VulkanTexture texture = command.Texture ?? fallbackTexture;
                EnsureTargetRenderPass(command.RenderEffectPass != null ? currentContext.TargetCount : 1);
                bool lines = command.PrimitiveType == VulkanPrimitiveType.Lines;
                ulong effectPipeline = command.RenderEffectPass == null
                    ? 0
                    : GetRenderEffectPipeline(command.RenderEffectPass, (DrawMode)command.DrawMode, IsScreenTarget, lines);
                ulong pipeline = effectPipeline != 0 ? effectPipeline : GetBatchPipeline(pipelines, command.DrawMode, lines);

                if (appliedPipeline != pipeline)
                {
                    this.vk.VkCmdBindPipeline(this.commandBuffer, VkPipelineBindPoint.Graphics, pipeline);
                    appliedPipeline = pipeline;
                }

                ApplyScissor(command.ScissorEnabled, command.ScissorRect);
                uint dynamicOffset = effectPipeline == 0 ? 0
                    : checked(effectConstantOffset + (uint)((ulong)command.RenderEffectParameterSnapshotIndex * RenderEffectConstantBufferStride));
                var effect = effectPipeline == 0 ? null : EffectLayout(command.RenderEffectPass);
                if (command.Textures is { Length: > 0 } && command.Textures[0] != null) texture = GetTexture(command.Textures[0]);
                ulong descriptorSet = effect == null ? texture.DescriptorSet : AllocateEffectSet(effect, command.Textures ?? [], texture);
                if (appliedDescriptorSet != descriptorSet || appliedDynamicOffset != dynamicOffset)
                {
                    bool dynamic = effect?.HasUniform ?? true;
                    this.vk.VkCmdBindDescriptorSets(this.commandBuffer, VkPipelineBindPoint.Graphics, effect?.Pipeline ?? pipelineLayout,
                        0, 1, &descriptorSet, dynamic ? 1u : 0u, dynamic ? &dynamicOffset : null);
                    appliedDescriptorSet = descriptorSet;
                    appliedDynamicOffset = dynamicOffset;
                }

                if (effectPipeline == 0)
                {
                    BatchPushConstants constants = new()
                    {
                        UseTexture = command.Texture == null ? 0 : 1,
                    };
                    if (this.pushConstantCache.Update(constants))
                    {
                        this.vk.VkCmdPushConstants(this.commandBuffer, this.pipelineLayout, VkShaderStageFlags.Fragment, 0, (uint)sizeof(BatchPushConstants), &constants);
                    }
                }

                if (command.PrimitiveType == VulkanPrimitiveType.IndexedQuads)
                {
                    this.vk.VkCmdDrawIndexed(this.commandBuffer, checked((uint)(command.VertexCount / 4 * 6)), 1, checked((uint)(command.FirstVertex / 4 * 6)), 0, 0);
                }
                else
                {
                    this.vk.VkCmdDraw(this.commandBuffer, (uint)command.VertexCount, 1, (uint)command.FirstVertex, 0);
                }
            }

            Array.Clear(this.pendingDrawCommands, 0, this.pendingDrawCommandCount);
            this.pendingDrawCommandCount = 0;
            this.renderEffectParameterSnapshotCount = 0;
            this.vertexCount = 0;
            this.batchStartVertex = 0;
        }

        public void Present()
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnRenderThread(Present);
                return;
            }

            SubmitPendingDraws();
            EnsureCommandBuffer();
            AcquireSwapchainImage();
            EnsureCommandBuffer();
            EndRenderPass();
            PrepareSwapchainImageForPresent();
            SubmitCommandBuffer(true, false);
            ulong nativeSwapchain = this.swapchain;
            ulong waitSemaphore = this.renderFinishedSemaphore;
            uint imageIndex = this.acquiredImageIndex;
            VkPresentInfoKhr presentInfo = new()
            {
                SType = VkStructureType.PresentInfoKhr,
                WaitSemaphoreCount = 1,
                PWaitSemaphores = &waitSemaphore,
                SwapchainCount = 1,
                PSwapchains = &nativeSwapchain,
                PImageIndices = &imageIndex
            };
            VkResult result = this.vk.VkQueuePresentKHR(this.queue, &presentInfo);
            this.imageAcquired = false;
            this.acquireSemaphoreConsumed = false;
            // VK_SUBOPTIMAL_KHR is still usable. Rebuilding immediately can cause an endless
            // swapchain recreation loop on Android drivers that return it persistently.
            if (result == VkResult.ErrorOutOfDateKhr)
            {
                this.swapchainDirty = true;
            }
            else if (result != VkResult.Success && result != VkResult.SuboptimalKhr)
            {
                VulkanNative.Check(result, "vkQueuePresentKHR");
            }

            SelectFrameResources((this.currentFrameIndex + 1) % this.frameResources.Length);
        }

        private void CreateInstanceAndSurface()
        {
            byte[] applicationName = Encoding.UTF8.GetBytes("WindEngine application" + '\0');
            byte[] engineName = "WindEngine.Vulkan\0"u8.ToArray();
            List<string> requiredExtensions = [.. this.platformSurface.RequiredInstanceExtensions];
            const string features2 = "VK_KHR_get_physical_device_properties2";
            features2ExtensionEnabled = requiredExtensions.Contains(features2) || HasExtension(features2, instanceExtension: true);
            if (features2ExtensionEnabled && !requiredExtensions.Contains(features2)) requiredExtensions.Add(features2);
            nint[] extensionPointers = new nint[requiredExtensions.Count];
            for (int i = 0; i < requiredExtensions.Count; i++)
            {
                extensionPointers[i] = Marshal.StringToCoTaskMemUTF8(requiredExtensions[i]);
            }

            try
            {
                fixed (byte* applicationNamePointer = applicationName)
                fixed (byte* engineNamePointer = engineName)
                fixed (nint* extensionPointersPointer = extensionPointers)
                {
                    VkApplicationInfo applicationInfo = new()
                    {
                        SType = VkStructureType.ApplicationInfo,
                        PApplicationName = applicationNamePointer,
                        ApplicationVersion = 1,
                        PEngineName = engineNamePointer,
                        EngineVersion = 1,
                        ApiVersion = VulkanNative.ApiVersion10
                    };
                    VkInstanceCreateInfo createInfo = new()
                    {
                        SType = VkStructureType.InstanceCreateInfo,
                        PApplicationInfo = &applicationInfo,
                        EnabledExtensionCount = (uint)extensionPointers.Length,
                        PpEnabledExtensionNames = (byte**)extensionPointersPointer
                    };
                    nint createdInstance = 0;
                    VulkanNative.Check(this.vk.VkCreateInstance(&createInfo, null, &createdInstance), "vkCreateInstance");
                    this.instance = createdInstance;
                }
            }
            finally
            {
                foreach (nint extensionPointer in extensionPointers)
                {
                    Marshal.FreeCoTaskMem(extensionPointer);
                }
            }

            this.vk.LoadInstance(this.instance);
            CreatePlatformSurface();
        }

        private void CreatePlatformSurface()
        {
            this.surface = this.platformSurface.CreateSurface(this.instance, name => this.vk.GetInstanceProcAddress(this.instance, name));
            if (this.surface == 0)
            {
                throw new InvalidOperationException("The platform Vulkan surface provider returned a null surface.");
            }
        }

        private void SelectPhysicalDevice()
        {
            uint deviceCount = 0;
            VulkanNative.Check(this.vk.VkEnumeratePhysicalDevices(this.instance, &deviceCount, null), "vkEnumeratePhysicalDevices(count)");
            if (deviceCount == 0)
            {
                throw new NotSupportedException("No Vulkan physical device is available.");
            }

            nint[] devices = new nint[deviceCount];
            fixed (nint* devicesPointer = devices)
            {
                VulkanNative.Check(this.vk.VkEnumeratePhysicalDevices(this.instance, &deviceCount, devicesPointer), "vkEnumeratePhysicalDevices");
            }

            foreach (nint candidate in devices)
            {
                uint queueFamilyCount = 0;
                this.vk.VkGetPhysicalDeviceQueueFamilyProperties(candidate, &queueFamilyCount, null);
                if (queueFamilyCount == 0)
                {
                    continue;
                }

                VkQueueFamilyProperties[] queueFamilies = new VkQueueFamilyProperties[queueFamilyCount];
                fixed (VkQueueFamilyProperties* queueFamiliesPointer = queueFamilies)
                {
                    this.vk.VkGetPhysicalDeviceQueueFamilyProperties(candidate, &queueFamilyCount, queueFamiliesPointer);
                }

                uint selectedFamily = uint.MaxValue;
                for (uint family = 0; family < queueFamilyCount; family++)
                {
                    if ((queueFamilies[family].QueueFlags & VkQueueFlags.Graphics) == 0)
                    {
                        continue;
                    }

                    uint presentSupported = 0;
                    VkResult result = this.vk.VkGetPhysicalDeviceSurfaceSupportKHR(candidate, family, this.surface, &presentSupported);
                    if (result != VkResult.Success || presentSupported == 0)
                        continue;
                    if (selectedFamily == uint.MaxValue)
                        selectedFamily = family;
                    if ((queueFamilies[family].QueueFlags & VkQueueFlags.Compute) == 0)
                        continue;
                    selectedFamily = family;
                    break;
                }
                if (selectedFamily == uint.MaxValue)
                    continue;

                this.physicalDevice = candidate;
                this.queueFamilyIndex = selectedFamily;
                this.computeQueueSupported = (queueFamilies[selectedFamily].QueueFlags & VkQueueFlags.Compute) != 0;
                return;
            }

            throw new NotSupportedException("No Vulkan queue supports both graphics and the platform surface.");
        }

        private void CreateLogicalDevice()
        {
            const int physicalDeviceFeatureCount = 55;
            const int textureCompressionEtc2FeatureIndex = 20;
            const int textureCompressionAstcLdrFeatureIndex = 21;
            const int textureCompressionBcFeatureIndex = 22;
            float queuePriority = 1f;
            VkDeviceQueueCreateInfo queueCreateInfo = new()
            {
                SType = VkStructureType.DeviceQueueCreateInfo,
                QueueFamilyIndex = this.queueFamilyIndex,
                QueueCount = 1,
                PQueuePriorities = &queuePriority
            };
            uint* supportedFeatures = stackalloc uint[physicalDeviceFeatureCount];
            uint* enabledFeatures = stackalloc uint[physicalDeviceFeatureCount];
            new Span<uint>(supportedFeatures, physicalDeviceFeatureCount).Clear();
            new Span<uint>(enabledFeatures, physicalDeviceFeatureCount).Clear();
            this.vk.VkGetPhysicalDeviceFeatures(this.physicalDevice, supportedFeatures);
            enabledFeatures[textureCompressionEtc2FeatureIndex] = supportedFeatures[textureCompressionEtc2FeatureIndex];
            enabledFeatures[textureCompressionAstcLdrFeatureIndex] = supportedFeatures[textureCompressionAstcLdrFeatureIndex];
            enabledFeatures[textureCompressionBcFeatureIndex] = supportedFeatures[textureCompressionBcFeatureIndex];
            this.pvrtcFormatExtensionEnabled = HasExtension("VK_IMG_format_pvrtc");
            bool portabilitySubsetExtensionEnabled = HasExtension("VK_KHR_portability_subset");
            List<string> enabledExtensionNames = ["VK_KHR_swapchain"];
            VkPhysicalDeviceAstcHdrFeatures astcHdr = new() { SType = (VkStructureType)1000066000 };
            if (features2ExtensionEnabled && HasExtension("VK_EXT_texture_compression_astc_hdr"))
            {
                var query = (delegate* unmanaged<nint, VkPhysicalDeviceFeatures2*, void>)
                    vk.GetInstanceProcAddress(instance, "vkGetPhysicalDeviceFeatures2KHR");
                VkPhysicalDeviceFeatures2 features = new() { SType = (VkStructureType)1000059000, PNext = &astcHdr };
                query(physicalDevice, &features);
                astcHdrEnabled = astcHdr.TextureCompressionAstcHdr != 0;
                if (astcHdrEnabled) enabledExtensionNames.Add("VK_EXT_texture_compression_astc_hdr");
            }
            if (this.pvrtcFormatExtensionEnabled)
            {
                enabledExtensionNames.Add("VK_IMG_format_pvrtc");
            }

            if (portabilitySubsetExtensionEnabled)
            {
                enabledExtensionNames.Add("VK_KHR_portability_subset");
            }

            nint[] extensionPointers = new nint[enabledExtensionNames.Count];
            try
            {
                for (int i = 0; i < enabledExtensionNames.Count; i++)
                {
                    extensionPointers[i] = Marshal.StringToCoTaskMemUTF8(enabledExtensionNames[i]);
                }

                fixed (nint* extensionPointersPointer = extensionPointers)
                {
                    VkDeviceCreateInfo createInfo = new()
                    {
                        SType = VkStructureType.DeviceCreateInfo,
                        PNext = astcHdrEnabled ? &astcHdr : null,
                        QueueCreateInfoCount = 1,
                        PQueueCreateInfos = &queueCreateInfo,
                        EnabledExtensionCount = (uint)extensionPointers.Length,
                        PpEnabledExtensionNames = (byte**)extensionPointersPointer,
                        PEnabledFeatures = enabledFeatures
                    };
                    nint createdDevice = 0;
                    VulkanNative.Check(this.vk.VkCreateDevice(this.physicalDevice, &createInfo, null, &createdDevice), "vkCreateDevice");
                    this.device = createdDevice;
                }
            }
            finally
            {
                foreach (nint extensionPointer in extensionPointers)
                {
                    Marshal.FreeCoTaskMem(extensionPointer);
                }
            }

            this.vk.LoadDevice(this.device);
            nint createdQueue = 0;
            this.vk.VkGetDeviceQueue(this.device, this.queueFamilyIndex, 0, &createdQueue);
            this.queue = createdQueue;
            if (this.queue == 0)
            {
                throw new InvalidOperationException("vkGetDeviceQueue returned a null graphics queue.");
            }
        }

        private bool HasExtension(string extensionName, bool instanceExtension = false)
        {
            var enumerateInstance = vk.VkEnumerateInstanceExtensionProperties;
            string operation = instanceExtension ? "vkEnumerateInstanceExtensionProperties" : "vkEnumerateDeviceExtensionProperties";
            VkResult Enumerate(uint* count, VkExtensionProperties* properties) => instanceExtension
                ? enumerateInstance(null, count, properties)
                : vk.VkEnumerateDeviceExtensionProperties(physicalDevice, null, count, properties);
            uint extensionCount = 0;
            VulkanNative.Check(Enumerate(&extensionCount, null), operation);
            if (extensionCount == 0)
            {
                return false;
            }

            VkExtensionProperties[] properties = new VkExtensionProperties[extensionCount];
            fixed (VkExtensionProperties* propertiesPointer = properties)
            {
                VulkanNative.Check(Enumerate(&extensionCount, propertiesPointer), operation);
            }

            byte[] expectedName = Encoding.UTF8.GetBytes(extensionName);
            for (int i = 0; i < extensionCount; i++)
            {
                fixed (byte* actualName = properties[i].ExtensionName)
                {
                    if (expectedName.Length < 256 && actualName[expectedName.Length] == 0 && new ReadOnlySpan<byte>(actualName, expectedName.Length).SequenceEqual(expectedName))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void CreateCommandResources()
        {
            this.frameResources = new FrameResources[this.maxFramesInFlight];
            for (int i = 0; i < this.frameResources.Length; i++)
            {
                FrameResources frame = new();
                VkCommandPoolCreateInfo poolCreateInfo = new()
                {
                    SType = VkStructureType.CommandPoolCreateInfo,
                    Flags = VkCommandPoolCreateFlags.ResetCommandBuffer,
                    QueueFamilyIndex = this.queueFamilyIndex
                };
                ulong createdCommandPool = 0;
                VulkanNative.Check(this.vk.VkCreateCommandPool(this.device, &poolCreateInfo, null, &createdCommandPool), "vkCreateCommandPool");
                frame.CommandPool = createdCommandPool;
                VkCommandBufferAllocateInfo allocateInfo = new()
                {
                    SType = VkStructureType.CommandBufferAllocateInfo,
                    CommandPool = frame.CommandPool,
                    Level = VkCommandBufferLevel.Primary,
                    CommandBufferCount = 1
                };
                nint allocatedCommandBuffer = 0;
                VulkanNative.Check(this.vk.VkAllocateCommandBuffers(this.device, &allocateInfo, &allocatedCommandBuffer), "vkAllocateCommandBuffers");
                frame.CommandBuffer = allocatedCommandBuffer;
                this.frameResources[i] = frame;
            }

            SelectFrameResources(0);
        }

        private void CreateSynchronizationResources()
        {
            for (int i = 0; i < this.frameResources.Length; i++)
            {
                FrameResources frame = this.frameResources[i];
                VkFenceCreateInfo fenceCreateInfo = new()
                {
                    SType = VkStructureType.FenceCreateInfo,
                    Flags = VkFenceCreateFlags.Signaled
                };
                ulong createdFence = 0;
                VulkanNative.Check(this.vk.VkCreateFence(this.device, &fenceCreateInfo, null, &createdFence), "vkCreateFence");
                frame.Fence = createdFence;
                VkSemaphoreCreateInfo semaphoreCreateInfo = new()
                {
                    SType = VkStructureType.SemaphoreCreateInfo
                };
                ulong createdImageAvailableSemaphore = 0;
                VulkanNative.Check(this.vk.VkCreateSemaphore(this.device, &semaphoreCreateInfo, null, &createdImageAvailableSemaphore), "vkCreateSemaphore(imageAvailable)");
                frame.ImageAvailableSemaphore = createdImageAvailableSemaphore;
                ulong createdRenderFinishedSemaphore = 0;
                VulkanNative.Check(this.vk.VkCreateSemaphore(this.device, &semaphoreCreateInfo, null, &createdRenderFinishedSemaphore), "vkCreateSemaphore(renderFinished)");
                frame.RenderFinishedSemaphore = createdRenderFinishedSemaphore;
            }

            SelectFrameResources(0);
        }

        private void SelectFrameResources(int frameIndex)
        {
            this.currentFrameIndex = frameIndex;
            FrameResources frame = this.frameResources[frameIndex];
            this.commandPool = frame.CommandPool;
            this.commandBuffer = frame.CommandBuffer;
            this.frameFence = frame.Fence;
            this.imageAvailableSemaphore = frame.ImageAvailableSemaphore;
            this.renderFinishedSemaphore = frame.RenderFinishedSemaphore;
        }

        private void CreateDescriptorResources()
        {
            VkSamplerCreateInfo samplerCreateInfo = new()
            {
                SType = VkStructureType.SamplerCreateInfo,
                MagFilter = VkFilter.Linear,
                MinFilter = VkFilter.Linear,
                MipmapMode = VkSamplerMipmapMode.Linear,
                AddressModeU = VkSamplerAddressMode.ClampToEdge,
                AddressModeV = VkSamplerAddressMode.ClampToEdge,
                AddressModeW = VkSamplerAddressMode.ClampToEdge,
                MaxLod = 16f,
                BorderColor = VkBorderColor.FloatTransparentBlack
            };
            ulong createdSampler = 0;
            VulkanNative.Check(this.vk.VkCreateSampler(this.device, &samplerCreateInfo, null, &createdSampler), "vkCreateSampler");
            this.sampler = createdSampler;
            VkDescriptorSetLayoutBinding* bindings = stackalloc VkDescriptorSetLayoutBinding[2];
            bindings[0] = new VkDescriptorSetLayoutBinding
            {
                Binding = 0,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = 1,
                StageFlags = VkShaderStageFlags.Fragment
            };
            bindings[1] = new VkDescriptorSetLayoutBinding
            {
                Binding = 1,
                DescriptorType = VkDescriptorType.UniformBufferDynamic,
                DescriptorCount = 1,
                StageFlags = VkShaderStageFlags.AllGraphics
            };
            VkDescriptorSetLayoutCreateInfo layoutCreateInfo = new()
            {
                SType = VkStructureType.DescriptorSetLayoutCreateInfo,
                BindingCount = 2,
                PBindings = bindings
            };
            ulong createdDescriptorSetLayout = 0;
            VulkanNative.Check(this.vk.VkCreateDescriptorSetLayout(this.device, &layoutCreateInfo, null, &createdDescriptorSetLayout), "vkCreateDescriptorSetLayout");
            this.descriptorSetLayout = createdDescriptorSetLayout;
            VkDescriptorPoolSize* poolSizes = stackalloc VkDescriptorPoolSize[2];
            poolSizes[0] = new VkDescriptorPoolSize
            {
                Type = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = DescriptorCapacity * 2
            };
            poolSizes[1] = new VkDescriptorPoolSize
            {
                Type = VkDescriptorType.UniformBufferDynamic,
                DescriptorCount = DescriptorCapacity * 2 + (uint)maxFramesInFlight
            };
            VkDescriptorPoolCreateInfo poolCreateInfo = new()
            {
                SType = VkStructureType.DescriptorPoolCreateInfo,
                Flags = VkDescriptorPoolCreateFlags.FreeDescriptorSet,
                MaxSets = DescriptorCapacity * 2 + (uint)maxFramesInFlight,
                PoolSizeCount = 2,
                PPoolSizes = poolSizes
            };
            ulong createdDescriptorPool = 0;
            VulkanNative.Check(this.vk.VkCreateDescriptorPool(this.device, &poolCreateInfo, null, &createdDescriptorPool), "vkCreateDescriptorPool");
            this.descriptorPool = createdDescriptorPool;
            ulong nativeSetLayout = this.descriptorSetLayout;
            VkPushConstantRange pushConstantRange = new()
            {
                StageFlags = VkShaderStageFlags.AllGraphics,
                Size = (uint)sizeof(BatchPushConstants)
            };
            VkPipelineLayoutCreateInfo pipelineLayoutCreateInfo = new()
            {
                SType = VkStructureType.PipelineLayoutCreateInfo,
                SetLayoutCount = 1,
                PSetLayouts = &nativeSetLayout,
                PushConstantRangeCount = 1,
                PPushConstantRanges = &pushConstantRange
            };
            ulong createdPipelineLayout = 0;
            VulkanNative.Check(this.vk.VkCreatePipelineLayout(this.device, &pipelineLayoutCreateInfo, null, &createdPipelineLayout), "vkCreatePipelineLayout");
            this.pipelineLayout = createdPipelineLayout;
        }

        private void CreateSwapchain()
        {
            if (this.surface == 0 || BackBufferWidth <= 0 || BackBufferHeight <= 0)
            {
                this.swapchainDirty = true;
                return;
            }

            if (this.device == 0)
            {
                return;
            }

            // An unexpected OUT_OF_DATE on acquire can follow unsubmitted offscreen draws.
            // Their framebuffers and descriptors must outlive those recorded commands.
            if (this.commandBufferOpen) SubmitAndWait();
            VulkanNative.Check(this.vk.VkDeviceWaitIdle(this.device), "vkDeviceWaitIdle(swapchain)");
            ReleaseCompletedFrameResources();
            DestroySwapchainResources();
            VkSurfaceCapabilitiesKhr capabilities;
            VulkanNative.Check(this.vk.VkGetPhysicalDeviceSurfaceCapabilitiesKHR(this.physicalDevice, this.surface, &capabilities), "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
            VkSurfaceFormatKhr surfaceFormat = ChooseSurfaceFormat();
            VkPresentModeKhr presentMode = ChoosePresentMode();
            this.swapchainPresentMode = presentMode;
            VkExtent2D extent = ChooseSwapchainExtent(capabilities);
            uint imageCount = capabilities.MinImageCount + 1;
            if (capabilities.MaxImageCount > 0)
            {
                imageCount = Math.Min(imageCount, capabilities.MaxImageCount);
            }

            VkCompositeAlphaFlagsKhr compositeAlpha = ChooseCompositeAlpha(capabilities.SupportedCompositeAlpha);
            VkSwapchainCreateInfoKhr createInfo = new()
            {
                SType = VkStructureType.SwapchainCreateInfoKhr,
                Surface = this.surface,
                MinImageCount = imageCount,
                ImageFormat = surfaceFormat.Format,
                ImageColorSpace = surfaceFormat.ColorSpace,
                ImageExtent = extent,
                ImageArrayLayers = 1,
                ImageUsage = VkImageUsageFlags.ColorAttachment | VkImageUsageFlags.TransferDst,
                ImageSharingMode = VkSharingMode.Exclusive,
                PreTransform = capabilities.CurrentTransform,
                CompositeAlpha = compositeAlpha,
                PresentMode = presentMode,
                Clipped = 1
            };
            ulong createdSwapchain = 0;
            VulkanNative.Check(this.vk.VkCreateSwapchainKHR(this.device, &createInfo, null, &createdSwapchain), "vkCreateSwapchainKHR");
            this.swapchain = createdSwapchain;
            uint actualImageCount = 0;
            VulkanNative.Check(this.vk.VkGetSwapchainImagesKHR(this.device, this.swapchain, &actualImageCount, null), "vkGetSwapchainImagesKHR(count)");
            this.swapchainImages = new ulong[actualImageCount];
            fixed (ulong* imagePointer = this.swapchainImages)
            {
                VulkanNative.Check(this.vk.VkGetSwapchainImagesKHR(this.device, this.swapchain, &actualImageCount, imagePointer), "vkGetSwapchainImagesKHR");
            }

            this.swapchainFormat = surfaceFormat.Format;
            this.swapchainTransform = capabilities.CurrentTransform;
            this.swapchainExtent = extent;
            this.screenRenderPass = CreateRenderPass(this.swapchainFormat, VkAttachmentLoadOp.Load, VkImageLayout.PresentSrcKhr, VkImageLayout.PresentSrcKhr);
            this.screenClearRenderPass = CreateRenderPass(this.swapchainFormat, VkAttachmentLoadOp.Clear, VkImageLayout.Undefined, VkImageLayout.PresentSrcKhr);
            this.screenDiscardRenderPass = CreateRenderPass(this.swapchainFormat, VkAttachmentLoadOp.DontCare, VkImageLayout.Undefined, VkImageLayout.PresentSrcKhr);
            this.screenPipelines = CreatePipelines(this.screenRenderPass);
            this.swapchainImageViews = new ulong[actualImageCount];
            this.swapchainFramebuffers = new ulong[actualImageCount];
            this.swapchainImageLayouts = new VkImageLayout[actualImageCount];
            for (int i = 0; i < actualImageCount; i++)
            {
                this.swapchainImageViews[i] = CreateImageView(this.swapchainImages[i], this.swapchainFormat);
                this.swapchainFramebuffers[i] = CreateFramebuffer(this.screenRenderPass, this.swapchainImageViews[i], (int)extent.Width, (int)extent.Height);
            }

            this.swapchainDirty = false;
        }

        private VkSurfaceFormatKhr ChooseSurfaceFormat()
        {
            uint count = 0;
            VulkanNative.Check(this.vk.VkGetPhysicalDeviceSurfaceFormatsKHR(this.physicalDevice, this.surface, &count, null), "vkGetPhysicalDeviceSurfaceFormatsKHR(count)");
            if (count == 0)
            {
                throw new NotSupportedException("The Vulkan surface reports no supported formats.");
            }

            VkSurfaceFormatKhr[] formats = new VkSurfaceFormatKhr[count];
            fixed (VkSurfaceFormatKhr* formatsPointer = formats)
            {
                VulkanNative.Check(this.vk.VkGetPhysicalDeviceSurfaceFormatsKHR(this.physicalDevice, this.surface, &count, formatsPointer), "vkGetPhysicalDeviceSurfaceFormatsKHR");
            }

            VkFormat preferredFormat = this.preferRgbaSwapchainFormat ? VkFormat.R8G8B8A8Unorm : VkFormat.B8G8R8A8Unorm;
            VkFormat fallbackFormat = this.preferRgbaSwapchainFormat ? VkFormat.B8G8R8A8Unorm : VkFormat.R8G8B8A8Unorm;
            foreach (VkSurfaceFormatKhr format in formats)
            {
                if (format.ColorSpace == VkColorSpaceKhr.SrgbNonlinear && format.Format == preferredFormat)
                {
                    return format;
                }
            }

            foreach (VkSurfaceFormatKhr format in formats)
            {
                if (format.ColorSpace == VkColorSpaceKhr.SrgbNonlinear && format.Format == fallbackFormat)
                {
                    return format;
                }
            }

            return formats[0];
        }

        private VkExtent2D ChooseSwapchainExtent(VkSurfaceCapabilitiesKhr capabilities)
        {
            uint width = capabilities.CurrentExtent.Width != uint.MaxValue ? capabilities.CurrentExtent.Width : (uint)Math.Max(1, BackBufferWidth);
            uint height = capabilities.CurrentExtent.Height != uint.MaxValue ? capabilities.CurrentExtent.Height : (uint)Math.Max(1, BackBufferHeight);
            // A pre-rotated surface renders into the display panel's identity orientation.
            // A 90/270 degree transform therefore requires the swapchain dimensions to
            // be the inverse of the logical window dimensions.
            if (this.platformSurface.RequiresSurfaceTransformCompensation && IsQuarterTurnSurfaceTransform(capabilities.CurrentTransform))
            {
                (width, height) = (height, width);
            }

            return new VkExtent2D(Math.Clamp(width, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width), Math.Clamp(height, capabilities.MinImageExtent.Height, capabilities.MaxImageExtent.Height));
        }

        private VkPresentModeKhr ChoosePresentMode()
        {
            if (!this.host.VerticalSync)
            {
                uint count = 0;
                VulkanNative.Check(this.vk.VkGetPhysicalDeviceSurfacePresentModesKHR(this.physicalDevice, this.surface, &count, null), "vkGetPhysicalDeviceSurfacePresentModesKHR(count)");
                VkPresentModeKhr[] modes = new VkPresentModeKhr[count];
                fixed (VkPresentModeKhr* pointer = modes)
                {
                    VulkanNative.Check(this.vk.VkGetPhysicalDeviceSurfacePresentModesKHR(this.physicalDevice, this.surface, &count, pointer), "vkGetPhysicalDeviceSurfacePresentModesKHR");
                }

                if (modes.Contains(VkPresentModeKhr.Immediate))
                {
                    return VkPresentModeKhr.Immediate;
                }

                if (modes.Contains(VkPresentModeKhr.Mailbox))
                {
                    return VkPresentModeKhr.Mailbox;
                }
            }

            return VkPresentModeKhr.Fifo;
        }

        private static VkCompositeAlphaFlagsKhr ChooseCompositeAlpha(VkCompositeAlphaFlagsKhr supported)
        {
            VkCompositeAlphaFlagsKhr[] preferences =
            {
                VkCompositeAlphaFlagsKhr.Opaque,
                VkCompositeAlphaFlagsKhr.PreMultiplied,
                VkCompositeAlphaFlagsKhr.PostMultiplied,
                VkCompositeAlphaFlagsKhr.Inherit
            };
            foreach (VkCompositeAlphaFlagsKhr preference in preferences)
            {
                if ((supported & preference) != 0)
                {
                    return preference;
                }
            }

            return VkCompositeAlphaFlagsKhr.Opaque;
        }

        private ulong GetTargetPass(int colors)
        {
            if (colors == 1) return targetRenderPass;
            if (multiTargetPasses[colors] == 0)
                multiTargetPasses[colors] = CreateRenderPass(VkFormat.R8G8B8A8Unorm, VkAttachmentLoadOp.Load, VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ColorAttachmentOptimal, colors: colors);
            return multiTargetPasses[colors];
        }

        private ulong CreateRenderPass(VkFormat format, VkAttachmentLoadOp loadOp, VkImageLayout initialLayout, VkImageLayout finalLayout, VkFormat depthFormat = VkFormat.Undefined, int colors = 1, VkSampleCountFlags samples = VkSampleCountFlags.Count1)
        {
            bool resolve = samples != VkSampleCountFlags.Count1;
            VkAttachmentDescription* attachments = stackalloc VkAttachmentDescription[colors + (resolve ? 2 : 1)];
            attachments[0] = new()
            {
                Format = format,
                Samples = samples,
                LoadOp = loadOp,
                StoreOp = VkAttachmentStoreOp.Store,
                StencilLoadOp = VkAttachmentLoadOp.DontCare,
                StencilStoreOp = VkAttachmentStoreOp.DontCare,
                InitialLayout = initialLayout,
                FinalLayout = finalLayout
            };
            VkAttachmentReference* colorAttachments = stackalloc VkAttachmentReference[colors];
            for (int i = 0; i < colors; i++)
            {
                attachments[i] = attachments[0];
                colorAttachments[i] = new() { Attachment = (uint)i, Layout = VkImageLayout.ColorAttachmentOptimal };
            }
            VkSubpassDescription subpass = new()
            {
                PipelineBindPoint = VkPipelineBindPoint.Graphics,
                ColorAttachmentCount = (uint)colors,
                PColorAttachments = colorAttachments
            };
            VkSubpassDependency dependency = new()
            {
                SrcSubpass = VulkanNative.SubpassExternal,
                DstSubpass = 0,
                SrcStageMask = VkPipelineStageFlags.ColorAttachmentOutput,
                DstStageMask = VkPipelineStageFlags.ColorAttachmentOutput,
                SrcAccessMask = VkAccessFlags.ColorAttachmentWrite,
                DstAccessMask = VkAccessFlags.ColorAttachmentRead | VkAccessFlags.ColorAttachmentWrite
            };
            bool depth = depthFormat != VkFormat.Undefined;
            VkAttachmentReference depthAttachment = new() { Attachment = 1, Layout = VkImageLayout.DepthStencilAttachmentOptimal };
            if (depth)
            {
                attachments[1] = attachments[0];
                attachments[1].Format = depthFormat;
                attachments[1].LoadOp = VkAttachmentLoadOp.Load;
                attachments[1].InitialLayout = attachments[1].FinalLayout = VkImageLayout.DepthStencilAttachmentOptimal;
                subpass.PDepthStencilAttachment = &depthAttachment;
                const VkPipelineStageFlags tests = VkPipelineStageFlags.EarlyFragmentTests | VkPipelineStageFlags.LateFragmentTests;
                dependency.SrcStageMask |= tests;
                dependency.DstStageMask |= tests;
                dependency.SrcAccessMask |= VkAccessFlags.DepthStencilAttachmentWrite;
                dependency.DstAccessMask |= VkAccessFlags.DepthStencilAttachmentRead | VkAccessFlags.DepthStencilAttachmentWrite;
            }
            VkAttachmentReference resolveAttachment = new() { Attachment = 2, Layout = VkImageLayout.ColorAttachmentOptimal };
            if (resolve)
            {
                attachments[2] = attachments[0];
                attachments[2].Samples = VkSampleCountFlags.Count1;
                attachments[2].LoadOp = VkAttachmentLoadOp.DontCare;
                subpass.PResolveAttachments = &resolveAttachment;
            }
            VkRenderPassCreateInfo createInfo = new()
            {
                SType = VkStructureType.RenderPassCreateInfo,
                AttachmentCount = resolve ? 3u : depth ? 2u : (uint)colors,
                PAttachments = attachments,
                SubpassCount = 1,
                PSubpasses = &subpass,
                DependencyCount = 1,
                PDependencies = &dependency
            };
            ulong renderPass = 0;
            VulkanNative.Check(this.vk.VkCreateRenderPass(this.device, &createInfo, null, &renderPass), "vkCreateRenderPass");
            return renderPass;
        }

        private PipelineSet CreatePipelines(ulong renderPass, VkSampleCountFlags samples = VkSampleCountFlags.Count1)
        {
            byte[] batchVertexCode = ReadShaderResource("Batch.vert.spv");
            byte[] batchFragmentCode = ReadShaderResource("Batch.frag.spv");
            ulong batchVertexShader = CreateShaderModule(batchVertexCode);
            ulong batchFragmentShader = 0;
            PipelineSet pipelines = default;
            try
            {
                batchFragmentShader = CreateShaderModule(batchFragmentCode);
                pipelines.Triangles = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.TriangleList, DrawMode.Normal, samples: samples);
                pipelines.Lines = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.LineList, DrawMode.Normal, samples: samples);
                pipelines.MultiplyTriangles = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.TriangleList, DrawMode.Multiply, samples: samples);
                pipelines.MultiplyLines = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.LineList, DrawMode.Multiply, samples: samples);
                pipelines.ScreenTriangles = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.TriangleList, DrawMode.Screen, samples: samples);
                pipelines.ScreenLines = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.LineList, DrawMode.Screen, samples: samples);
                pipelines.SourceAlphaDestinationAlphaTriangles = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.TriangleList, DrawMode.SourceAlphaDestinationAlpha, samples: samples);
                pipelines.SourceAlphaDestinationAlphaLines = CreateGraphicsPipeline(renderPass, batchVertexShader, batchFragmentShader, VkPrimitiveTopology.LineList, DrawMode.SourceAlphaDestinationAlpha, samples: samples);
                return pipelines;
            }
            catch
            {
                DestroyPipelines(ref pipelines);
                throw;
            }
            finally
            {
                this.vk.VkDestroyShaderModule(this.device, batchVertexShader, null);
                this.vk.VkDestroyShaderModule(this.device, batchFragmentShader, null);
            }
        }

        private ulong GetRenderEffectPipeline(RenderEffectPass pass, DrawMode drawMode, bool screen, bool lines)
        {
            bool multisample = !screen && IsMultisampleTarget;
            var pipelines = screen ? this.screenRenderEffectPipelines
                : multisample ? this.multisampleEffectPipelines : this.targetRenderEffectPipelines;
            DrawMode blendMode = drawMode == DrawMode.Additive ? DrawMode.Normal : drawMode;
            int colors = screen ? 1 : currentContext.TargetCount;
            var key = (pass, blendMode, colors);
            if (!pipelines.TryGetValue(key, out RenderEffectPipelineSet pipelineSet))
            {
                ulong renderPass = screen ? this.screenRenderPass : multisample ? this.multisampleRenderPass : GetTargetPass(colors);
                pipelineSet = CreateRenderEffectPipelines(pass, renderPass, blendMode, colors,
                    multisample ? VkSampleCountFlags.Count4 : VkSampleCountFlags.Count1);
                pipelines.Add(key, pipelineSet);
            }

            return lines ? pipelineSet.Lines : pipelineSet.Triangles;
        }

        private RenderEffectPipelineSet CreateRenderEffectPipelines(RenderEffectPass pass, ulong renderPass, DrawMode blendMode, int colors, VkSampleCountFlags samples)
        {
            WindFxShader vertexDefinition = pass.VertexShader;
            WindFxShader pixelDefinition = pass.PixelShader;
            if (!IsVulkanRenderEffectShader(vertexDefinition, WindFxShaderStage.Vertex) || !IsVulkanRenderEffectShader(pixelDefinition, WindFxShaderStage.Fragment))
            {
                return default;
            }

            ulong vertexShader = 0;
            ulong pixelShader = 0;
            ulong triangles = 0;
            ulong lines = 0;
            try
            {
                vertexShader = CreateShaderModule(vertexDefinition.Data.ToArray());
                pixelShader = CreateShaderModule(pixelDefinition.Data.ToArray());
                triangles = CreateGraphicsPipeline(renderPass, vertexShader, pixelShader, VkPrimitiveTopology.TriangleList, blendMode, colors: colors, effectLayout: EffectLayout(pass)?.Pipeline ?? 0, samples: samples);
                lines = CreateGraphicsPipeline(renderPass, vertexShader, pixelShader, VkPrimitiveTopology.LineList, blendMode, colors: colors, effectLayout: EffectLayout(pass)?.Pipeline ?? 0, samples: samples);
                return new RenderEffectPipelineSet(triangles, lines);
            }
            catch (Exception exception)
            {
                if (lines != 0)
                {
                    this.vk.VkDestroyPipeline(this.device, lines, null);
                }

                if (triangles != 0)
                {
                    this.vk.VkDestroyPipeline(this.device, triangles, null);
                }

                Debug.Log(DebugType.Warn, $"[Vulkan] Failed to create render-effect pipeline for pass '{pass.Definition.Name}': {exception.Message}");
                return default;
            }
            finally
            {
                if (pixelShader != 0)
                {
                    this.vk.VkDestroyShaderModule(this.device, pixelShader, null);
                }

                if (vertexShader != 0)
                {
                    this.vk.VkDestroyShaderModule(this.device, vertexShader, null);
                }
            }
        }

        private static bool IsVulkanRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return shader != null && shader.Stage == stage && shader.CodeKind == WindFxShaderCodeKind.Binary && string.Equals(shader.Backend, "vulkan", StringComparison.OrdinalIgnoreCase) && string.Equals(shader.Format, "spirv", StringComparison.OrdinalIgnoreCase);
        }

        private ulong CreateGraphicsPipeline(ulong renderPass, ulong vertexShader, ulong fragmentShader, VkPrimitiveTopology topology, DrawMode drawMode = DrawMode.Normal, bool mesh = false, bool skinned = false, int colors = 1, ulong effectLayout = 0, bool blendedMesh = false, VkSampleCountFlags samples = VkSampleCountFlags.Count1)
        {
            byte[] entryPoint = "main\0"u8.ToArray();
            fixed (byte* entryPointPointer = entryPoint)
            {
                VkPipelineShaderStageCreateInfo* stages = stackalloc VkPipelineShaderStageCreateInfo[2];
                stages[0] = new VkPipelineShaderStageCreateInfo
                {
                    SType = VkStructureType.PipelineShaderStageCreateInfo,
                    Stage = VkShaderStageFlags.Vertex,
                    Module = vertexShader,
                    PName = entryPointPointer
                };
                stages[1] = new VkPipelineShaderStageCreateInfo
                {
                    SType = VkStructureType.PipelineShaderStageCreateInfo,
                    Stage = VkShaderStageFlags.Fragment,
                    Module = fragmentShader,
                    PName = entryPointPointer
                };
                VkVertexInputBindingDescription* bindings = stackalloc VkVertexInputBindingDescription[2];
                bindings[0] = new()
                {
                    Binding = 0,
                    Stride = mesh ? (uint)sizeof(MeshVertex3D) : (uint)sizeof(VulkanVertex),
                    InputRate = 0
                };
                VkVertexInputAttributeDescription* attributes = stackalloc VkVertexInputAttributeDescription[5];
                attributes[0] = new VkVertexInputAttributeDescription
                {
                    Location = 0,
                    Binding = 0,
                    Format = mesh ? VkFormat.R32G32B32Sfloat : VkFormat.R32G32Sfloat,
                    Offset = 0
                };
                attributes[1] = new VkVertexInputAttributeDescription
                {
                    Location = 1,
                    Binding = 0,
                    Format = VkFormat.R32G32Sfloat,
                    Offset = mesh ? 24u : 8u
                };
                attributes[2] = new VkVertexInputAttributeDescription
                {
                    Location = 2,
                    Binding = 0,
                    Format = mesh ? VkFormat.R32G32B32A32Sfloat : VkFormat.R8G8B8A8Unorm,
                    Offset = mesh ? 32u : 16u
                };
                if (mesh && !skinned) attributes[3] = new() { Location = 5, Format = VkFormat.R32G32B32Sfloat, Offset = 12 };
                if (skinned)
                {
                    bindings[1] = new() { Binding = 1, Stride = (uint)sizeof(MeshSkinWeights) };
                    attributes[3] = new() { Location = 3, Binding = 1, Format = VkFormat.R16G16B16A16Uint };
                    attributes[4] = new() { Location = 4, Binding = 1, Format = VkFormat.R32G32B32A32Sfloat, Offset = 8 };
                }
                VkPipelineVertexInputStateCreateInfo vertexInput = new()
                {
                    SType = VkStructureType.PipelineVertexInputStateCreateInfo,
                    VertexBindingDescriptionCount = skinned ? 2u : 1u,
                    PVertexBindingDescriptions = bindings,
                    VertexAttributeDescriptionCount = skinned ? 5u : mesh ? 4u : 3u,
                    PVertexAttributeDescriptions = attributes
                };
                VkPipelineInputAssemblyStateCreateInfo inputAssembly = new()
                {
                    SType = VkStructureType.PipelineInputAssemblyStateCreateInfo,
                    Topology = topology
                };
                VkPipelineViewportStateCreateInfo viewportState = new()
                {
                    SType = VkStructureType.PipelineViewportStateCreateInfo,
                    ViewportCount = 1,
                    ScissorCount = 1
                };
                VkPipelineRasterizationStateCreateInfo rasterization = new()
                {
                    SType = VkStructureType.PipelineRasterizationStateCreateInfo,
                    PolygonMode = VkPolygonMode.Fill,
                    CullMode = VkCullModeFlags.None,
                    FrontFace = VkFrontFace.CounterClockwise,
                    LineWidth = 1f
                };
                VkPipelineMultisampleStateCreateInfo multisample = new()
                {
                    SType = VkStructureType.PipelineMultisampleStateCreateInfo,
                    RasterizationSamples = samples
                };
                VkPipelineColorBlendAttachmentState blendAttachment = new()
                {
                    BlendEnable = mesh && !blendedMesh ? 0u : 1u,
                    SrcColorBlendFactor = drawMode == DrawMode.Multiply ? VkBlendFactor.DstColor : VkBlendFactor.One,
                    DstColorBlendFactor = drawMode switch
                    {
                        DrawMode.Screen => VkBlendFactor.OneMinusSrcColor,
                        DrawMode.SourceAlphaDestinationAlpha => VkBlendFactor.DstAlpha,
                        _ => VkBlendFactor.OneMinusSrcAlpha
                    },
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = drawMode == DrawMode.SourceAlphaDestinationAlpha ? VkBlendFactor.SrcAlpha : VkBlendFactor.One,
                    DstAlphaBlendFactor = drawMode == DrawMode.SourceAlphaDestinationAlpha ? VkBlendFactor.DstAlpha : VkBlendFactor.OneMinusSrcAlpha,
                    AlphaBlendOp = VkBlendOp.Add,
                    ColorWriteMask = VkColorComponentFlags.All
                };
                VkPipelineColorBlendAttachmentState* blends = stackalloc VkPipelineColorBlendAttachmentState[colors];
                for (int i = 0; i < colors; i++) blends[i] = blendAttachment;
                VkPipelineColorBlendStateCreateInfo colorBlend = new()
                {
                    SType = VkStructureType.PipelineColorBlendStateCreateInfo,
                    AttachmentCount = (uint)colors,
                    PAttachments = blends
                };
                VkDynamicState* dynamicStates = stackalloc VkDynamicState[2];
                dynamicStates[0] = VkDynamicState.Viewport;
                dynamicStates[1] = VkDynamicState.Scissor;
                VkPipelineDynamicStateCreateInfo dynamicState = new()
                {
                    SType = VkStructureType.PipelineDynamicStateCreateInfo,
                    DynamicStateCount = 2,
                    PDynamicStates = dynamicStates
                };
                VkPipelineDepthStencilStateCreateInfo depthState = new()
                {
                    SType = VkStructureType.PipelineDepthStencilStateCreateInfo,
                    DepthTestEnable = mesh ? 1u : 0u,
                    DepthWriteEnable = mesh && !blendedMesh ? 1u : 0u,
                    DepthCompareOp = VkCompareOp.Less
                };
                VkGraphicsPipelineCreateInfo createInfo = new()
                {
                    SType = VkStructureType.GraphicsPipelineCreateInfo,
                    StageCount = 2,
                    PStages = stages,
                    PVertexInputState = &vertexInput,
                    PInputAssemblyState = &inputAssembly,
                    PViewportState = &viewportState,
                    PRasterizationState = &rasterization,
                    PMultisampleState = &multisample,
                    PDepthStencilState = mesh || samples != VkSampleCountFlags.Count1 ? &depthState : null,
                    PColorBlendState = &colorBlend,
                    PDynamicState = &dynamicState,
                    Layout = effectLayout != 0 ? effectLayout : skinned ? skinPipelineLayout : mesh ? meshPipelineLayout : pipelineLayout,
                    RenderPass = renderPass
                };
                ulong pipeline = 0;
                VulkanNative.Check(this.vk.VkCreateGraphicsPipelines(this.device, 0, 1, &createInfo, null, &pipeline), "vkCreateGraphicsPipelines");
                return pipeline;
            }
        }

        private ulong CreateShaderModule(byte[] code)
        {
            if (code.Length == 0 || (code.Length & 3) != 0)
            {
                throw new InvalidDataException("Vulkan shader bytecode must be non-empty SPIR-V aligned to four bytes.");
            }

            fixed (byte* codePointer = code)
            {
                VkShaderModuleCreateInfo createInfo = new()
                {
                    SType = VkStructureType.ShaderModuleCreateInfo,
                    CodeSize = (nuint)code.Length,
                    PCode = (uint*)codePointer
                };
                ulong shaderModule = 0;
                VulkanNative.Check(this.vk.VkCreateShaderModule(this.device, &createInfo, null, &shaderModule), "vkCreateShaderModule");
                return shaderModule;
            }
        }

        private static byte[] ReadShaderResource(string suffix)
        {
            Assembly assembly = typeof(VulkanGraphicsDriver).Assembly;
            string resourceName = null;
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if ((name == suffix || name.EndsWith("." + suffix, StringComparison.Ordinal)))
                {
                    resourceName = name;
                    break;
                }
            }

            if (resourceName == null)
            {
                throw new InvalidOperationException($"Embedded Vulkan shader '{suffix}' was not found.");
            }

            using Stream stream = assembly.GetManifestResourceStream(resourceName);
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        private VulkanTexture CreateTexture(int width, int height, VulkanUploadFormat uploadFormat, bool renderTarget, int mipCount = 1, bool storage = false)
        {
            ValidateTextureFormat(uploadFormat.Format, renderTarget);
            VkImageCreateInfo imageCreateInfo = new()
            {
                SType = VkStructureType.ImageCreateInfo,
                ImageType = VkImageType.Image2D,
                Format = uploadFormat.Format,
                Extent = new VkExtent3D((uint)width, (uint)height, 1),
                MipLevels = (uint)mipCount,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags.Count1,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.TransferSrc | VkImageUsageFlags.TransferDst | VkImageUsageFlags.Sampled |
                    (renderTarget ? VkImageUsageFlags.ColorAttachment : 0) | (storage ? VkImageUsageFlags.Storage : 0),
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined
            };
            ulong image = 0;
            VulkanNative.Check(this.vk.VkCreateImage(this.device, &imageCreateInfo, null, &image), "vkCreateImage");
            ulong memory = 0;
            ulong imageView = 0;
            ulong framebuffer = 0;
            ulong descriptorSet = 0;
            try
            {
                VkMemoryRequirements requirements;
                this.vk.VkGetImageMemoryRequirements(this.device, image, &requirements);
                VkMemoryAllocateInfo allocateInfo = new()
                {
                    SType = VkStructureType.MemoryAllocateInfo,
                    AllocationSize = requirements.Size,
                    MemoryTypeIndex = FindMemoryType(requirements.MemoryTypeBits, VkMemoryPropertyFlags.DeviceLocal)
                };
                VulkanNative.Check(this.vk.VkAllocateMemory(this.device, &allocateInfo, null, &memory), "vkAllocateMemory(image)");
                VulkanNative.Check(this.vk.VkBindImageMemory(this.device, image, memory, 0), "vkBindImageMemory");
                imageView = CreateImageView(image, uploadFormat.Format, mipCount, uploadFormat.Name is "pvrtc1-2-rgb" or "pvrtc1-4-rgb");
                if (renderTarget)
                {
                    framebuffer = CreateFramebuffer(this.targetRenderPass, imageView, width, height);
                }

                descriptorSet = AllocateTextureDescriptor(imageView);
                VulkanTexture texture = new(this, image, memory, imageView, framebuffer, descriptorSet, width, height, renderTarget, uploadFormat)
                    { MipCount = mipCount, IsStorage = storage };
                this.ownedTextures.Add(texture);
                return texture;
            }
            catch
            {
                if (descriptorSet != 0 && this.descriptorPool != 0)
                {
                    this.vk.VkFreeDescriptorSets(this.device, this.descriptorPool, 1, &descriptorSet);
                }

                if (framebuffer != 0)
                {
                    this.vk.VkDestroyFramebuffer(this.device, framebuffer, null);
                }

                if (imageView != 0)
                {
                    this.vk.VkDestroyImageView(this.device, imageView, null);
                }

                if (image != 0)
                {
                    this.vk.VkDestroyImage(this.device, image, null);
                }

                if (memory != 0)
                {
                    this.vk.VkFreeMemory(this.device, memory, null);
                }

                throw;
            }
        }

        private void ValidateTextureFormat(VkFormat format, bool renderTarget)
        {
            VkFormatProperties properties;
            this.vk.VkGetPhysicalDeviceFormatProperties(this.physicalDevice, format, &properties);
            VkFormatFeatureFlags required = VkFormatFeatureFlags.SampledImage | (renderTarget ? VkFormatFeatureFlags.ColorAttachment : 0);
            if ((properties.OptimalTilingFeatures & required) != required)
            {
                throw new NotSupportedException($"The selected Vulkan device does not support format {format} with required features {required}.");
            }
        }

        private ulong CreateImageView(ulong image, VkFormat format, int mipCount = 1, bool opaque = false, VkImageAspectFlags aspect = VkImageAspectFlags.Color)
        {
            VkImageViewCreateInfo createInfo = new()
            {
                SType = VkStructureType.ImageViewCreateInfo,
                Image = image,
                ViewType = VkImageViewType.Image2D,
                Components = new() { A = opaque ? 2u : 0u }, // VK_COMPONENT_SWIZZLE_ONE or IDENTITY
                Format = format,
                SubresourceRange = VkImageSubresourceRange.Color with { LevelCount = (uint)mipCount, AspectMask = aspect }
            };
            ulong imageView = 0;
            VulkanNative.Check(this.vk.VkCreateImageView(this.device, &createInfo, null, &imageView), "vkCreateImageView");
            return imageView;
        }

        private ulong CreateFramebuffer(ulong renderPass, ulong imageView, int width, int height, ulong depthView = 0)
        {
            ulong* attachments = stackalloc ulong[2] { imageView, depthView };
            return CreateFramebuffer(renderPass, attachments, depthView != 0 ? 2u : 1u, width, height);
        }

        private ulong CreateFramebuffer(ulong renderPass, ulong* attachments, uint count, int width, int height)
        {
            VkFramebufferCreateInfo createInfo = new()
            {
                SType = VkStructureType.FramebufferCreateInfo,
                RenderPass = renderPass,
                AttachmentCount = count,
                PAttachments = attachments,
                Width = (uint)Math.Max(1, width),
                Height = (uint)Math.Max(1, height),
                Layers = 1
            };
            ulong framebuffer = 0;
            VulkanNative.Check(this.vk.VkCreateFramebuffer(this.device, &createInfo, null, &framebuffer), "vkCreateFramebuffer");
            return framebuffer;
        }

        private ulong AllocateTextureDescriptor(ulong imageView, ulong samplerOverride = 0)
        {
            ulong nativeSetLayout = this.descriptorSetLayout;
            VkDescriptorSetAllocateInfo allocateInfo = new()
            {
                SType = VkStructureType.DescriptorSetAllocateInfo,
                DescriptorPool = this.descriptorPool,
                DescriptorSetCount = 1,
                PSetLayouts = &nativeSetLayout
            };
            ulong descriptorSet = 0;
            VulkanNative.Check(this.vk.VkAllocateDescriptorSets(this.device, &allocateInfo, &descriptorSet), "vkAllocateDescriptorSets");
            VkDescriptorImageInfo imageInfo = new()
            {
                Sampler = samplerOverride != 0 ? samplerOverride : this.sampler,
                ImageView = imageView,
                ImageLayout = VkImageLayout.ShaderReadOnlyOptimal
            };
            VkDescriptorBufferInfo bufferInfo = new()
            {
                Buffer = this.renderEffectConstantBuffer.Buffer,
                Range = RenderEffectConstantBufferStride
            };
            VkWriteDescriptorSet* writes = stackalloc VkWriteDescriptorSet[2];
            writes[0] = new VkWriteDescriptorSet
            {
                SType = VkStructureType.WriteDescriptorSet,
                DstSet = descriptorSet,
                DstBinding = 0,
                DescriptorCount = 1,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
                PImageInfo = &imageInfo
            };
            writes[1] = new VkWriteDescriptorSet
            {
                SType = VkStructureType.WriteDescriptorSet,
                DstSet = descriptorSet,
                DstBinding = 1,
                DescriptorCount = 1,
                DescriptorType = VkDescriptorType.UniformBufferDynamic,
                PBufferInfo = &bufferInfo
            };
            this.vk.VkUpdateDescriptorSets(this.device, 2, writes, 0, null);
            return descriptorSet;
        }

        private VulkanBuffer CreateBuffer(ulong size, VkBufferUsageFlags usage, VkMemoryPropertyFlags memoryFlags)
        {
            size = Math.Max(1, size);
            VkBufferCreateInfo createInfo = new()
            {
                SType = VkStructureType.BufferCreateInfo,
                Size = size,
                Usage = usage,
                SharingMode = VkSharingMode.Exclusive
            };
            ulong buffer = 0;
            VulkanNative.Check(this.vk.VkCreateBuffer(this.device, &createInfo, null, &buffer), "vkCreateBuffer");
            ulong memory = 0;
            try
            {
                VkMemoryRequirements requirements;
                this.vk.VkGetBufferMemoryRequirements(this.device, buffer, &requirements);
                uint memoryTypeIndex = FindMemoryType(requirements.MemoryTypeBits, memoryFlags);
                VkMemoryPropertyFlags actualFlags = GetMemoryTypeFlags(memoryTypeIndex);
                VkMemoryAllocateInfo allocateInfo = new()
                {
                    SType = VkStructureType.MemoryAllocateInfo,
                    AllocationSize = requirements.Size,
                    MemoryTypeIndex = memoryTypeIndex
                };
                VulkanNative.Check(this.vk.VkAllocateMemory(this.device, &allocateInfo, null, &memory), "vkAllocateMemory(buffer)");
                VulkanNative.Check(this.vk.VkBindBufferMemory(this.device, buffer, memory, 0), "vkBindBufferMemory");
                return new VulkanBuffer(buffer, memory, size, actualFlags);
            }
            catch
            {
                if (memory != 0)
                {
                    this.vk.VkFreeMemory(this.device, memory, null);
                }

                this.vk.VkDestroyBuffer(this.device, buffer, null);
                throw;
            }
        }

        private void CreateDynamicVertexBuffer()
        {
            this.dynamicVertexBuffer = CreateBuffer(checked(DynamicVertexBufferFrameSize * (ulong)this.maxFramesInFlight), VkBufferUsageFlags.VertexBuffer, VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent);
            void* mapped = null;
            VulkanNative.Check(this.vk.VkMapMemory(this.device, this.dynamicVertexBuffer.Memory, 0, this.dynamicVertexBuffer.Size, 0, &mapped), "vkMapMemory(dynamic vertex buffer)");
            this.dynamicVertexBufferMapping = (byte*)mapped;
        }

        private void CreateRenderEffectConstantBuffer()
        {
            this.renderEffectConstantBuffer = CreateBuffer(checked(RenderEffectConstantBufferFrameSize * (ulong)this.maxFramesInFlight), VkBufferUsageFlags.UniformBuffer, VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent);
            void* mapped = null;
            VulkanNative.Check(this.vk.VkMapMemory(this.device, this.renderEffectConstantBuffer.Memory, 0, this.renderEffectConstantBuffer.Size, 0, &mapped), "vkMapMemory(render effect constant buffer)");
            this.renderEffectConstantBufferMapping = (byte*)mapped;
        }

        private uint UploadRenderEffectConstants()
        {
            int count = this.renderEffectParameterSnapshotCount;
            if (count == 0)
            {
                return 0;
            }

            if (count > DescriptorCapacity)
            {
                throw new InvalidOperationException("Too many Vulkan render effect state changes in one batch.");
            }

            if (count > DescriptorCapacity - this.renderEffectConstantSlotsUsed)
            {
                SubmitAndWait();
                EnsureTargetRenderPass();
            }

            // Previously recorded draws still reference the constants from earlier batches.
            int byteCount = checked((int)((ulong)count * RenderEffectConstantBufferStride));
            ulong destinationOffset = (ulong)this.currentFrameIndex * RenderEffectConstantBufferFrameSize
                + (ulong)this.renderEffectConstantSlotsUsed * RenderEffectConstantBufferStride;
            fixed (RenderEffectParameterSnapshot* source = this.renderEffectParameterSnapshots)
            {
                System.Buffer.MemoryCopy(source, this.renderEffectConstantBufferMapping + checked((int)destinationOffset), checked((long)(this.renderEffectConstantBuffer.Size - destinationOffset)), byteCount);
            }

            if (this.platformSurface.RequiresPersistentMappedMemoryFlush || !this.renderEffectConstantBuffer.IsHostCoherent)
            {
                VkMappedMemoryRange range = new()
                {
                    SType = VkStructureType.MappedMemoryRange,
                    Memory = this.renderEffectConstantBuffer.Memory,
                    Offset = 0,
                    Size = VulkanNative.WholeSize
                };
                VulkanNative.Check(this.vk.VkFlushMappedMemoryRanges(this.device, 1, &range), "vkFlushMappedMemoryRanges(render effect constant buffer)");
            }

            this.renderEffectConstantSlotsUsed += count;
            return checked((uint)destinationOffset);
        }

        private void CreateQuadIndexBuffer()
        {
            int quadCount = MaxQuadIndexVertices / 4;
            ushort[] indices = new ushort[quadCount * 6];
            for (int quad = 0; quad < quadCount; quad++)
            {
                ushort baseVertex = (ushort)(quad * 4);
                int index = quad * 6;
                indices[index] = baseVertex;
                indices[index + 1] = (ushort)(baseVertex + 1);
                indices[index + 2] = (ushort)(baseVertex + 2);
                indices[index + 3] = (ushort)(baseVertex + 1);
                indices[index + 4] = (ushort)(baseVertex + 3);
                indices[index + 5] = (ushort)(baseVertex + 2);
            }

            this.quadIndexBuffer = CreateBuffer(checked((ulong)indices.Length * sizeof(ushort)), VkBufferUsageFlags.IndexBuffer, VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent);
            fixed (ushort* source = indices)
            {
                CopyToMappedBuffer(this.quadIndexBuffer, new ReadOnlySpan<byte>(source, checked(indices.Length * sizeof(ushort))));
            }
        }

        private bool TryUploadDynamicVertices(int byteCount, out ulong vertexOffset)
        {
            const ulong alignment = 16;
            ulong frameStart = (ulong)this.currentFrameIndex * DynamicVertexBufferFrameSize;
            ulong frameEnd = frameStart + DynamicVertexBufferFrameSize;
            ulong currentOffset = Math.Max(this.dynamicVertexBufferOffset, frameStart);
            ulong alignedOffset = (currentOffset + alignment - 1) & ~(alignment - 1);
            if (this.dynamicVertexBufferMapping == null || alignedOffset > frameEnd || (ulong)byteCount > frameEnd - alignedOffset)
            {
                vertexOffset = 0;
                return false;
            }

            fixed (VulkanVertex* source = this.vertices)
            {
                System.Buffer.MemoryCopy(source, this.dynamicVertexBufferMapping + checked((int)alignedOffset), checked((long)(this.dynamicVertexBuffer.Size - alignedOffset)), byteCount);
            }

            if (this.platformSurface.RequiresPersistentMappedMemoryFlush || !this.dynamicVertexBuffer.IsHostCoherent)
            {
                VkMappedMemoryRange range = new()
                {
                    SType = VkStructureType.MappedMemoryRange,
                    Memory = this.dynamicVertexBuffer.Memory,
                    Offset = 0,
                    Size = VulkanNative.WholeSize
                };
                VulkanNative.Check(this.vk.VkFlushMappedMemoryRanges(this.device, 1, &range), "vkFlushMappedMemoryRanges(dynamic vertex buffer)");
            }

            this.dynamicVertexBufferOffset = alignedOffset + (ulong)byteCount;
            vertexOffset = alignedOffset;
            return true;
        }

        private uint FindMemoryType(uint typeBits, VkMemoryPropertyFlags required)
        {
            fixed (VkPhysicalDeviceMemoryProperties* properties = &this.memoryProperties)
            {
                uint* memoryTypes = properties->MemoryTypes;
                for (uint i = 0; i < properties->MemoryTypeCount; i++)
                {
                    VkMemoryPropertyFlags flags = (VkMemoryPropertyFlags)memoryTypes[i * 2];
                    if ((typeBits & 1u << (int)i) != 0 && (flags & required) == required)
                    {
                        return i;
                    }
                }

                if ((required & VkMemoryPropertyFlags.HostVisible) != 0)
                {
                    for (uint i = 0; i < properties->MemoryTypeCount; i++)
                    {
                        VkMemoryPropertyFlags flags = (VkMemoryPropertyFlags)memoryTypes[i * 2];
                        if ((typeBits & 1u << (int)i) != 0 && (flags & VkMemoryPropertyFlags.HostVisible) != 0)
                        {
                            return i;
                        }
                    }
                }

                for (uint i = 0; i < properties->MemoryTypeCount; i++)
                {
                    if ((typeBits & 1u << (int)i) != 0)
                    {
                        return i;
                    }
                }
            }

            throw new NotSupportedException($"No Vulkan memory type satisfies {required} (bits=0x{typeBits:X8}).");
        }

        private VkMemoryPropertyFlags GetMemoryTypeFlags(uint memoryTypeIndex)
        {
            fixed (VkPhysicalDeviceMemoryProperties* properties = &this.memoryProperties)
            {
                return (VkMemoryPropertyFlags)properties->MemoryTypes[memoryTypeIndex * 2];
            }
        }

        private void CopyToMappedBuffer(VulkanBuffer buffer, ReadOnlySpan<byte> data)
        {
            if ((ulong)data.Length > buffer.Size)
            {
                throw new ArgumentException("The source exceeds the Vulkan buffer size.", nameof(data));
            }

            void* mapped = null;
            VulkanNative.Check(this.vk.VkMapMemory(this.device, buffer.Memory, 0, (ulong)data.Length, 0, &mapped), "vkMapMemory(write)");
            try
            {
                data.CopyTo(new Span<byte>(mapped, data.Length));
                if (!buffer.IsHostCoherent)
                {
                    VkMappedMemoryRange range = new()
                    {
                        SType = VkStructureType.MappedMemoryRange,
                        Memory = buffer.Memory,
                        Offset = 0,
                        Size = VulkanNative.WholeSize
                    };
                    VulkanNative.Check(this.vk.VkFlushMappedMemoryRanges(this.device, 1, &range), "vkFlushMappedMemoryRanges");
                }
            }
            finally
            {
                this.vk.VkUnmapMemory(this.device, buffer.Memory);
            }
        }

        private void CopyFromMappedBuffer(VulkanBuffer buffer, Span<byte> data)
        {
            if ((ulong)data.Length > buffer.Size)
            {
                throw new ArgumentException("The destination exceeds the Vulkan buffer size.", nameof(data));
            }

            void* mapped = null;
            VulkanNative.Check(this.vk.VkMapMemory(this.device, buffer.Memory, 0, VulkanNative.WholeSize, 0, &mapped), "vkMapMemory(read)");
            try
            {
                if (!buffer.IsHostCoherent)
                {
                    VkMappedMemoryRange range = new()
                    {
                        SType = VkStructureType.MappedMemoryRange,
                        Memory = buffer.Memory,
                        Offset = 0,
                        Size = VulkanNative.WholeSize
                    };
                    VulkanNative.Check(this.vk.VkInvalidateMappedMemoryRanges(this.device, 1, &range), "vkInvalidateMappedMemoryRanges");
                }

                new ReadOnlySpan<byte>(mapped, data.Length).CopyTo(data);
            }
            finally
            {
                this.vk.VkUnmapMemory(this.device, buffer.Memory);
            }
        }

        private void DestroyBuffer(VulkanBuffer buffer)
        {
            if (buffer.Buffer != 0)
            {
                this.vk.VkDestroyBuffer(this.device, buffer.Buffer, null);
            }

            if (buffer.Memory != 0)
            {
                this.vk.VkFreeMemory(this.device, buffer.Memory, null);
            }
        }

        private void UploadAssetMips(VulkanTexture texture, IReadOnlyList<Assets.AssetMip> mips, ReadOnlySpan<byte> data)
        {
            int count = mips.Count;
            if (count is < 1 or > 13) throw new ArgumentOutOfRangeException(nameof(mips));
            var format = texture.UploadFormat;
            int alignment = Math.Max(4, format.BytesPerBlock);
            VkBufferImageCopy* regions = stackalloc VkBufferImageCopy[count];
            int size = 0;
            for (int i = 0; i < count; i++)
            {
                var mip = mips[i];
                int pitch = format.GetRowByteCount(mip.Width);
                if (mip.Length != checked(pitch * format.GetRowCount(mip.Height)) || (mip.RowPitch != 0 && mip.RowPitch != pitch)
                    || mip.Offset < 0 || mip.Offset > data.Length - mip.Length)
                    throw new ArgumentException("Invalid asset mip layout.", nameof(mips));
                size = checked(size + alignment - 1) & -alignment;
                regions[i] = CreateCopyRegion(0, 0, mip.Width, mip.Height);
                regions[i].BufferOffset = (ulong)size;
                regions[i].ImageSubresource.MipLevel = (uint)i;
                size = checked(size + mip.Length);
            }

            SubmitPendingDraws();
            EndRenderPass();
            EnsureCommandBuffer();
            var frame = ReserveUpload(size, alignment, out int offset);
            for (int i = 0; i < count; i++)
            {
                var mip = mips[i];
                regions[i].BufferOffset += (ulong)offset;
                data.Slice((int)mip.Offset, mip.Length).CopyTo(new Span<byte>(frame.UploadData + regions[i].BufferOffset, mip.Length));
            }
            FlushUpload(frame);

            TransitionTexture(texture, VkImageLayout.TransferDstOptimal);
            vk.VkCmdCopyBufferToImage(commandBuffer, frame.Upload.Buffer, texture.Image, VkImageLayout.TransferDstOptimal, (uint)count, regions);
            TransitionTexture(texture, VkImageLayout.ShaderReadOnlyOptimal);
        }

        private void UploadTextureBytes(VulkanTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int sourceRowBytes, VulkanUploadFormat uploadFormat, int mipLevel = 0)
        {
            SubmitPendingDraws();
            EndRenderPass();
            int rowCount = uploadFormat.GetRowCount(height);
            int packedRowBytes = uploadFormat.GetRowByteCount(width);
            int length = checked(rowCount * packedRowBytes);
            if (sourceRowBytes < packedRowBytes || data.Length < checked((rowCount - 1) * sourceRowBytes + packedRowBytes))
                throw new ArgumentException("Incomplete texture rows.", nameof(data));
            var frame = ReserveUpload(length, Math.Max(4, uploadFormat.BytesPerBlock), out int offset);
            var destination = new Span<byte>(frame.UploadData + offset, length);
            if (sourceRowBytes == packedRowBytes) data[..length].CopyTo(destination);
            else for (int row = 0; row < rowCount; row++)
                data.Slice(row * sourceRowBytes, packedRowBytes).CopyTo(destination[(row * packedRowBytes)..]);
            FlushUpload(frame);
            TransitionTexture(texture, VkImageLayout.TransferDstOptimal);
            var region = CreateCopyRegion(x, y, width, height);
            region.BufferOffset = (ulong)offset;
            region.ImageSubresource.MipLevel = (uint)mipLevel;
            vk.VkCmdCopyBufferToImage(commandBuffer, frame.Upload.Buffer, texture.Image, VkImageLayout.TransferDstOptimal, 1, &region);
            TransitionTexture(texture, VkImageLayout.ShaderReadOnlyOptimal);
        }

        private FrameResources ReserveUpload(int length, int alignment, out int offset, int descriptorRange = 0)
        {
            EnsureCommandBuffer(); // Waits for the previous use of this frame's page.
            var frame = frameResources[currentFrameIndex];
            offset = checked(frame.UploadUsed + alignment - 1) & -alignment;
            int required = Math.Max(length, descriptorRange);
            if (frame.UploadUsed != 0 && (ulong)offset + (ulong)required > frame.Upload.Size)
            {
                SubmitAndWait();
                EnsureCommandBuffer();
                offset = 0;
            }
            if ((ulong)required > frame.Upload.Size)
            {
                ReleaseUploadPage(frame);
                var buffer = CreateBuffer((ulong)Math.Max(required, 4 << 20),
                    VkBufferUsageFlags.TransferSrc | VkBufferUsageFlags.VertexBuffer | VkBufferUsageFlags.UniformBuffer, VkMemoryPropertyFlags.HostVisible);
                void* mapped;
                try { VulkanNative.Check(vk.VkMapMemory(device, buffer.Memory, 0, VulkanNative.WholeSize, 0, &mapped), "vkMapMemory(frame upload)"); }
                catch { DestroyBuffer(buffer); throw; }
                frame.Upload = buffer;
                frame.UploadData = (byte*)mapped;
            }
            frame.UploadUsed = checked(offset + length);
            return frame;
        }

        private void FlushUpload(FrameResources frame)
        {
            if (frame.Upload.IsHostCoherent && !platformSurface.RequiresPersistentMappedMemoryFlush) return;
            VkMappedMemoryRange range = new() { SType = VkStructureType.MappedMemoryRange, Memory = frame.Upload.Memory, Size = VulkanNative.WholeSize };
            VulkanNative.Check(vk.VkFlushMappedMemoryRanges(device, 1, &range), "vkFlushMappedMemoryRanges(frame upload)");
        }

        private void ReleaseUploadPage(FrameResources frame)
        {
            if (frame.SkinDescriptor != 0)
            {
                ulong set = frame.SkinDescriptor;
                VulkanNative.Check(vk.VkFreeDescriptorSets(device, descriptorPool, 1, &set), "vkFreeDescriptorSets(skin palette)");
                frame.SkinDescriptor = 0;
            }
            if (frame.UploadData != null) vk.VkUnmapMemory(device, frame.Upload.Memory);
            DestroyBuffer(frame.Upload);
            frame.UploadData = null;
            frame.Upload = default;
            frame.UploadUsed = 0;
        }

        private static VkBufferImageCopy CreateCopyRegion(int x, int y, int width, int height)
        {
            return new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers
                {
                    AspectMask = VkImageAspectFlags.Color,
                    LayerCount = 1
                },
                ImageOffset = new VkOffset3D(x, y, 0),
                ImageExtent = new VkExtent3D((uint)width, (uint)height, 1)
            };
        }

        private void EnsureCommandBuffer()
        {
            if (this.commandBufferOpen)
            {
                return;
            }

            WaitForSubmittedFrame();
            frameResources[currentFrameIndex].UploadUsed = 0;
            this.renderEffectConstantSlotsUsed = 0;
            this.dynamicVertexBufferOffset = (ulong)this.currentFrameIndex * DynamicVertexBufferFrameSize;
            VulkanNative.Check(this.vk.VkResetCommandPool(this.device, this.commandPool, 0), "vkResetCommandPool");
            VkCommandBufferBeginInfo beginInfo = new()
            {
                SType = VkStructureType.CommandBufferBeginInfo,
                Flags = VkCommandBufferUsageFlags.OneTimeSubmit
            };
            VulkanNative.Check(this.vk.VkBeginCommandBuffer(this.commandBuffer, &beginInfo), "vkBeginCommandBuffer");
            this.commandBufferOpen = true;
            this.commandBufferGeneration++;
        }

        private void WaitForSubmittedFrame()
        {
            FrameResources frame = this.frameResources[this.currentFrameIndex];
            if (!frame.FenceSubmitted)
            {
                return;
            }

            ulong fence = this.frameFence;
            VulkanNative.Check(this.vk.VkWaitForFences(this.device, 1, &fence, 1, ulong.MaxValue), "vkWaitForFences");
            frame.FenceSubmitted = false;
            foreach (VulkanBuffer buffer in frame.InFlightBuffers)
            {
                DestroyBuffer(buffer);
            }

            frame.InFlightBuffers.Clear();
            foreach (DeferredTextureResources texture in frame.InFlightTextures)
            {
                DestroyDeferredTexture(texture);
            }

            frame.InFlightTextures.Clear();
            ReleaseComputeActions(frame.ComputeReleases);
        }

        private void SubmitAndWait()
        {
            if (!this.commandBufferOpen)
            {
                return;
            }

            SubmitCommandBuffer(false, true);
        }

        private void SubmitCommandBuffer(bool signalForPresent, bool wait)
        {
            EndRenderPass();
            VulkanNative.Check(this.vk.VkEndCommandBuffer(this.commandBuffer), "vkEndCommandBuffer");
            this.commandBufferOpen = false;
            ulong fence = this.frameFence;
            VulkanNative.Check(this.vk.VkResetFences(this.device, 1, &fence), "vkResetFences");
            ulong waitSemaphore = this.imageAvailableSemaphore;
            ulong signalSemaphore = this.renderFinishedSemaphore;
            VkPipelineStageFlags waitStage = VkPipelineStageFlags.ColorAttachmentOutput;
            nint nativeCommandBuffer = this.commandBuffer;
            VkSubmitInfo submitInfo = new()
            {
                SType = VkStructureType.SubmitInfo,
                WaitSemaphoreCount = this.imageAcquired && !this.acquireSemaphoreConsumed ? 1u : 0u,
                PWaitSemaphores = this.imageAcquired && !this.acquireSemaphoreConsumed ? &waitSemaphore : null,
                PWaitDstStageMask = this.imageAcquired && !this.acquireSemaphoreConsumed ? &waitStage : null,
                CommandBufferCount = 1,
                PCommandBuffers = &nativeCommandBuffer,
                SignalSemaphoreCount = signalForPresent ? 1u : 0u,
                PSignalSemaphores = signalForPresent ? &signalSemaphore : null
            };
            VulkanNative.Check(this.vk.VkQueueSubmit(this.queue, 1, &submitInfo, this.frameFence), "vkQueueSubmit");
            if (this.imageAcquired && !this.acquireSemaphoreConsumed)
            {
                this.acquireSemaphoreConsumed = true;
            }

            FrameResources frame = this.frameResources[this.currentFrameIndex];
            frame.InFlightBuffers.AddRange(this.commandBuffersToRelease);
            this.commandBuffersToRelease.Clear();
            frame.InFlightTextures.AddRange(this.commandTexturesToRelease);
            this.commandTexturesToRelease.Clear();
            frame.ComputeReleases.AddRange(this.pendingComputeReleases);
            this.pendingComputeReleases.Clear();
            this.lastSubmittedComputeFrame = frame;
            frame.FenceSubmitted = true;
            if (wait)
            {
                WaitForSubmittedFrame();
            }
        }

        private void AcquireSwapchainImage()
        {
            if (this.imageAcquired)
            {
                return;
            }

            if (this.swapchainDirty || this.swapchain == 0)
            {
                CreateSwapchain();
            }

            if (this.swapchain == 0)
            {
                throw new InvalidOperationException("The Vulkan swapchain cannot be created for a zero-sized window.");
            }

            uint nextImageIndex = 0;
            VkResult result = this.vk.VkAcquireNextImageKHR(this.device, this.swapchain, ulong.MaxValue, this.imageAvailableSemaphore, 0, &nextImageIndex);
            if (result == VkResult.ErrorOutOfDateKhr)
            {
                CreateSwapchain();
                result = this.vk.VkAcquireNextImageKHR(this.device, this.swapchain, ulong.MaxValue, this.imageAvailableSemaphore, 0, &nextImageIndex);
            }

            if (result != VkResult.Success && result != VkResult.SuboptimalKhr)
            {
                VulkanNative.Check(result, "vkAcquireNextImageKHR");
            }

            // Keep rendering a suboptimal swapchain until the surface actually changes or it
            // becomes out of date. Some Android drivers otherwise report suboptimal every frame.
            this.acquiredImageIndex = nextImageIndex;
            this.imageAcquired = true;
            this.acquireSemaphoreConsumed = false;
        }

        private void EnsureTargetRenderPass(int colorCount = 1)
        {
            if (this.meshPassOpen) EndRenderPass();
            EnsureCommandBuffer();
            VulkanTexture targetTexture = GetCurrentRenderTargetTexture();
            if (targetTexture == null)
            {
                AcquireSwapchainImage();
                EnsureCommandBuffer();
                if (this.renderPassOpen && this.renderPassTexture == null && this.renderPassSwapchainIndex == this.acquiredImageIndex)
                {
                    return;
                }

                EndRenderPass();
                VkImageLayout currentLayout = this.swapchainImageLayouts[this.acquiredImageIndex];
                ulong renderPass = this.screenRenderPass;
                if (currentLayout == VkImageLayout.Undefined)
                {
                    renderPass = this.screenDiscardRenderPass;
                }
                else if (currentLayout != VkImageLayout.PresentSrcKhr)
                {
                    TransitionSwapchainImage(VkImageLayout.PresentSrcKhr);
                }

                BeginRenderPass(renderPass, this.swapchainFramebuffers[this.acquiredImageIndex], (int)this.swapchainExtent.Width, (int)this.swapchainExtent.Height, null, this.acquiredImageIndex);
                this.swapchainImageLayouts[this.acquiredImageIndex] = VkImageLayout.PresentSrcKhr;
                return;
            }

            if (!targetTexture.IsRenderTarget || targetTexture.Framebuffer == 0)
            {
                throw new ArgumentException("The current Vulkan context is not a render target.");
            }

            if (this.renderPassOpen && ReferenceEquals(this.renderPassTexture, targetTexture) && activeColorCount == colorCount)
            {
                return;
            }

            EndRenderPass();
            TransitionTexture(targetTexture, VkImageLayout.ColorAttachmentOptimal);
            if (targetTexture.HasMultisample)
            {
                BeginMultisamplePass(targetTexture);
                return;
            }
            if (colorCount == 1)
            {
                BeginRenderPass(targetRenderPass, targetTexture.Framebuffer, targetTexture.Width, targetTexture.Height, targetTexture, 0);
                return;
            }
            ulong* views = stackalloc ulong[colorCount];
            views[0] = targetTexture.ImageView;
            for (int i = 1; i < colorCount; i++)
            {
                var target = GetTexture(currentContext.GetTarget(i));
                if (!target.IsRenderTarget || target.ImageView == 0) throw new ArgumentException("Invalid Vulkan color attachment.");
                TransitionTexture(target, VkImageLayout.ColorAttachmentOptimal);
                views[i] = target.ImageView;
            }
            ulong multiPass = GetTargetPass(colorCount);
            ulong framebuffer = CreateFramebuffer(multiPass, views, (uint)colorCount, targetTexture.Width, targetTexture.Height);
            commandTexturesToRelease.Add(new(0, framebuffer, 0, 0, 0));
            BeginRenderPass(multiPass, framebuffer, targetTexture.Width, targetTexture.Height, targetTexture, 0);
            activeColorCount = colorCount;
        }

        private void BeginRenderPass(ulong renderPass, ulong framebuffer, int width, int height, VulkanTexture texture, uint swapchainIndex, Color? clearColor = null)
        {
            activeColorCount = 1;
            VkClearValue clearValue = default;
            if (clearColor.HasValue)
            {
                clearValue = CreateClearValue(clearColor.Value);
            }

            VkRenderPassBeginInfo beginInfo = new()
            {
                SType = VkStructureType.RenderPassBeginInfo,
                RenderPass = renderPass,
                Framebuffer = framebuffer,
                RenderArea = new VkRect2D(0, 0, (uint)Math.Max(1, width), (uint)Math.Max(1, height)),
                ClearValueCount = clearColor.HasValue ? 1u : 0u,
                PClearValues = clearColor.HasValue ? &clearValue : null
            };
            this.vk.VkCmdBeginRenderPass(this.commandBuffer, &beginInfo, 0);
            this.renderPassOpen = true;
            this.renderPassTexture = texture;
            this.renderPassSwapchainIndex = swapchainIndex;
            // Win32 合成全屏的交换链包含屏幕外的扩展区域；视口保持可见尺寸，避免拉伸。
            // Vulkan 视口原点在左上角，向右或向下扩展均不需要平移。
            int viewportWidth = texture == null ? width - this.screenFramebufferExtraWidth : width;
            int viewportHeight = texture == null ? height - this.screenFramebufferExtraHeight : height;
            VkViewport viewport = new()
            {
                Width = Math.Max(1, viewportWidth),
                Height = Math.Max(1, viewportHeight),
                MinDepth = 0f,
                MaxDepth = 1f
            };
            this.vk.VkCmdSetViewport(this.commandBuffer, 0, 1, &viewport);
            VkRect2D scissor = new(0, 0, (uint)Math.Max(1, viewportWidth), (uint)Math.Max(1, viewportHeight));
            this.vk.VkCmdSetScissor(this.commandBuffer, 0, 1, &scissor);
        }

        private bool TryBeginRenderPassWithClear(Rect rect, Color color)
        {
            Rect bounds = new(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight());
            if (this.renderPassOpen || rect != bounds || IsMultisampleTarget)
            {
                return false;
            }

            EnsureCommandBuffer();
            VulkanTexture targetTexture = GetCurrentRenderTargetTexture();
            if (targetTexture == null)
            {
                AcquireSwapchainImage();
                EnsureCommandBuffer();
                BeginRenderPass(this.screenClearRenderPass, this.swapchainFramebuffers[this.acquiredImageIndex], (int)this.swapchainExtent.Width, (int)this.swapchainExtent.Height, null, this.acquiredImageIndex, color);
                this.swapchainImageLayouts[this.acquiredImageIndex] = VkImageLayout.PresentSrcKhr;
                return true;
            }

            if (!targetTexture.IsRenderTarget || targetTexture.Framebuffer == 0)
            {
                throw new ArgumentException("The current Vulkan context is not a render target.");
            }

            BeginRenderPass(this.targetClearRenderPass, targetTexture.Framebuffer, targetTexture.Width, targetTexture.Height, targetTexture, 0, color);
            targetTexture.Layout = VkImageLayout.ColorAttachmentOptimal;
            return true;
        }

        private void EndRenderPass()
        {
            if (!this.renderPassOpen)
            {
                return;
            }

            this.vk.VkCmdEndRenderPass(this.commandBuffer);
            this.renderPassOpen = false;
            this.meshPassOpen = false;
            this.renderPassTexture = null;
        }

        private VulkanTexture GetCurrentRenderTargetTexture()
        {
            return this.currentContext.IsScreen ? null : GetTexture(this.currentContext.Image);
        }

        private void EnsureTextureShaderRead(VulkanTexture texture)
        {
            if (texture.Layout == VkImageLayout.ShaderReadOnlyOptimal)
            {
                return;
            }

            EndRenderPass();
            TransitionTexture(texture, VkImageLayout.ShaderReadOnlyOptimal);
        }

        private void TransitionTexture(VulkanTexture texture, VkImageLayout targetLayout)
        {
            if (texture.Layout == targetLayout)
            {
                return;
            }

            EnsureCommandBuffer();
            RecordImageBarrier(texture.Image, texture.Layout, targetLayout,texture.MipCount);
            texture.Layout = targetLayout;
        }

        private void TransitionSwapchainImage(VkImageLayout targetLayout)
        {
            VkImageLayout oldLayout = this.swapchainImageLayouts[this.acquiredImageIndex];
            if (oldLayout == targetLayout)
            {
                return;
            }

            EnsureCommandBuffer();
            RecordImageBarrier(this.swapchainImages[this.acquiredImageIndex], oldLayout, targetLayout);
            this.swapchainImageLayouts[this.acquiredImageIndex] = targetLayout;
        }

        private void PrepareSwapchainImageForPresent()
        {
            VkImageLayout currentLayout = this.swapchainImageLayouts[this.acquiredImageIndex];
            if (currentLayout == VkImageLayout.PresentSrcKhr)
            {
                return;
            }

            if (currentLayout == VkImageLayout.Undefined)
            {
                BeginRenderPass(this.screenClearRenderPass, this.swapchainFramebuffers[this.acquiredImageIndex], (int)this.swapchainExtent.Width, (int)this.swapchainExtent.Height, null, this.acquiredImageIndex, new Color(0, 0, 0, 255));
                EndRenderPass();
                this.swapchainImageLayouts[this.acquiredImageIndex] = VkImageLayout.PresentSrcKhr;
                return;
            }

            TransitionSwapchainImage(VkImageLayout.PresentSrcKhr);
        }

        private void RecordImageBarrier(ulong image, VkImageLayout oldLayout, VkImageLayout newLayout, int mipCount = 1, VkImageAspectFlags aspect = VkImageAspectFlags.Color)
        {
            VkImageMemoryBarrier barrier = new()
            {
                SType = VkStructureType.ImageMemoryBarrier,
                SrcAccessMask = GetAccessMask(oldLayout),
                DstAccessMask = GetAccessMask(newLayout),
                OldLayout = oldLayout,
                NewLayout = newLayout,
                SrcQueueFamilyIndex = VulkanNative.QueueFamilyIgnored,
                DstQueueFamilyIndex = VulkanNative.QueueFamilyIgnored,
                Image = image,
                SubresourceRange = VkImageSubresourceRange.Color with { LevelCount = (uint)mipCount, AspectMask = aspect }
            };
            this.vk.VkCmdPipelineBarrier(this.commandBuffer, GetPipelineStage(oldLayout), GetPipelineStage(newLayout), 0, 0, null, 0, null, 1, &barrier);
        }

        private static VkAccessFlags GetAccessMask(VkImageLayout layout)
        {
            return layout switch
            {
                VkImageLayout.ColorAttachmentOptimal => VkAccessFlags.ColorAttachmentRead | VkAccessFlags.ColorAttachmentWrite,
                VkImageLayout.DepthStencilAttachmentOptimal => VkAccessFlags.DepthStencilAttachmentRead | VkAccessFlags.DepthStencilAttachmentWrite,
                VkImageLayout.ShaderReadOnlyOptimal => VkAccessFlags.ShaderRead,
                VkImageLayout.General => VkAccessFlags.ShaderRead | VkAccessFlags.ShaderWrite,
                VkImageLayout.TransferSrcOptimal => VkAccessFlags.TransferRead,
                VkImageLayout.TransferDstOptimal => VkAccessFlags.TransferWrite,
                _ => VkAccessFlags.None
            };
        }

        private static VkPipelineStageFlags GetPipelineStage(VkImageLayout layout)
        {
            return layout switch
            {
                VkImageLayout.Undefined => VkPipelineStageFlags.TopOfPipe,
                VkImageLayout.ColorAttachmentOptimal => VkPipelineStageFlags.ColorAttachmentOutput,
                VkImageLayout.DepthStencilAttachmentOptimal => VkPipelineStageFlags.EarlyFragmentTests | VkPipelineStageFlags.LateFragmentTests,
                VkImageLayout.ShaderReadOnlyOptimal => VkPipelineStageFlags.FragmentShader,
                VkImageLayout.General => VkPipelineStageFlags.ComputeShader,
                VkImageLayout.TransferSrcOptimal or VkImageLayout.TransferDstOptimal => VkPipelineStageFlags.Transfer,
                VkImageLayout.PresentSrcKhr => VkPipelineStageFlags.BottomOfPipe,
                _ => VkPipelineStageFlags.AllCommands
            };
        }

        private void ClearAttachment(Rect rect, Color color)
        {
            Rect bounds = new(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight());
            rect = rect.Intersection(bounds);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            rect = TransformScreenRect(rect);
            VkClearAttachment attachment = new()
            {
                AspectMask = VkImageAspectFlags.Color,
                ColorAttachment = 0,
                ClearValue = CreateClearValue(color)
            };
            VkClearRect clearRect = new()
            {
                Rect = new VkRect2D(rect.X, rect.Y, (uint)rect.Width, (uint)rect.Height),
                LayerCount = 1
            };
            this.vk.VkCmdClearAttachments(this.commandBuffer, 1, &attachment, 1, &clearRect);
        }

        private static VkClearValue CreateClearValue(Color color)
        {
            VkClearValue clearValue = default;
            clearValue.Color[0] = ToFloat(color.Red);
            clearValue.Color[1] = ToFloat(color.Green);
            clearValue.Color[2] = ToFloat(color.Blue);
            clearValue.Color[3] = ToFloat(color.Alpha);
            return clearValue;
        }

        private void ApplyScissor(bool enabled, Rect rect)
        {
            Rect bounds = new(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight());
            Rect applied = enabled ? rect.Intersection(bounds) : bounds;
            applied = TransformScreenRect(applied);
            VkRect2D scissor = new(Math.Max(0, applied.X), Math.Max(0, applied.Y), (uint)Math.Max(0, applied.Width), (uint)Math.Max(0, applied.Height));
            this.vk.VkCmdSetScissor(this.commandBuffer, 0, 1, &scissor);
        }

        private void ApplySurfaceTransformCompensation(ref float x, ref float y)
        {
            if (!IsScreenTarget || !this.platformSurface.RequiresSurfaceTransformCompensation)
            {
                return;
            }

            (x, y) = this.swapchainTransform switch
            {
                0x2u => (-y, x),
                0x4u => (-x, -y),
                0x8u => (y, -x),
                _ => (x, y)
            };
        }

        private Rect TransformScreenRect(Rect rect)
        {
            if (!IsScreenTarget || !this.platformSurface.RequiresSurfaceTransformCompensation || this.swapchainTransform == 1u)
            {
                return rect;
            }

            int logicalWidth = GetCurrentTargetWidth();
            int logicalHeight = GetCurrentTargetHeight();
            float left = 2f * rect.X / logicalWidth - 1f;
            float top = 2f * rect.Y / logicalHeight - 1f;
            float right = 2f * (rect.X + rect.Width) / logicalWidth - 1f;
            float bottom = 2f * (rect.Y + rect.Height) / logicalHeight - 1f;
            TransformSurfacePoint(ref left, ref top);
            TransformSurfacePoint(ref right, ref bottom);
            float minX = Math.Min(left, right);
            float maxX = Math.Max(left, right);
            float minY = Math.Min(top, bottom);
            float maxY = Math.Max(top, bottom);
            int framebufferWidth = Math.Max(1, checked((int)this.swapchainExtent.Width));
            int framebufferHeight = Math.Max(1, checked((int)this.swapchainExtent.Height));
            int x = (int)Math.Floor((minX + 1f) * framebufferWidth * 0.5f);
            int y = (int)Math.Floor((minY + 1f) * framebufferHeight * 0.5f);
            int transformedRight = (int)Math.Ceiling((maxX + 1f) * framebufferWidth * 0.5f);
            int transformedBottom = (int)Math.Ceiling((maxY + 1f) * framebufferHeight * 0.5f);
            return new Rect(x, y, transformedRight - x, transformedBottom - y).Intersection(new Rect(0, 0, framebufferWidth, framebufferHeight));
        }

        private static bool IsQuarterTurnSurfaceTransform(uint transform)
        {
            return transform is 0x2u or 0x8u;
        }

        private void TransformSurfacePoint(ref float x, ref float y)
        {
            (x, y) = this.swapchainTransform switch
            {
                0x2u => (-y, x),
                0x4u => (-x, -y),
                0x8u => (y, -x),
                _ => (x, y)
            };
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            this.currentScissorEnabled = enabled;
            this.currentScissorRect = enabled ? rect : default;
        }

        private void UpdateVertexProjection()
        {
            int targetWidth = GetCurrentTargetWidth();
            int targetHeight = GetCurrentTargetHeight();
            float coordinateScaleX = 1f;
            float coordinateScaleY = 1f;
            float translationX = 0f;
            float translationY = 0f;
            if (Context?.GetTargetScales(this.currentContext) is { } scales)
            {
                coordinateScaleX = scales.ScaleRatioX;
                coordinateScaleY = scales.ScaleRatioY;
                translationX = scales.TranslationX;
                translationY = scales.TranslationY;
            }

            this.vertexProjectionScaleX = 2f * coordinateScaleX / targetWidth;
            this.vertexProjectionScaleY = 2f * coordinateScaleY / targetHeight;
            this.vertexProjectionOffsetX = 2f * translationX / targetWidth - 1f;
            this.vertexProjectionOffsetY = 2f * translationY / targetHeight - 1f;
        }

        private int GetCurrentTargetWidth()
        {
            return this.currentContext.IsScreen ? Math.Max(1, BackBufferWidth) : Math.Max(1, this.currentContext.Image?.Width ?? BackBufferWidth);
        }

        private int GetCurrentTargetHeight()
        {
            return this.currentContext.IsScreen ? Math.Max(1, BackBufferHeight) : Math.Max(1, this.currentContext.Image?.Height ?? BackBufferHeight);
        }

        private Transform2D? GetCurrentTransform()
        {
            if (Context.GetTargetScales(this.currentContext) == null)
            {
                return null;
            }

            return Context.TransformStack.Count > 0 ? Context.TransformStack.Peek() : null;
        }

        private static VertexColor ToVertexColor(Color color, bool additive)
        {
            int alpha = Math.Clamp(color.Alpha, 0, 255);
            int red = Math.Clamp(color.Red, 0, 255);
            int green = Math.Clamp(color.Green, 0, 255);
            int blue = Math.Clamp(color.Blue, 0, 255);
            if (alpha != 255)
            {
                red = (red * alpha + 127) / 255;
                green = (green * alpha + 127) / 255;
                blue = (blue * alpha + 127) / 255;
            }

            return new VertexColor((byte)red, (byte)green, (byte)blue, additive ? (byte)0 : (byte)alpha);
        }

        private static FloatColor ToPremultipliedFloatColor(Color color)
        {
            VertexColor converted = ToVertexColor(color, false);
            return new FloatColor(converted.R / 255f, converted.G / 255f, converted.B / 255f, 1f);
        }

        private static ulong GetBatchPipeline(PipelineSet pipelines, int drawMode, bool lines)
        {
            return (DrawMode)drawMode switch
            {
                DrawMode.Multiply => lines ? pipelines.MultiplyLines : pipelines.MultiplyTriangles,
                DrawMode.Screen => lines ? pipelines.ScreenLines : pipelines.ScreenTriangles,
                DrawMode.SourceAlphaDestinationAlpha => lines ? pipelines.SourceAlphaDestinationAlphaLines : pipelines.SourceAlphaDestinationAlphaTriangles,
                _ => lines ? pipelines.Lines : pipelines.Triangles
            };
        }

        private static VertexColor ToPackedVertexColor(uint packedColor, bool additive)
        {
            int alpha = (byte)(packedColor >> 24);
            int red = (byte)(packedColor >> 16);
            int green = (byte)(packedColor >> 8);
            int blue = (byte)packedColor;
            if (alpha != 255)
            {
                red = (red * alpha + 127) / 255;
                green = (green * alpha + 127) / 255;
                blue = (blue * alpha + 127) / 255;
            }

            return new VertexColor((byte)red, (byte)green, (byte)blue, additive ? (byte)0 : (byte)alpha);
        }

        private static float ToFloat(int value)
        {
            return Math.Clamp(value, 0, 255) / 255f;
        }

        private static bool IsPvrtcFormat(uint sourceFormat)
        {
            return (RawTextureFormat)sourceFormat is RawTextureFormat.RgbaPvrtcI4bpp or RawTextureFormat.RgbaPvrtcI2bpp or RawTextureFormat.RgbaPvrtcII4bpp or RawTextureFormat.RgbaPvrtcII2bpp;
        }

        private static VulkanUploadFormat UncompressedUploadFormat(uint sourceFormat, VkFormat format, int bytesPerPixel)
        {
            return new VulkanUploadFormat(sourceFormat, GetRawTextureFormatName(sourceFormat), format, bytesPerPixel, false, 1, 1, bytesPerPixel);
        }

        private static VulkanUploadFormat CompressedUploadFormat(uint sourceFormat, VkFormat format, int bytesPerBlock)
        {
            if (!RawTextureFormats.TryGetInfo(sourceFormat, out RawTextureFormatInfo info))
            {
                return default;
            }

            return new VulkanUploadFormat(sourceFormat, info.Name, format, 0, true, checked((int)info.BlockWidth), checked((int)info.BlockHeight), bytesPerBlock);
        }

        private static byte[] ConvertPackedAbgrToRgba(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, destination = 0; i < count; i++, destination += 4)
            {
                uint value = unchecked((uint)data[i]);
                rgba[destination] = (byte)value;
                rgba[destination + 1] = (byte)(value >> 8);
                rgba[destination + 2] = (byte)(value >> 16);
                rgba[destination + 3] = (byte)(value >> 24);
            }

            return rgba;
        }

        private static byte[] ConvertPackedArgbToRgba(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, destination = 0; i < count; i++, destination += 4)
            {
                uint value = unchecked((uint)data[i]);
                rgba[destination] = (byte)(value >> 16);
                rgba[destination + 1] = (byte)(value >> 8);
                rgba[destination + 2] = (byte)value;
                rgba[destination + 3] = (byte)(value >> 24);
            }

            return rgba;
        }

        private static int[] ConvertRgbaToPackedArgb(ReadOnlySpan<byte> rgba, int width, int height)
        {
            int pixelCount = checked(width * height);
            int[] data = new int[pixelCount];
            int count = Math.Min(pixelCount, rgba.Length / 4);
            for (int i = 0, source = 0; i < count; i++, source += 4)
            {
                data[i] = rgba[source + 3] << 24 | rgba[source] << 16 | rgba[source + 1] << 8 | rgba[source + 2];
            }

            return data;
        }




        private static byte[] ConvertNativeTextureToRgba(VulkanUploadFormat format, ReadOnlySpan<byte> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            if (format.Format == VkFormat.R8G8B8A8Unorm)
            {
                return data[..checked(pixelCount * 4)].ToArray();
            }

            byte[] rgba = new byte[checked(pixelCount * 4)];
            if (format.Format == VkFormat.B8G8R8A8Unorm)
            {
                for (int i = 0; i < pixelCount; i++)
                {
                    int offset = i * 4;
                    rgba[offset] = data[offset + 2];
                    rgba[offset + 1] = data[offset + 1];
                    rgba[offset + 2] = data[offset];
                    rgba[offset + 3] = data[offset + 3];
                }

                return rgba;
            }

            for (int i = 0; i < pixelCount; i++)
            {
                ushort value = (ushort)(data[i * 2] | data[i * 2 + 1] << 8);
                int destination = i * 4;
                if (format.Format is VkFormat.R5G6B5UnormPack16 or VkFormat.B5G6R5UnormPack16)
                {
                    rgba[destination] = (byte)(((value >> 11) & 0x1F) * 255 / 31);
                    rgba[destination + 1] = (byte)(((value >> 5) & 0x3F) * 255 / 63);
                    rgba[destination + 2] = (byte)((value & 0x1F) * 255 / 31);
                    rgba[destination + 3] = 255;
                }
                else if (format.Format == VkFormat.R5G5B5A1UnormPack16)
                {
                    rgba[destination] = (byte)(((value >> 11) & 0x1F) * 255 / 31);
                    rgba[destination + 1] = (byte)(((value >> 6) & 0x1F) * 255 / 31);
                    rgba[destination + 2] = (byte)(((value >> 1) & 0x1F) * 255 / 31);
                    rgba[destination + 3] = (byte)((value & 1) * 255);
                }
                else
                {
                    rgba[destination] = Expand4((value >> 12) & 0xF);
                    rgba[destination + 1] = Expand4((value >> 8) & 0xF);
                    rgba[destination + 2] = Expand4((value >> 4) & 0xF);
                    rgba[destination + 3] = Expand4(value & 0xF);
                }
                if (format.Format is VkFormat.B5G6R5UnormPack16 or VkFormat.B4G4R4A4UnormPack16)
                    (rgba[destination], rgba[destination + 2]) = (rgba[destination + 2], rgba[destination]);
            }

            return rgba;
        }

        private static byte Expand4(int value)
        {
            return (byte)((value << 4) | value);
        }

        internal void DeleteTexture(VulkanTexture texture)
        {
            if (texture == null || texture.Image == 0 || this.device == 0)
            {
                return;
            }

            if (!this.host.IsRenderThread)
            {
                InvokeOnRenderThread(() => DeleteTexture(texture));
                return;
            }

            SubmitPendingDraws();
            this.ownedTextures.Remove(texture);
            if (currentContext.ContainsNativeTarget(texture))
                RenderDevice.SetCurrentContext(HRenderContext.Screen);
            if (texture.HasMultisample)
            {
                this.commandTexturesToRelease.Add(texture.MultisampleColor);
                this.commandTexturesToRelease.Add(texture.MultisampleDepth);
            }
            if (texture.MeshResources != default) this.commandTexturesToRelease.Add(texture.MeshResources);
            this.commandTexturesToRelease.Add(new DeferredTextureResources(texture.DescriptorSet, texture.Framebuffer, texture.ImageView, texture.Image, texture.Memory));
            texture.MarkDestroyed();
        }

        private void DestroyDeferredTexture(DeferredTextureResources texture)
        {
            if (texture.DescriptorSet != 0 && this.descriptorPool != 0)
            {
                ulong set = texture.DescriptorSet;
                this.vk.VkFreeDescriptorSets(this.device, this.descriptorPool, 1, &set);
            }

            if (texture.Framebuffer != 0)
            {
                this.vk.VkDestroyFramebuffer(this.device, texture.Framebuffer, null);
            }

            if (texture.ImageView != 0)
            {
                this.vk.VkDestroyImageView(this.device, texture.ImageView, null);
            }

            if (texture.Image != 0)
            {
                this.vk.VkDestroyImage(this.device, texture.Image, null);
            }

            if (texture.Memory != 0)
            {
                this.vk.VkFreeMemory(this.device, texture.Memory, null);
            }
        }

        private void DestroySwapchainResources()
        {
            DestroyMeshSwapchainResources();
            DestroyRenderEffectPipelines(this.screenRenderEffectPipelines);
            DestroyPipelines(ref this.screenPipelines);
            foreach (ulong framebuffer in this.swapchainFramebuffers)
            {
                if (framebuffer != 0)
                {
                    this.vk.VkDestroyFramebuffer(this.device, framebuffer, null);
                }
            }

            foreach (ulong imageView in this.swapchainImageViews)
            {
                if (imageView != 0)
                {
                    this.vk.VkDestroyImageView(this.device, imageView, null);
                }
            }

            if (this.screenRenderPass != 0)
            {
                this.vk.VkDestroyRenderPass(this.device, this.screenRenderPass, null);
                this.screenRenderPass = 0;
            }

            if (this.screenClearRenderPass != 0)
            {
                this.vk.VkDestroyRenderPass(this.device, this.screenClearRenderPass, null);
                this.screenClearRenderPass = 0;
            }

            if (this.screenDiscardRenderPass != 0)
            {
                this.vk.VkDestroyRenderPass(this.device, this.screenDiscardRenderPass, null);
                this.screenDiscardRenderPass = 0;
            }

            if (this.swapchain != 0)
            {
                this.vk.VkDestroySwapchainKHR(this.device, this.swapchain, null);
                this.swapchain = 0;
            }

            this.swapchainImages = [];
            this.swapchainImageViews = [];
            this.swapchainFramebuffers = [];
            this.swapchainImageLayouts = [];
            this.imageAcquired = false;
        }

        private void DestroyPipelines(ref PipelineSet pipelines)
        {
            if (pipelines.Triangles != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.Triangles, null);
            }

            if (pipelines.Lines != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.Lines, null);
            }

            if (pipelines.MultiplyTriangles != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.MultiplyTriangles, null);
            }

            if (pipelines.MultiplyLines != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.MultiplyLines, null);
            }

            if (pipelines.ScreenTriangles != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.ScreenTriangles, null);
            }

            if (pipelines.ScreenLines != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.ScreenLines, null);
            }

            if (pipelines.SourceAlphaDestinationAlphaTriangles != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.SourceAlphaDestinationAlphaTriangles, null);
            }

            if (pipelines.SourceAlphaDestinationAlphaLines != 0)
            {
                this.vk.VkDestroyPipeline(this.device, pipelines.SourceAlphaDestinationAlphaLines, null);
            }

            pipelines = default;
        }

        private void DestroyRenderEffectPipelines(Dictionary<(RenderEffectPass Pass, DrawMode Mode, int Colors), RenderEffectPipelineSet> pipelines)
        {
            foreach (RenderEffectPipelineSet pipeline in pipelines.Values)
            {
                if (pipeline.Triangles != 0)
                {
                    this.vk.VkDestroyPipeline(this.device, pipeline.Triangles, null);
                }

                if (pipeline.Lines != 0)
                {
                    this.vk.VkDestroyPipeline(this.device, pipeline.Lines, null);
                }
            }

            pipelines.Clear();
        }

        private void ReleaseCompletedFrameResources()
        {
            foreach (FrameResources frame in this.frameResources)
            {
                if (frame == null)
                {
                    continue;
                }

                foreach (VulkanBuffer buffer in frame.InFlightBuffers)
                {
                    DestroyBuffer(buffer);
                }

                frame.InFlightBuffers.Clear();
                foreach (DeferredTextureResources texture in frame.InFlightTextures)
                {
                    DestroyDeferredTexture(texture);
                }

                frame.InFlightTextures.Clear();
                ReleaseComputeActions(frame.ComputeReleases);
                frame.FenceSubmitted = false;
            }

            foreach (DeferredTextureResources texture in this.commandTexturesToRelease)
            {
                DestroyDeferredTexture(texture);
            }

            this.commandTexturesToRelease.Clear();
            ReleaseComputeActions(this.pendingComputeReleases);
        }

        private void LogSelectedDevice()
        {
            byte* properties = stackalloc byte[1024];
            new Span<byte>(properties, 1024).Clear();
            this.vk.VkGetPhysicalDeviceProperties(this.physicalDevice, properties);
            string deviceName = Marshal.PtrToStringUTF8((nint)(properties + 20), 256)?.TrimEnd('\0') ?? "Unknown";
            Debug.Log(DebugType.Info, $"[Vulkan] Initialized {deviceName}, swapchain={this.swapchainFormat}, present={this.swapchainPresentMode}, " + $"logical={BackBufferWidth}x{BackBufferHeight}, extent={this.swapchainExtent.Width}x{this.swapchainExtent.Height}, " + $"transform=0x{this.swapchainTransform:X}, images={this.swapchainImages.Length}, " + $"framesInFlight={this.frameResources.Length}.");
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            if (this.device != 0)
            {
                if (this.commandBufferOpen)
                {
                    try
                    {
                        SubmitAndWait();
                    }
                    catch
                    {
                    }
                }

                this.vk.VkDeviceWaitIdle(this.device);
                ReleaseCompletedFrameResources();
                this.computeDevice?.DisposeResources();
                if (this.computeDescriptorPool != 0)
                    this.vk.VkDestroyDescriptorPool(this.device, this.computeDescriptorPool, null);
                foreach (var frame in frameResources) if (frame != null) ReleaseUploadPage(frame);
                foreach (var mesh in this.ownedMeshes) mesh.Destroy();
                this.ownedMeshes.Clear();
                foreach (VulkanBuffer buffer in this.commandBuffersToRelease)
                {
                    DestroyBuffer(buffer);
                }

                this.commandBuffersToRelease.Clear();
                if (this.dynamicVertexBufferMapping != null)
                {
                    this.vk.VkUnmapMemory(this.device, this.dynamicVertexBuffer.Memory);
                    this.dynamicVertexBufferMapping = null;
                }

                DestroyBuffer(this.dynamicVertexBuffer);
                this.dynamicVertexBuffer = default;
                if (this.renderEffectConstantBufferMapping != null)
                {
                    this.vk.VkUnmapMemory(this.device, this.renderEffectConstantBuffer.Memory);
                    this.renderEffectConstantBufferMapping = null;
                }

                DestroyBuffer(this.renderEffectConstantBuffer);
                this.renderEffectConstantBuffer = default;
                DestroyBuffer(this.quadIndexBuffer);
                this.quadIndexBuffer = default;
                VulkanTexture[] textures = new VulkanTexture[this.ownedTextures.Count];
                this.ownedTextures.CopyTo(textures);
                foreach (VulkanTexture texture in textures)
                {
                    if (texture.Image == 0)
                    {
                        continue;
                    }

                    DestroyDeferredTexture(texture.MeshResources);
                    DestroyDeferredTexture(texture.MultisampleColor);
                    DestroyDeferredTexture(texture.MultisampleDepth);
                    if (texture.Framebuffer != 0)
                    {
                        this.vk.VkDestroyFramebuffer(this.device, texture.Framebuffer, null);
                    }

                    this.vk.VkDestroyImageView(this.device, texture.ImageView, null);
                    this.vk.VkDestroyImage(this.device, texture.Image, null);
                    this.vk.VkFreeMemory(this.device, texture.Memory, null);
                    texture.MarkDestroyed();
                }

                this.ownedTextures.Clear();
                DestroySwapchainResources();
                DestroyMeshPipelineResources();
                DestroyRenderEffectPipelines(this.targetRenderEffectPipelines);
                DestroyPipelines(ref this.targetPipelines);
                DestroyRenderEffectPipelines(this.multisampleEffectPipelines);
                DestroyPipelines(ref this.multisamplePipelines);
                if (this.multisampleRenderPass != 0) vk.VkDestroyRenderPass(device, this.multisampleRenderPass, null);
                foreach (var extra in multiTargetPasses) if (extra != 0) vk.VkDestroyRenderPass(device, extra, null);
                foreach (var effect in descriptorLayouts.Values)
                {
                    if (effect == null) continue;
                    vk.VkDestroyPipelineLayout(device, effect.Pipeline, null);
                    vk.VkDestroyDescriptorSetLayout(device, effect.Set, null);
                }
                descriptorLayouts.Clear();
                if (this.targetRenderPass != 0)
                {
                    this.vk.VkDestroyRenderPass(this.device, this.targetRenderPass, null);
                }

                if (this.targetClearRenderPass != 0)
                {
                    this.vk.VkDestroyRenderPass(this.device, this.targetClearRenderPass, null);
                }

                if (this.pipelineLayout != 0)
                {
                    this.vk.VkDestroyPipelineLayout(this.device, this.pipelineLayout, null);
                }

                if (this.descriptorPool != 0)
                {
                    this.vk.VkDestroyDescriptorPool(this.device, this.descriptorPool, null);
                }

                if (this.descriptorSetLayout != 0)
                {
                    this.vk.VkDestroyDescriptorSetLayout(this.device, this.descriptorSetLayout, null);
                }

                if (this.sampler != 0)
                {
                    this.vk.VkDestroySampler(this.device, this.sampler, null);
                }

                foreach (FrameResources frame in this.frameResources)
                {
                    if (frame == null)
                    {
                        continue;
                    }

                    if (frame.RenderFinishedSemaphore != 0)
                    {
                        this.vk.VkDestroySemaphore(this.device, frame.RenderFinishedSemaphore, null);
                    }

                    if (frame.ImageAvailableSemaphore != 0)
                    {
                        this.vk.VkDestroySemaphore(this.device, frame.ImageAvailableSemaphore, null);
                    }

                    if (frame.Fence != 0)
                    {
                        this.vk.VkDestroyFence(this.device, frame.Fence, null);
                    }

                    if (frame.CommandPool != 0)
                    {
                        this.vk.VkDestroyCommandPool(this.device, frame.CommandPool, null);
                    }
                }

                this.frameResources = [];
                this.vk.VkDestroyDevice(this.device, null);
                this.device = 0;
            }

            if (this.surface != 0 && this.instance != 0)
            {
                this.vk.VkDestroySurfaceKHR(this.instance, this.surface, null);
                this.surface = 0;
            }

            if (this.instance != 0)
            {
                this.vk.VkDestroyInstance(this.instance, null);
                this.instance = 0;
            }
        }

        private sealed class FrameResources
        {
            public readonly List<VulkanBuffer> InFlightBuffers = [];
            public readonly List<DeferredTextureResources> InFlightTextures = [];
            public readonly List<Action> ComputeReleases = [];
            public VulkanBuffer Upload;
            public ulong SkinDescriptor;
            public byte* UploadData;
            public int UploadUsed;
            public ulong CommandPool;
            public nint CommandBuffer;
            public ulong Fence;
            public ulong ImageAvailableSemaphore;
            public ulong RenderFinishedSemaphore;
            public bool FenceSubmitted;
        }

        internal readonly record struct DeferredTextureResources(ulong DescriptorSet, ulong Framebuffer, ulong ImageView, ulong Image, ulong Memory);
        private struct PendingDrawCommand
        {
            public RenderEffectPass RenderEffectPass;
            public Image[] Textures;
            public int RenderEffectParameterSnapshotIndex;
            public int FirstVertex;
            public int VertexCount;
            public VulkanPrimitiveType PrimitiveType;
            public VulkanTexture Texture;
            public int DrawMode;
            public bool ScissorEnabled;
            public Rect ScissorRect;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private readonly struct VulkanVertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly byte R;
            public readonly byte G;
            public readonly byte B;
            public readonly byte A;
            public VulkanVertex(float x, float y, float u, float v, byte r, byte g, byte b, byte a)
            {
                this.X = x;
                this.Y = y;
                this.U = u;
                this.V = v;
                this.R = r;
                this.G = g;
                this.B = b;
                this.A = a;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BatchPushConstants
        {
            public int UseTexture;
        }

        private readonly record struct VertexColor(byte R, byte G, byte B, byte A);
        private readonly record struct TextureRegion(float OffsetX, float OffsetY, float ScaleX, float ScaleY, float TexelX, float TexelY, float FlipY);
        private readonly record struct FloatColor(float R, float G, float B, float A);
        private struct PipelineSet
        {
            public ulong Triangles;
            public ulong Lines;
            public ulong MultiplyTriangles;
            public ulong MultiplyLines;
            public ulong ScreenTriangles;
            public ulong ScreenLines;
            public ulong SourceAlphaDestinationAlphaTriangles;
            public ulong SourceAlphaDestinationAlphaLines;
        }
        private readonly record struct RenderEffectPipelineSet(ulong Triangles, ulong Lines);
        private readonly record struct VulkanBuffer(ulong Buffer, ulong Memory, ulong Size, VkMemoryPropertyFlags MemoryFlags)
        {
            public bool IsHostCoherent => (MemoryFlags & VkMemoryPropertyFlags.HostCoherent) != 0;
        }

        internal readonly record struct VulkanUploadFormat(uint SourceFormat, string Name, VkFormat Format, int SourceBytesPerPixel, bool IsCompressed, int BlockWidth, int BlockHeight, int BytesPerBlock)
        {
            public int GetTextureWidth(int width)
            {
                return IsCompressed ? Math.Max(GetMinimumBlockColumns() * BlockWidth, width) : width;
            }

            public int GetTextureHeight(int height)
            {
                return IsCompressed ? Math.Max(GetMinimumBlockRows() * BlockHeight, height) : height;
            }

            public int GetRowByteCount(int width)
            {
                return IsCompressed ? checked(Math.Max(GetMinimumBlockColumns(), (width + BlockWidth - 1) / BlockWidth) * BytesPerBlock) : checked(width * SourceBytesPerPixel);
            }

            public int GetRowCount(int height)
            {
                return IsCompressed ? Math.Max(GetMinimumBlockRows(), (height + BlockHeight - 1) / BlockHeight) : height;
            }

            private int GetMinimumBlockColumns()
            {
                if (SourceFormat == uint.MaxValue) return Assets.AssetTextureCodec.IsPvrtc1(Name) ? 2 : 1;
                return RawTextureFormats.TryGetInfo(SourceFormat, out RawTextureFormatInfo info) ? Math.Max(1, checked((int)info.MinimumBlockColumns)) : 1;
            }

            private int GetMinimumBlockRows()
            {
                if (SourceFormat == uint.MaxValue) return Assets.AssetTextureCodec.IsPvrtc1(Name) ? 2 : 1;
                return RawTextureFormats.TryGetInfo(SourceFormat, out RawTextureFormatInfo info) ? Math.Max(1, checked((int)info.MinimumBlockRows)) : 1;
            }
        }

        internal sealed class VulkanTexture : IDisposable
        {
            internal DeferredTextureResources MeshResources;
            internal VulkanGraphicsDriver Owner => this.driver;
            private readonly VulkanGraphicsDriver driver;
            public VulkanTexture(VulkanGraphicsDriver driver, ulong image, ulong memory, ulong imageView, ulong framebuffer, ulong descriptorSet, int width, int height, bool isRenderTarget, VulkanUploadFormat uploadFormat)
            {
                this.driver = driver;
                Image = image;
                Memory = memory;
                ImageView = imageView;
                Framebuffer = framebuffer;
                DescriptorSet = descriptorSet;
                Width = width;
                Height = height;
                IsRenderTarget = isRenderTarget;
                UploadFormat = uploadFormat;
                Format = uploadFormat.Format;
                Layout = VkImageLayout.Undefined;
            }

            public ulong Image { get; private set; }
            public ulong Memory { get; private set; }
            public ulong ImageView { get; private set; }
            public ulong Framebuffer { get; private set; }
            public ulong DescriptorSet { get; private set; }
            public int Width { get; }
            public int Height { get; }
            public bool IsRenderTarget { get; }
            public bool IsStorage { get; init; }
            public DeferredTextureResources MultisampleColor;
            public DeferredTextureResources MultisampleDepth;
            public bool HasMultisample => MultisampleColor.Image != 0;
            public bool MultisampleAttachmentsInitialized;
            public bool MultisampleDepthInitialized;
            public VkFormat Format { get; }
            public int MipCount { get; init; } = 1;
            public VulkanUploadFormat UploadFormat { get; }
            public VkImageLayout Layout { get; set; }
            public bool IsDisposed => Image == 0;

            public void Dispose()
            {
                if (!IsDisposed)
                {
                    this.driver.DeleteTexture(this);
                }
            }

            public void MarkDestroyed()
            {
                MeshResources = default;
                MultisampleColor = default;
                MultisampleDepth = default;
                Image = 0;
                Memory = 0;
                ImageView = 0;
                Framebuffer = 0;
                DescriptorSet = 0;
            }
        }

        internal sealed class VulkanDeviceImage : DeviceImage
        {
            private readonly VulkanGraphicsDriver driver;
            private readonly bool ownsTexture;
            public VulkanDeviceImage(VulkanGraphicsDriver driver, VulkanTexture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (texture.HasMultisample)
                    this.ActualSampleCount = this.RequestedSampleCount = IMultisampleRenderTargetDriver.SampleCount;
                SetNativeData(texture, !ownsTexture);
                this.S = s;
                this.T = t;
                this.Width = width;
                this.Height = height;
                this.ActualWidth = texture.Width;
                this.ActualHeight = texture.Height;
                this.MaxS = Math.Min(texture.Width, s + width);
                this.MaxT = Math.Min(texture.Height, t + height);
            }

            public VulkanTexture Texture { get; private set; }
            internal bool OwnsTexture => this.ownsTexture;
            public override bool IsDisposed => Texture == null || Texture.IsDisposed;
            public override int TextureWidth => Texture?.Width ?? this.ActualWidth;
            public override int TextureHeight => Texture?.Height ?? this.ActualHeight;

            public override Image GetRenderSource()
            {
                return this;
            }

            protected override bool EnsureBitsForLock()
            {
                if (this.Bits != null)
                {
                    return true;
                }

                if (Texture == null || Texture.IsDisposed)
                {
                    return base.EnsureBitsForLock();
                }

                byte[] rgba = this.driver.ReadTextureData(Texture);
                this.Bits = ConvertRgbaToPackedArgb(rgba, Texture.Width, Texture.Height);
                this.ActualWidth = Texture.Width;
                this.ActualHeight = Texture.Height;
                this.HasAlpha = false;
                this.HasTrans = false;
                foreach (int pixel in this.Bits)
                {
                    if (((uint)pixel >> 24) < 255)
                    {
                        this.HasAlpha = true;
                        this.HasTrans = true;
                        break;
                    }
                }

                return true;
            }

            public override void Unlock()
            {
                bool upload = this.LockCount == 1 && this.Bits != null && Texture != null && !Texture.IsDisposed;
                base.Unlock();
                if (!upload)
                {
                    return;
                }

                byte[] rgba = ConvertPackedArgbToRgba(this.Bits, Texture.Width, Texture.Height);
                this.driver.UploadTextureData(Texture, 0, 0, Texture.Width, Texture.Height, rgba);
                SetNativeData(Texture, this.NativeDataExplicit);
            }

            public override void FillRect(Rect rect, Color color, int drawMode)
            {
                this.driver.RenderDevice.FillRect(rect, color, drawMode);
            }

            public override void ClearRect(Rect rect)
            {
                this.driver.RenderDevice.ClearRect(rect);
            }

            public override void Blt(Image image, int x, int y, Rect source, Color color, int drawMode)
            {
                this.driver.RenderDevice.Blt(image, x, y, source, color, drawMode);
            }

            public override void BltF(Image image, float x, float y, Rect source, Rect clip, Color color, int drawMode)
            {
                this.driver.RenderDevice.BltF(image, x, y, source, clip, color, drawMode);
            }

            public override void BltRotated(Image image, float x, float y, Rect source, Rect clip, Color color, int drawMode, double rotation, float rotationCenterX, float rotationCenterY)
            {
                this.driver.RenderDevice.BltRotated(image, x, y, source, clip, color, drawMode, rotation, rotationCenterX, rotationCenterY);
            }

            public override void StretchBlt(Image image, Rect destination, Rect source, Rect clip, Color color, int drawMode, bool fastStretch)
            {
                this.driver.RenderDevice.BltStretched(image, destination, source, clip, color, drawMode, fastStretch, false);
            }

            public override void BltMirror(Image image, int x, int y, Rect source, Color color, int drawMode)
            {
                this.driver.RenderDevice.BltMirror(image, x, y, source, color, drawMode);
            }

            public override void StretchBltMirror(Image image, Rect destination, Rect source, Rect clip, Color color, int drawMode, bool fastStretch)
            {
                this.driver.RenderDevice.BltStretched(image, destination, source, clip, color, drawMode, fastStretch, true);
            }

            public override void BltMatrix(Image image, float x, float y, ref Transform2D matrix, Rect clip, Color color, int drawMode, Rect source, bool blend)
            {
                this.driver.RenderDevice.BltMatrix(image, x, y, ref matrix, clip, color, drawMode, source, blend);
            }

            public override void BltTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int triangleCount, Rect clip, Color color, int drawMode, float tx, float ty, bool blend)
            {
                this.driver.RenderDevice.BltTriangles(texture, vertices, triangleCount, clip, color, drawMode, tx, ty, blend);
            }

            public override void Dispose()
            {
                if (this.ownsTexture)
                {
                    Texture?.Dispose();
                }

                Texture = null;
                SetNativeData(null, this.NativeDataExplicit);
                base.Dispose();
            }
        }
    }
}
