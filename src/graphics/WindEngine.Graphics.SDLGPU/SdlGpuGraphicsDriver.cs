using WindEngine.App;
using SDL;
using static SDL.SDL3;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Textures;

namespace WindEngine.Graphics.SDLGPU
{
    /// <summary>The host owns the SDL_Window and calls Present on its window thread.</summary>
    public sealed unsafe partial class SdlGpuGraphicsDriver : GraphicsImageAccess, IPresentationBackend, IGraphicsDriver, IAssetTextureDriver, IMultisampleRenderTargetDriver, IGraphicsBudgetSource
    {
        private readonly IGraphicsDriverHost host;
        private readonly SDL_Window* window;
        private readonly SdlGpuRenderDevice renderer;
        private readonly SdlGpuPipelines pipelines;
        private readonly SDL_GPUSampler* sampler;
        private readonly SDL_GPUSampler* meshSampler;
        private readonly HashSet<SdlGpuImage> images = [];
        private SDL_GPUCommandBuffer* commands;
        private SdlGpuImage screen;
        private bool claimed;
        private bool disposed;

        internal SdlGpuShaders Shaders => pipelines.Shaders;
        internal void CollectEffectPrograms() => pipelines.CollectEffectPrograms();
        internal SDL_GPUDevice* Device { get; }
        internal SDL_GPUCommandBuffer* Commands
        {
            get
            {
                CheckThread();
                if (commands == null)
                {
                    commands = SDL_AcquireGPUCommandBuffer(Device);
                    if (commands == null)
                    {
                        throw Error("acquire command buffer");
                    }
                }
                return commands;
            }
        }

        public SdlGpuGraphicsDriver(IGraphicsDriverHost host, GraphicsBackend backend = GraphicsBackend.Auto, bool debug = false)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            CheckThread();
            window = (SDL_Window*)host.WindowHandle;
            if (window == null)
            {
                throw new ArgumentException("Expected a live SDL3 window.", nameof(host));
            }

            string driver = backend switch
            {
                GraphicsBackend.Auto or GraphicsBackend.SDLGPU => null,
                GraphicsBackend.Direct3D12 when OperatingSystem.IsWindows() => "direct3d12",
                GraphicsBackend.Metal when OperatingSystem.IsMacOS() => "metal",
                GraphicsBackend.Vulkan => "vulkan",
                _ => throw new NotSupportedException($"SDL GPU cannot use {backend} on this system.")
            };

            SDL_GPUShaderFormat formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
            if (OperatingSystem.IsWindows())
            {
                formats |= SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;
            }

            if (OperatingSystem.IsMacOS())
            {
                formats |= SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;
            }

            Device = driver == null ? SDL_CreateGPUDevice(formats, debug, (byte*)null) : SDL_CreateGPUDevice(formats, debug, driver);
            if (Device == null)
            {
                throw Error("create device");
            }

            try
            {
                Name = $"SDL GPU ({SDL_GetGPUDeviceDriver(Device)})";
                claimed = SDL_ClaimWindowForGPUDevice(Device, window);
                if (!claimed)
                {
                    throw Error("claim window");
                }

                if (Configure(PresentMode.PlatformDefault).Control == PresentationControl.Rejected)
                    throw Error("set present mode");

                SetPreferredBackBufferSize(BackBufferWidth, BackBufferHeight);
                sampler = CreateSampler(false);
                meshSampler = CreateSampler(true);
                pipelines = new SdlGpuPipelines(Device);
                renderer = new SdlGpuRenderDevice(this);
                ComputeDevice = new SdlGpuComputeDevice(this);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public string Name { get; }
        public RenderDevice RenderDevice => renderer;
        public RenderContext? Context => renderer.Context;
        public ComputeDevice ComputeDevice { get; }
        public int BackBufferWidth => host.BackBufferWidth;
        public int BackBufferHeight => host.BackBufferHeight;
        public int DisplayWidth => host.DisplayWidth;
        public int DisplayHeight => host.DisplayHeight;
        public bool CanToggleFullScreen => host.CanToggleFullScreen;
        public bool IsFullScreen => host.IsFullScreen;
        public int PreferredBackBufferWidth { get; private set; }
        public int PreferredBackBufferHeight { get; private set; }
        public int ViewportWidth => renderer.CurrentTargets.Image?.Width ?? BackBufferWidth;
        public int ViewportHeight => renderer.CurrentTargets.Image?.Height ?? BackBufferHeight;
        public int MaxColorTargets => 4;
        public bool SupportsRenderEffects => true;
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes) =>
            GraphicsBudgetEstimate.FromSystemMemory((long)SDL_GetSystemRAM() * GraphicsBudgetEstimate.MiB);
        internal bool IsRenderThread => host.IsRenderThread;
        protected internal override bool IsDisposed => disposed;
        internal static InvalidOperationException Error(string operation) => new($"SDL GPU failed to {operation}: {SDL_GetError()}");

        private void CheckThread()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!host.IsRenderThread)
            {
                throw new InvalidOperationException("Use the SDL window thread for rendering.");
            }
        }

        public void SetPreferredBackBufferSize(int width, int height)
        {
            PreferredBackBufferWidth = Math.Max(1, width);
            PreferredBackBufferHeight = Math.Max(1, height);
        }

        public void SetFullScreen(bool isFullScreen) => host.SetFullScreen(isFullScreen);
        public void ToggleFullScreen() => host.ToggleFullScreen();
        public void SetHardwareModeSwitch(bool hardwareModeSwitch) { }
        public void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations) { }
        public void ApplyScreenChanges()
        {
            if (!IsFullScreen)
            {
                host.SetPreferredWindowSize(PreferredBackBufferWidth, PreferredBackBufferHeight);
            }
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            CheckThread();
            renderer.Begin(transform);
            Context.SpriteBatchBegan = true;
        }

        public void EndFrame()
        {
            FlushDraws();
            Context.SpriteBatchBegan = false;
        }

        public void FlushDraws() => renderer.Flush();

        // Keep the screen available across transfers and partial submissions. Acquire a swapchain
        // texture only for the final blit, which also handles resize races and occlusion.
        private SdlGpuImage Target(int slot)
        {
            if (!renderer.CurrentTargets.IsScreen)
            {
                return (SdlGpuImage)renderer.CurrentTargets.GetTarget(slot);
            }

            if (screen == null || screen.Width != BackBufferWidth || screen.Height != BackBufferHeight)
            {
                screen?.Dispose();
                screen = (SdlGpuImage)CreateRenderTarget(BackBufferWidth, BackBufferHeight);
            }
            return screen;
        }

        internal SDL_GPURenderPass* BeginPass(SDL_FColor? clear = null, bool depth = false, float? clearDepth = null)
        {
            int count = renderer.CurrentTargets.TargetCount;
            SDL_GPUColorTargetInfo* colors = stackalloc SDL_GPUColorTargetInfo[count];
            for (int i = 0; i < count; i++)
            {
                SdlGpuImage image = Target(i);
                ObjectDisposedException.ThrowIf(!images.Contains(image), image);
                bool resolve = image.Multisample != null;
                colors[i] = new()
                {
                    texture = resolve ? image.Multisample : image.Texture,
                    resolve_texture = resolve ? image.Texture : null,
                    clear_color = clear.GetValueOrDefault(),
                    load_op = clear.HasValue || !image.Initialized ? SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR : SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD,
                    store_op = resolve ? SDL_GPUStoreOp.SDL_GPU_STOREOP_RESOLVE_AND_STORE : SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE
                };
                image.Initialized = true;
            }
            SDL_GPUDepthStencilTargetInfo depthInfo = default;
            if (depth)
            {
                SdlGpuImage image = Target(0);
                if (image.Depth == null)
                {
                    image.Depth = CreateTexture(image.Width, image.Height, DepthFormat, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET, image.Samples);
                    clearDepth ??= 1;
                }
                depthInfo.texture = image.Depth;
                depthInfo.clear_depth = clearDepth ?? 1;
                depthInfo.load_op = clearDepth.HasValue ? SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR : SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD;
                depthInfo.store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE;
            }
            SDL_GPURenderPass* pass = SDL_BeginGPURenderPass(Commands, colors, (uint)count, depth ? &depthInfo : null);
            if (pass == null)
            {
                throw Error("begin render pass");
            }

            return pass;
        }

        internal SDL_GPUGraphicsPipeline* Pipeline(SdlGpuLayout layout, int mode, RenderEffectPass effect = null)
            => pipelines.Get(layout, mode, renderer.CurrentTargets.TargetCount, Target(0).Samples, effect);

        internal SDL_GPUTextureSamplerBinding Sample(Image image, bool mesh = false)
        {
            image ??= Context.WhiteImage;
            var source = (SdlGpuImage)RequireDevice(image);
            if (renderer.CurrentTargets.ContainsTarget(source))
            {
                throw new InvalidOperationException("Cannot sample an active target.");
            }

            return new() { texture = source.Texture, sampler = mesh ? meshSampler : sampler };
        }

        private SDL_GPUSampler* CreateSampler(bool repeat)
        {
            SDL_GPUSamplerAddressMode mode = repeat ? SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_REPEAT :
                SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE;
            SDL_GPUSamplerCreateInfo info = new()
            {
                min_filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                mag_filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR,
                mipmap_mode = SDL_GPUSamplerMipmapMode.SDL_GPU_SAMPLERMIPMAPMODE_LINEAR,
                address_mode_u = mode,
                address_mode_v = mode,
                address_mode_w = mode,
                max_lod = 1000
            };
            SDL_GPUSampler* result = SDL_CreateGPUSampler(Device, &info);
            if (result == null)
            {
                throw Error("create sampler");
            }

            return result;
        }

        private PresentMode activeMode = PresentMode.Synced;
        PresentationSupport IPresentationBackend.ApplyPresentation(PresentMode mode) => Configure(mode);

        private PresentationSupport Configure(PresentMode mode)
        {
            CheckThread();
            if (mode == PresentMode.PlatformDefault)
                mode = host.VerticalSync ? PresentMode.Synced : PresentMode.Immediate;
            PresentModes available = PresentModes.Synced;
            if (SDL_WindowSupportsGPUPresentMode(Device, window, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE))
                available |= PresentModes.Immediate;
            if (SDL_WindowSupportsGPUPresentMode(Device, window, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX))
                available |= PresentModes.Mailbox;
            var selected = PresentationSupport.Choose(mode, available);
            if (selected != activeMode)
            {
                if (commands != null) Submit();
                var native = selected switch
                {
                    PresentMode.Immediate => SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE,
                    PresentMode.Mailbox => SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX,
                    _ => SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC
                };
                if (!SDL_SetGPUSwapchainParameters(Device, window, SDL_GPUSwapchainComposition.SDL_GPU_SWAPCHAINCOMPOSITION_SDR, native))
                    return PresentationSupport.Selected(activeMode, available, PresentationControl.Rejected) with
                    { Reason = "SDL_SetGPUSwapchainParameters failed." };
                activeMode = selected;
            }
            return PresentationSupport.Selected(activeMode, available);
        }

        public void Present()
        {
            FlushDraws();
            SDL_GPUTexture* output;
            uint width, height;
            if (!SDL_WaitAndAcquireGPUSwapchainTexture(Commands, window, &output, &width, &height))
            {
                throw Error("acquire swapchain");
            }

            if (output != null && screen != null && screen.Initialized)
            {
                SDL_GPUBlitInfo blit = new()
                {
                    source = new() { texture = screen.Texture, w = (uint)screen.Width, h = (uint)screen.Height },
                    destination = new() { texture = output, w = width, h = height },
                    load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE,
                    filter = SDL_GPUFilter.SDL_GPU_FILTER_LINEAR
                };
                SDL_BlitGPUTexture(commands, &blit);
            }
            Submit();
        }

        /// <summary>Submit pending work when the window cannot be presented, e.g. while minimized.</summary>
        public void Submit()
        {
            CheckThread();
            FlushDraws();
            if (commands == null)
            {
                return;
            }

            SDL_GPUCommandBuffer* submit = commands;
            commands = null;
            if (!SDL_SubmitGPUCommandBuffer(submit))
            {
                throw Error("submit frame");
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            CheckThread();
            disposed = true;
            if (commands != null)
            {
                SDL_CancelGPUCommandBuffer(commands);
            }

            SDL_WaitForGPUIdle(Device);
            ComputeDevice?.DisposeResources();
            foreach (SdlGpuImage image in images.ToArray())
            {
                image.Dispose();
            }

            foreach (SdlGpuMesh mesh in meshes.ToArray())
            {
                mesh.Dispose();
            }

            if (instanceBuffer != null)
            {
                SDL_ReleaseGPUBuffer(Device, instanceBuffer);
            }

            if (uploadBuffer != null)
            {
                SDL_ReleaseGPUTransferBuffer(Device, uploadBuffer);
            }

            renderer?.Dispose();
            pipelines?.Dispose();
            if (sampler != null)
            {
                SDL_ReleaseGPUSampler(Device, sampler);
            }

            if (meshSampler != null)
            {
                SDL_ReleaseGPUSampler(Device, meshSampler);
            }

            if (claimed)
            {
                SDL_ReleaseWindowFromGPUDevice(Device, window);
            }

            SDL_DestroyGPUDevice(Device);
        }
    }
}
