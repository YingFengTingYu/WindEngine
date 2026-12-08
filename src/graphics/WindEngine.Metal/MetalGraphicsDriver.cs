namespace WindEngine
{
    using CoreAnimation;
    using Foundation;
    using Metal;
    using MetalKit;
    using WindEngine;
    using System.Runtime.InteropServices;
    using System.Text.RegularExpressions;
    using System.Runtime.CompilerServices;
    using Stopwatch = System.Diagnostics.Stopwatch;

    internal enum MetalPrimitiveKind
    {
        IndexedQuads,
        Triangles,
        Lines
    }

    [Flags]
    internal enum MetalBatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe sealed partial class MetalGraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IDynamicMeshDevice, IMultisampleRenderTargetDriver
    {
        public RenderContext Context => RenderDevice.Context;

        private const int MaxVertices = 16384;
        private const int VertexUploadFrameCount = 4;
        private const int DefaultVertexUploadBufferBytes = 4 * 1024 * 1024;
        private const int VertexUploadAlignment = 256;
        private const int DefaultFrameStatsInterval = 120;
        private const string FrameStatsEnvironmentVariable = "WINDENGINE_METAL_FRAME_STATS";
        private enum MetalFlushReason
        {
            Other,
            Present,
            EndFrame,
            DrawBoundary,
            TextureUpload,
            TextureReadback,
            ContextSwitch,
            Clear,
            StateChange,
            Capacity
        }

        private readonly IMetalGraphicsHost host;
        private readonly IMTLDevice device;
        private readonly IMTLCommandQueue commandQueue;
        private readonly MetalVertex[] vertices = new MetalVertex[MaxVertices];
        private PendingDrawCommand[] pendingDrawCommands = new PendingDrawCommand[1024];
        private RenderEffectParameterSnapshot[] renderEffectParameterSnapshots = new RenderEffectParameterSnapshot[16];
        private readonly Dictionary<(RenderEffectPass Pass, DrawMode Mode, int Targets, nuint Samples), IMTLRenderPipelineState> renderEffectPipelines = [];
        private readonly List<IMTLBuffer>[] vertexUploadBuffers = new List<IMTLBuffer>[VertexUploadFrameCount];
        private readonly ManualResetEventSlim[] vertexUploadFrameReady = new ManualResetEventSlim[VertexUploadFrameCount];
        private readonly Action<IMTLCommandBuffer>[] vertexUploadCompletionHandlers = new Action<IMTLCommandBuffer>[VertexUploadFrameCount];
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, int Width, int Height), byte[]> cursorCache = [];
        private readonly IMTLRenderPipelineState blendPipeline;
        private readonly IMTLRenderPipelineState multiplyPipeline;
        private readonly IMTLRenderPipelineState screenPipeline;
        private readonly IMTLRenderPipelineState sourceAlphaDestinationAlphaPipeline;
        private readonly IMTLRenderPipelineState replacePipeline;
        private readonly IMTLSamplerState samplerState;
        private readonly IMTLBuffer quadIndexBuffer;
        private readonly int frameStatsInterval;
        private readonly MetalFrameTimingCollector? timingCollector;
        private IMTLCommandBuffer? commandBuffer;
        private IMTLRenderCommandEncoder? encoder;
        private MTKView? drawableView;
        private IMTLDrawable? drawable;
        private IMTLTexture? drawableTexture;
        private bool drawableAcquireAttempted;
        private IMTLRenderPipelineState? appliedPipelineState;
        private IMTLTexture? appliedFragmentTexture;
        private IMTLSamplerState? appliedFragmentSampler;
        private bool appliedScissorValid;
        private MTLScissorRect appliedScissorRect;
        private readonly RenderConstantCache[] vertexConstantCaches = [new(), new(), new(), new(), new()];
        private readonly RenderConstantCache[] fragmentConstantCaches = [new(), new(), new()];
        private MetalTexture? currentTexture;
        private MetalTexture? whitePixel;
        private MetalDeviceImage? whitePixelImage;
        private MetalPrimitiveKind currentPrimitiveKind = MetalPrimitiveKind.IndexedQuads;
        private int currentDrawMode;
        private HRenderContext currentContext = HRenderContext.Screen;
        private RenderEffectPass? activeRenderEffectPass;
        private Image[] effectTextures = [];
        private int encoderColorCount;
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        private bool currentAdditive;
        private bool currentReplace;
        private bool currentScissorEnabled;
        private Rect currentScissorRect;
        private bool screenPassHasLoaded;
        private float currentOffsetX;
        private float currentOffsetY;
        private Transform2D? currentTransform;
        private ulong currentTransformStackVersion;
        private bool cachedBatchClipValid;
        private Rect cachedBatchClipSource;
        private Rect cachedBatchDeviceClip;
        private Image? cachedBatchClipTarget;
        private int currentTargetWidth = 1;
        private int currentTargetHeight = 1;
        private bool currentScreenScaleEnabled;
        private float currentScreenScaleRatioX = 1f;
        private float currentScreenScaleRatioY = 1f;
        private float currentScreenTranslationX;
        private float currentScreenTranslationY;
        private int lastVertexUploadFrameIndex = -1;
        private long vertexUploadGeneration;
        private int vertexUploadFrameIndex = -1;
        private int vertexUploadBufferIndex;
        private int vertexUploadOffset;
        private int vertexCount;
        private int batchStartVertex;
        private int pendingDrawCommandCount;
        private int renderEffectParameterSnapshotCount;
        private long frameNumber;
        private MetalFrameStats frameStats;
        private long frameCpuStartTimestamp;
        private long previousFrameStartTimestamp;
        private double frameIntervalMilliseconds;
        private double drawableAcquireMilliseconds;
        private double tickMilliseconds;
        private double renderMilliseconds;
        private int frameTickCalls;
        private bool disposed;
        public MetalGraphicsDriver(IMetalGraphicsHost host, IMTLDevice device)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.device = device ?? throw new ArgumentNullException(nameof(device));
            this.commandQueue = device.CreateCommandQueue() ?? throw new InvalidOperationException("Metal failed to create a command queue.");
            for (int i = 0; i < this.vertexUploadBuffers.Length; i++)
            {
                this.vertexUploadBuffers[i] = [];
                this.vertexUploadFrameReady[i] = new ManualResetEventSlim(true);
                int frameIndex = i;
                this.vertexUploadCompletionHandlers[i] = _ => this.vertexUploadFrameReady[frameIndex].Set();
            }

            this.blendPipeline = CreatePipelineState(true);
            this.multiplyPipeline = CreatePipelineState(true, DrawMode.Multiply);
            this.screenPipeline = CreatePipelineState(true, DrawMode.Screen);
            this.sourceAlphaDestinationAlphaPipeline = CreatePipelineState(true, DrawMode.SourceAlphaDestinationAlpha);
            this.replacePipeline = CreatePipelineState(false);
            this.samplerState = CreateSamplerState();
            this.quadIndexBuffer = CreateQuadIndexBuffer();
            this.frameStatsInterval = GetFrameStatsInterval();
            this.timingCollector = MetalFrameTimingCollector.CreateFromEnvironment();
            RenderDevice = new MetalRenderDevice(this);
        }

        public RenderDevice RenderDevice { get; }
        public object NativeSpriteBatch => this;
        public object NativeGraphicsDevice => this.device;
        public int BackBufferWidth => this.host.DrawableWidth;
        public int BackBufferHeight => this.host.DrawableHeight;
        public int DisplayWidth => this.host.DisplayWidth;
        public int DisplayHeight => this.host.DisplayHeight;
        public bool CanToggleFullScreen => this.host.CanToggleFullScreen;
        public bool IsFullScreen => this.host.IsFullScreen;
        public int PreferredBackBufferWidth { get; private set; } = 800;
        public int PreferredBackBufferHeight { get; private set; } = 600;
        public int ViewportWidth => GetCurrentTargetWidth();
        public int ViewportHeight => GetCurrentTargetHeight();
        public int MaxColorTargets => 4;
        public bool SupportsRenderEffects => true;
        public bool TimingStatsEnabled => this.timingCollector != null;
        private bool IsScreenTarget => this.currentContext.IsScreen;

        public void BeginDrawableFrame(MTKView view)
        {
            if (this.disposed)
            {
                return;
            }

            long frameStartTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
            this.frameCpuStartTimestamp = frameStartTimestamp;
            this.frameIntervalMilliseconds = this.previousFrameStartTimestamp == 0 ? 0.0 : GetElapsedMilliseconds(this.previousFrameStartTimestamp, frameStartTimestamp);
            this.previousFrameStartTimestamp = frameStartTimestamp;
            ReleaseUnsubmittedVertexUploadFrame();
            EndEncoder();
            this.commandBuffer?.Dispose();
            this.drawableTexture?.Dispose();
            this.drawable?.Dispose();
            this.drawableView = view;
            this.drawable = null;
            this.drawableTexture = null;
            this.drawableAcquireAttempted = false;
            this.drawableAcquireMilliseconds = 0.0;
            this.commandBuffer = null;
            this.encoder = null;
            this.vertexUploadFrameIndex = -1;
            this.vertexUploadBufferIndex = 0;
            this.vertexUploadOffset = 0;
            this.screenPassHasLoaded = false;
            this.currentContext = HRenderContext.Screen;
            this.currentTexture = null;
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            this.currentScissorEnabled = false;
            this.currentReplace = false;
            RefreshCurrentTargetMetrics();
            this.vertexCount = 0;
            this.batchStartVertex = 0;
            if (this.pendingDrawCommandCount > 0)
            {
                Array.Clear(this.pendingDrawCommands, 0, this.pendingDrawCommandCount);
                this.pendingDrawCommandCount = 0;
            }

            this.renderEffectParameterSnapshotCount = 0;
            BeginFrameStats();
        }

        public void RecordCpuPhaseTimings(int tickCalls, double tickMs, double renderMs)
        {
            this.frameTickCalls = tickCalls;
            this.tickMilliseconds = tickMs;
            this.renderMilliseconds = renderMs;
        }

        public void Present()
        {
            long presentStartTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
            Flush(MetalFlushReason.Present);
            SubmitPendingDraws();
            EndEncoder();
            long finalEncodeEndTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
            double presentDrawableMs = 0.0;
            double commitMs = 0.0;
            IMTLCommandBuffer? submittedCommandBuffer = this.commandBuffer;
            IMTLDrawable? submittedDrawable = this.drawable;
            IMTLTexture? submittedDrawableTexture = this.drawableTexture;
            int submittedUploadFrameIndex = this.vertexUploadFrameIndex;
            bool commandBufferCommitted = false;
            try
            {
                if (submittedCommandBuffer != null)
                {
                    long presentDrawableStartTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
                    if (submittedDrawable != null)
                    {
                        submittedCommandBuffer.PresentDrawable(submittedDrawable);
                    }

                    long presentDrawableEndTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
                    if (submittedUploadFrameIndex >= 0)
                    {
                        submittedCommandBuffer.AddCompletedHandler(this.vertexUploadCompletionHandlers[submittedUploadFrameIndex]);
                    }

                    submittedCommandBuffer.Commit();
                    commandBufferCommitted = true;
                    long commitEndTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
                    if (this.timingCollector != null)
                    {
                        presentDrawableMs = GetElapsedMilliseconds(presentDrawableStartTimestamp, presentDrawableEndTimestamp);
                        commitMs = GetElapsedMilliseconds(presentDrawableEndTimestamp, commitEndTimestamp);
                    }
                }
            }
            finally
            {
                if (!commandBufferCommitted && submittedUploadFrameIndex >= 0)
                {
                    this.vertexUploadFrameReady[submittedUploadFrameIndex].Set();
                }

                this.vertexUploadFrameIndex = -1;
                this.commandBuffer = null;
                this.drawableView = null;
                this.drawable = null;
                this.drawableTexture = null;
                submittedDrawableTexture?.Dispose();
                submittedDrawable?.Dispose();
                submittedCommandBuffer?.Dispose();
            }

            LogFrameStatsIfNeeded();
            if (this.timingCollector != null)
            {
                long presentEndTimestamp = Stopwatch.GetTimestamp();
                this.timingCollector.Record(this.frameTickCalls, this.tickMilliseconds, this.renderMilliseconds, this.drawableAcquireMilliseconds, GetElapsedMilliseconds(presentStartTimestamp, finalEncodeEndTimestamp), presentDrawableMs, commitMs, GetElapsedMilliseconds(presentStartTimestamp, presentEndTimestamp), GetElapsedMilliseconds(this.frameCpuStartTimestamp, presentEndTimestamp), this.frameIntervalMilliseconds);
            }
        }

        public static double GetElapsedMilliseconds(long startTimestamp, long endTimestamp)
        {
            return (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency;
        }

        public void DrawableSizeWillChange()
        {
            if (IsScreenTarget)
            {
                Flush(MetalFlushReason.DrawBoundary);
                SubmitPendingDraws();
                EndEncoder();
            }
        }

        internal void InvokeOnMainThread(Action action)
        {
            this.host.InvokeOnMainThread(action);
        }

        internal T InvokeOnMainThread<T>(Func<T> action)
        {
            return this.host.InvokeOnMainThread(action);
        }

        private readonly Dictionary<(MTLPixelFormat Format, bool RectangularPvrtc), bool> assetFormats = new();

        private static MTLPixelFormat AssetFormat(string encoding) => encoding switch
        {
            "rgba8888" => MTLPixelFormat.RGBA8Unorm, "bgra8888" => MTLPixelFormat.BGRA8Unorm,
            "rgba4444" => MTLPixelFormat.ABGR4Unorm,
            "rgba5551" => MTLPixelFormat.A1BGR5Unorm,
            "rgb565" => MTLPixelFormat.B5G6R5Unorm,
            "etc1" or "etc2-rgb" => MTLPixelFormat.ETC2_RGB8,
            "etc2-rgba1" => MTLPixelFormat.ETC2_RGB8A1,
            "etc2-rgba" => MTLPixelFormat.EAC_RGBA8,
            "pvrtc1-4" => MTLPixelFormat.PVRTC_RGBA_4BPP,
            "pvrtc1-2-rgba" => MTLPixelFormat.PVRTC_RGBA_2BPP,
            "pvrtc1-2-rgb" => MTLPixelFormat.PVRTC_RGB_2BPP,
            "pvrtc1-4-rgb" => MTLPixelFormat.PVRTC_RGB_4BPP,
            "bc2" => (MTLPixelFormat)132,
            "bc6h-ufloat" => (MTLPixelFormat)151,
            "bc6h-sfloat" => (MTLPixelFormat)150,
            // Metal reserves one enum value between 6x6 and 8x5 in both profiles.
            _ when Assets.AssetTextureCodec.TryAstc(encoding, out int index, out bool hdr) =>
                (MTLPixelFormat)((hdr ? 222 : 204) + index + (index >= 5 ? 1 : 0)),
            "bc1" => (MTLPixelFormat)130, "bc3" => (MTLPixelFormat)134, "bc7" => (MTLPixelFormat)152,
            _ => MTLPixelFormat.Invalid
        };

        public bool ConsumesUploadBeforeReturn => true;

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips)
        {
            if (!NSThread.IsMain) return InvokeOnMainThread(() => SupportsAssetTexture(encoding,mips));
            var format = AssetFormat(encoding);
            if (format == MTLPixelFormat.Invalid) return false;
            var first = mips[0];
            bool pvrtc = Assets.AssetTextureCodec.IsPvrtc1(encoding);
            if (pvrtc && (!System.Numerics.BitOperations.IsPow2(first.Width) || !System.Numerics.BitOperations.IsPow2(first.Height))) return false;
            var key = (Format: format, RectangularPvrtc: pvrtc && first.Width != first.Height);
            if (assetFormats.TryGetValue(key, out bool supported)) return supported;
            int w = key.RectangularPvrtc ? 16 : 8, h = 8;
            if (Assets.AssetTextureCodec.TryAstc(encoding, out _, out _))
            {
                var layout = Assets.AssetTextureCodec.Format(encoding);
                w = layout.BlockWidth;
                h = layout.BlockHeight;
            }
            using var probe = TryCreateNativeTexture(w, h, false, format);
            return assetFormats[key] = probe != null;
        }

        public unsafe DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!NSThread.IsMain) return InvokeOnMainThread(() => CreateAssetTexture(encoding,mips,data));
            var first = mips[0];
            var texture = TryCreateNativeTexture(first.Width,first.Height,false,AssetFormat(encoding),mips.Count)
                ?? throw new InvalidOperationException("Metal asset texture allocation failed.");
            try
            {
                for (int i = 0; i < mips.Count; i++)
                {
                    var m = mips[i];
                    var region = new MTLRegion(new MTLOrigin(0,0,0),new MTLSize(m.Width,m.Height,1));
                    fixed (byte* ptr = data.Span.Slice(checked((int)m.Offset),m.Length))
                        texture.Texture.ReplaceRegion(region,(nuint)i,(IntPtr)ptr,(nuint)m.RowPitch);
                }
                return new MetalDeviceImage(this,texture,true,0,0,first.Width,first.Height);
            }
            catch { texture.Dispose(); throw; }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            MetalTexture texture = CreateNativeTexture(width, height, false);
            return new MetalDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            MetalDeviceImage image = (MetalDeviceImage)CreateImage(width, height);
            try
            {
                UploadRgbaTextureData(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            MetalTexture texture = CreateNativeTexture(width, height, true);
            return new MetalDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not MetalTexture texture)
            {
                throw new ArgumentException("Expected a Metal texture.", nameof(nativeTexture));
            }

            return new MetalDeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not MetalTexture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected a Metal render target texture.", nameof(nativeRenderTarget));
            }

            return new MetalDeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            MetalTexture source = GetTexture(image);
            MetalDeviceImage copy = (MetalDeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            MetalTexture texture = GetTexture(image);
            byte[] textureData = ReadTextureData(texture);
            int pixelCount = Math.Min(data.Length, texture.Width * texture.Height);
            for (int i = 0, src = 0; i < pixelCount; i++, src += 4)
            {
                data[i] = texture.PixelFormat == MTLPixelFormat.BGRA8Unorm ? (textureData[src + 2] | (textureData[src + 1] << 8) | (textureData[src] << 16) | (textureData[src + 3] << 24)) : (textureData[src] | (textureData[src + 1] << 8) | (textureData[src + 2] << 16) | (textureData[src + 3] << 24));
            }
        }

        public void SetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Write(this, image, null, data)) return;
            MetalTexture texture = GetTexture(image);
            byte[] rgba = ConvertPackedAbgrToRgba(data, texture.Width, texture.Height);
            UploadRgbaTextureData(texture, 0, 0, texture.Width, texture.Height, rgba);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            MetalTexture texture = GetTexture(image);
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
            UploadRgbaTextureData(texture, rect.X, rect.Y, rect.Width, rect.Height, rgba);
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
            this.currentReplace = false;
            if (rasterizerMode != RenderRasterizerMode.Scissor)
            {
                SetScissorState(false, default);
            }

            Context.SpriteBatchBegan = true;
        }

        public void EndFrame()
        {
            Flush(MetalFlushReason.EndFrame);
            if (this.multisampleTarget != null)
            {
                SubmitPendingDraws();
                EndEncoder();
            }
            Context.SpriteBatchBegan = false;
            SetScissorState(false, default);
        }

        public void SetupPrimitiveMatrices()
        {
        }

        public void SetupPrimitiveMatrices(int width, int height)
        {
        }

        public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch)
        {
            Flush(MetalFlushReason.DrawBoundary);
            if (!startSpriteBatch || graphics == null)
            {
                return;
            }

            SetScissorState(false, default);
            BeginFrame((int)graphics.DrawMode, RenderSortMode.Deferred, RenderRasterizerMode.Default, GetCurrentTransform());
        }

        internal MetalTexture CreateNativeTexture(int width, int height, bool renderTarget)
        {
            MTLPixelFormat pixelFormat = renderTarget ? MTLPixelFormat.BGRA8Unorm : MTLPixelFormat.RGBA8Unorm;
            return CreateNativeTexture(width, height, renderTarget, pixelFormat);
        }

        private MetalTexture CreateNativeTexture(int width, int height, bool renderTarget, MTLPixelFormat pixelFormat)
        {
            MetalTexture? texture = TryCreateNativeTexture(width, height, renderTarget, pixelFormat);
            if (texture == null)
            {
                throw new InvalidOperationException("Metal failed to create a texture.");
            }

            return texture;
        }

        private MetalTexture? TryCreateNativeTexture(int width, int height, bool renderTarget, MTLPixelFormat pixelFormat, int mipCount = 1)
        {
            if (!NSThread.IsMain)
            {
                return InvokeOnMainThread(() => TryCreateNativeTexture(width, height, renderTarget, pixelFormat,mipCount));
            }

            width = Math.Max(1, width);
            height = Math.Max(1, height);
            using MTLTextureDescriptor descriptor = MTLTextureDescriptor.CreateTexture2DDescriptor(pixelFormat, (nuint)width, (nuint)height, mipCount > 1);
            descriptor.MipmapLevelCount = (nuint)mipCount;
            descriptor.StorageMode = GetTextureStorageMode(renderTarget);
            descriptor.Usage = renderTarget ? MTLTextureUsage.ShaderRead | MTLTextureUsage.RenderTarget : MTLTextureUsage.ShaderRead;
            IMTLTexture? texture = this.device.CreateTexture(descriptor);
            if (texture == null)
            {
                return null;
            }

            return new MetalTexture(texture, width, height, pixelFormat, renderTarget);
        }

        internal void UploadRgbaTextureData(MetalTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            if (texture?.MultisampleColor != null)
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            if (texture == null || texture.IsDisposed || width <= 0 || height <= 0)
            {
                return;
            }
            if (texture.PixelFormat is not (MTLPixelFormat.RGBA8Unorm or MTLPixelFormat.BGRA8Unorm))
                throw new NotSupportedException("Use the resource image for CPU access to a packed or compressed texture.");

            int byteCount = checked(width * height * 4);
            if (rgba.Length < byteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the destination region.", nameof(rgba));
            }

            if (!NSThread.IsMain)
            {
                byte[] copy = rgba[..byteCount].ToArray();
                InvokeOnMainThread(() => UploadRgbaTextureData(texture, x, y, width, height, copy));
                return;
            }

            Flush(MetalFlushReason.TextureUpload);
            SubmitPendingDraws();
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.TextureUploadCalls++;
                this.frameStats.TextureUploadBytes += byteCount;
            }

            ReadOnlySpan<byte> uploadData = rgba[..byteCount];
            byte[]? convertedUploadData = null;
            if (texture.PixelFormat == MTLPixelFormat.BGRA8Unorm)
            {
                convertedUploadData = RgbaToBgra(uploadData, width, height);
                uploadData = convertedUploadData;
            }

            MTLRegion region = new(new MTLOrigin(Math.Max(0, x), Math.Max(0, y), 0), new MTLSize(width, height, 1));
            fixed (byte* ptr = uploadData)
            {
                texture.Texture.ReplaceRegion(region, 0, (IntPtr)ptr, (nuint)(width * 4));
            }
        }

        internal byte[] ReadTextureData(MetalTexture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return Array.Empty<byte>();
            }
            if (texture.PixelFormat is not (MTLPixelFormat.RGBA8Unorm or MTLPixelFormat.BGRA8Unorm))
                throw new NotSupportedException("Use the resource image for CPU access to a packed or compressed texture.");

            if (!NSThread.IsMain)
            {
                return InvokeOnMainThread(() => ReadTextureData(texture));
            }

            Flush(MetalFlushReason.TextureReadback);
            SubmitPendingDraws();
            EndEncoder();
            int rowByteCount = checked(texture.Width * 4);
            int alignedRowByteCount = Align(rowByteCount, 256);
            int readbackByteCount = checked(alignedRowByteCount * texture.Height);
            using IMTLBuffer readbackBuffer = this.device.CreateBuffer((nuint)readbackByteCount, MTLResourceOptions.StorageModeShared) ?? throw new InvalidOperationException("Metal failed to create a texture readback buffer.");
            bool resumeDrawableFrame = this.commandBuffer != null;
            IMTLCommandBuffer readbackCommandBuffer = this.commandBuffer ?? this.commandQueue.CommandBuffer() ?? throw new InvalidOperationException("Metal failed to create a texture readback command buffer.");
            this.commandBuffer = null;
            IMTLBlitCommandEncoder blitEncoder = readbackCommandBuffer.BlitCommandEncoder ?? throw new InvalidOperationException("Metal failed to create a texture readback encoder.");
            blitEncoder.CopyFromTexture(texture.Texture, UIntPtr.Zero, UIntPtr.Zero, new MTLOrigin(0, 0, 0), new MTLSize(texture.Width, texture.Height, 1), readbackBuffer, UIntPtr.Zero, (nuint)alignedRowByteCount, (nuint)readbackByteCount);
            blitEncoder.EndEncoding();
            blitEncoder.Dispose();
            try
            {
                readbackCommandBuffer.Commit();
                readbackCommandBuffer.WaitUntilCompleted();
                if (readbackCommandBuffer.Status == MTLCommandBufferStatus.Error)
                {
                    throw new InvalidOperationException($"Metal texture readback failed: {readbackCommandBuffer.Error?.LocalizedDescription}");
                }
            }
            finally
            {
                readbackCommandBuffer.Dispose();
                if (resumeDrawableFrame)
                {
                    this.commandBuffer = this.commandQueue.CommandBuffer() ?? throw new InvalidOperationException("Metal failed to resume the drawable frame after texture readback.");
                }
            }

            byte[] textureData = new byte[checked(rowByteCount * texture.Height)];
            fixed (byte* destination = textureData)
            {
                byte* source = (byte*)readbackBuffer.Contents;
                for (int y = 0; y < texture.Height; y++)
                {
                    System.Buffer.MemoryCopy(source + y * alignedRowByteCount, destination + y * rowByteCount, rowByteCount, rowByteCount);
                }
            }

            return textureData;
        }

        internal MetalDeviceImage GetWhitePixelImage()
        {
            if (this.whitePixelImage != null && !this.whitePixelImage.IsDisposed)
            {
                return this.whitePixelImage;
            }

            if (this.whitePixel == null || this.whitePixel.IsDisposed)
            {
                this.whitePixel = CreateNativeTexture(1, 1, false);
                UploadRgbaTextureData(this.whitePixel, 0, 0, 1, 1, new byte[] { 255, 255, 255, 255 });
            }

            this.whitePixelImage = new MetalDeviceImage(this, this.whitePixel, false, 0, 0, 1, 1);
            return this.whitePixelImage;
        }

        internal void SetRenderEffectState(RenderEffectPass? pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            Flush(MetalFlushReason.StateChange);
            this.activeRenderEffectPass = pass;
            effectTextures = pass?.TextureSlots ?? [];
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
        }

        internal static MetalTexture GetTexture(Image image)
        {
            if (image?.GetRenderSource() is not MetalDeviceImage deviceImage || deviceImage.Texture == null || deviceImage.Texture.IsDisposed)
            {
                throw new ArgumentException("Expected a Metal device image.", nameof(image));
            }

            return deviceImage.Texture;
        }

        internal void SetCurrentContext(HRenderContext context)
        {
            if (this.currentContext == context)
            {
                return;
            }

            if (this.frameStatsInterval > 0)
            {
                this.frameStats.ContextSwitches++;
            }

            Flush(MetalFlushReason.ContextSwitch);
            SubmitPendingDraws();
            EndEncoder();
            this.currentContext = context;
            this.multisampleTarget = context.IsScreen ? null : GetTexture(context.Image);
            if (this.multisampleTarget?.MultisampleColor == null) this.multisampleTarget = null;
            this.currentTexture = null;
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            RefreshCurrentTargetMetrics();
        }

        internal void Clear(Color color)
        {
            Flush(MetalFlushReason.Clear);
            SubmitPendingDraws();
            EndEncoder();
            using MTLRenderPassDescriptor descriptor = CreateRenderPassDescriptor(MTLLoadAction.Clear, color);
            this.encoder = CreateEncoder(descriptor);
        }

        internal void ClearRect(Rect rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            MetalDeviceImage whitePixelImage = GetWhitePixelImage();
            if (!ConfigureBatch(MetalPrimitiveKind.IndexedQuads, whitePixelImage, (int)DrawMode.Normal, rect, 0f, 0f, true))
            {
                return;
            }

            AddQuad(whitePixelImage, new FRect(rect.X, rect.Y, rect.Width, rect.Height), new Rect(0, 0, 1, 1), Color.Transparent, true, true, MetalBatchEffects.None, false);
        }

        internal bool ConfigureBatch(MetalPrimitiveKind primitiveKind, Image? textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY, bool replace = false)
        {
            MetalTexture texture = textureImage == null ? GetWhitePixelImage().Texture : GetTexture(textureImage);
            bool additive = drawMode == (int)DrawMode.Additive;
            // Additive is encoded in vertex alpha and uses the normal blend state.
            drawMode = additive || !Enum.IsDefined((DrawMode)drawMode) ? (int)DrawMode.Normal : drawMode;
            bool scissorEnabled = clipRect.HasValue;
            bool transformChanged = RefreshCurrentTransform();
            Transform2D? transform = this.currentTransform;
            Rect scissorRect = default;
            if (scissorEnabled)
            {
                Rect sourceClip = clipRect.GetValueOrDefault();
                Image? target = this.currentContext.Image;
                if (this.cachedBatchClipValid && this.cachedBatchClipSource == sourceClip && ReferenceEquals(this.cachedBatchClipTarget, target))
                {
                    scissorRect = this.cachedBatchDeviceClip;
                }
                else
                {
                    scissorRect = MetalRenderDevice.GetDeviceClipRect(Context, sourceClip, target, GetCurrentTargetWidth(), GetCurrentTargetHeight(), transform);
                    this.cachedBatchClipValid = true;
                    this.cachedBatchClipSource = sourceClip;
                    this.cachedBatchDeviceClip = scissorRect;
                    this.cachedBatchClipTarget = target;
                }
            }

            if (scissorEnabled && IsFullTargetScissor(scissorRect))
            {
                scissorEnabled = false;
                scissorRect = default;
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.FullScissorElisions++;
                }
            }

            bool primitiveChanged = this.currentPrimitiveKind != primitiveKind;
            bool textureChanged = !ReferenceEquals(this.currentTexture, texture);
            bool blendChanged = this.currentDrawMode != drawMode || this.currentReplace != replace;
            bool scissorChanged = this.currentScissorEnabled != scissorEnabled || (scissorEnabled && this.currentScissorRect != scissorRect);
            bool offsetChanged = this.currentOffsetX != offsetX || this.currentOffsetY != offsetY;
            if (this.frameStatsInterval > 0)
            {
                if (primitiveChanged)
                {
                    this.frameStats.PrimitiveSwitches++;
                }

                if (this.currentTexture != null && textureChanged)
                {
                    this.frameStats.TextureSwitches++;
                }

                if (blendChanged)
                {
                    this.frameStats.BlendSwitches++;
                }

                if (offsetChanged)
                {
                    this.frameStats.OffsetSwitches++;
                }

                if (transformChanged)
                {
                    this.frameStats.TransformSwitches++;
                }
            }

            bool requiresFlush = primitiveChanged || textureChanged || blendChanged || scissorChanged || this.currentReplace != replace;
            if (requiresFlush)
            {
                Flush(MetalFlushReason.StateChange);
                SetScissorState(scissorEnabled, scissorRect);
            }

            this.currentPrimitiveKind = primitiveKind;
            this.currentTexture = texture;
            this.currentDrawMode = drawMode;
            this.currentAdditive = additive;
            this.currentReplace = replace;
            this.currentOffsetX = offsetX;
            this.currentOffsetY = offsetY;
            this.currentTransform = transform;
            if (primitiveKind == MetalPrimitiveKind.IndexedQuads && this.batchStartVertex == this.vertexCount)
            {
                AlignQuadBatchStart();
            }

            return !scissorEnabled || !scissorRect.IsEmpty();
        }

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, MetalBatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
        {
            if (image == null || source.Width <= 0 || source.Height <= 0 || destination.Width == 0.0 || destination.Height == 0.0)
            {
                return;
            }

            MetalTexture texture = GetTexture(image);
            this.currentTexture = texture;
            this.currentAdditive = additive;
            if (extraOffset)
            {
                destination.X -= this.currentOffsetX;
                destination.Y -= this.currentOffsetY;
            }

            float sx = source.X;
            float sy = source.Y;
            if (sourceOffsetsUsed)
            {
                sx = source.X + image.S / image.InvScale;
                sy = source.Y + image.T / image.InvScale;
            }

            bool mirrorX = (effects & MetalBatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & MetalBatchEffects.MirrorVertically) != 0;
            float u1 = (sx + (mirrorX ? source.Width : 0)) / image.TextureWidth * image.InvScale;
            float u2 = (sx + (mirrorX ? 0 : source.Width)) / image.TextureWidth * image.InvScale;
            float v1 = (sy + (mirrorY ? source.Height : 0)) / image.TextureHeight * image.InvScale;
            float v2 = (sy + (mirrorY ? 0 : source.Height)) / image.TextureHeight * image.InvScale;
            VertexColor vertexColor = ToVertexColor(color, additive);
            EnsureVertexCapacity(4);
            AlignQuadBatchStart();
            int baseIndex = this.vertexCount;
            AddTexturedVertex((float)destination.X, (float)destination.Y, u1, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u2, v2, vertexColor, localTransform, center);
            if (this.vertexCount - baseIndex != 4)
            {
                throw new InvalidOperationException("Unexpected Metal quad vertex count.");
            }

            if (this.frameStatsInterval > 0)
            {
                this.frameStats.QuadCount++;
            }
        }

        internal void AddTriVertices(Span<TriVertex> sourceVertices, int triangleCount, Color? overrideColor)
        {
            int count = Math.Min(sourceVertices.Length, triangleCount * 3);
            count -= count % 3;
            int sourceIndex = 0;
            while (sourceIndex < count)
            {
                int availableVertices = this.vertices.Length - this.vertexCount;
                int batchCount = Math.Min(count - sourceIndex, availableVertices);
                batchCount -= batchCount % 3;
                if (batchCount == 0)
                {
                    Flush(MetalFlushReason.Capacity);
                    SubmitPendingDraws();
                    continue;
                }

                EnsureVertexCapacity(batchCount);
                for (int i = 0; i < batchCount; i++)
                {
                    TriVertex vertex = sourceVertices[sourceIndex + i];
                    VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
                    AddTexturedVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
                }

                sourceIndex += batchCount;
            }

            if (this.frameStatsInterval > 0)
            {
                this.frameStats.TriangleVertexCount += count;
            }
        }

        internal void AddQuadVertices(Span<TriVertex> sourceVertices, Color? overrideColor)
        {
            if (sourceVertices.Length < 4)
            {
                return;
            }

            EnsureVertexCapacity(4);
            AlignQuadBatchStart();
            for (int i = 0; i < 4; i++)
            {
                TriVertex vertex = sourceVertices[i];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
            }

            if (this.frameStatsInterval > 0)
            {
                this.frameStats.QuadCount++;
            }
        }

        internal void AddColorVertex(float x, float y, Color color, bool halfPixelOffset = false)
        {
            EnsureVertexCapacity(1);
            VertexColor vertexColor = ToVertexColor(color, this.currentAdditive);
            AddVertex(x, y, 0f, 0f, vertexColor, halfPixelOffset);
        }

        internal void AddColorTriangle(float x1, float y1, float x2, float y2, float x3, float y3, Color color)
        {
            EnsureVertexCapacity(3);
            VertexColor vertexColor = ToVertexColor(color, this.currentAdditive);
            AddVertex(x1, y1, 0f, 0f, vertexColor, false);
            AddVertex(x2, y2, 0f, 0f, vertexColor, false);
            AddVertex(x3, y3, 0f, 0f, vertexColor, false);
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.ColorTriangleCount++;
            }
        }

        private static byte[] ConvertRgb565ToRgba(ReadOnlySpan<ushort> pixels, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, pixels.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                ushort value = pixels[i];
                byte r = (byte)(((value >> 11) & 0x1F) * 255 / 31);
                byte g = (byte)(((value >> 5) & 0x3F) * 255 / 63);
                byte b = (byte)((value & 0x1F) * 255 / 31);
                rgba[dst] = r;
                rgba[dst + 1] = g;
                rgba[dst + 2] = b;
                rgba[dst + 3] = 255;
            }

            return rgba;
        }

        private static TextureRegion GetTextureRegion(Image image, MetalTexture texture)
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
            return new TextureRegion(sourceX / (float)texture.Width, sourceY / (float)texture.Height, image.GetWidth() * invScale / texture.Width, image.GetHeight() * invScale / texture.Height, 1.0f / texture.Width, 1.0f / texture.Height, texture.IsRenderTarget ? 1f : 0f);
        }

        private IMTLRenderPipelineState CreatePipelineState(bool blend, DrawMode drawMode = DrawMode.Normal, nuint samples = 1)
        {
            NSError? error;
            using MTLCompileOptions options = new();
            IMTLLibrary? library = this.device.CreateLibrary(ShaderSource, options, out error);
            if (library == null)
            {
                throw new InvalidOperationException("Metal shader compilation failed: " + error?.LocalizedDescription);
            }

            IMTLFunction? vertexFunction = library.CreateFunction("vertex_main");
            IMTLFunction? fragmentFunction = library.CreateFunction("fragment_main");
            if (vertexFunction == null || fragmentFunction == null)
            {
                throw new InvalidOperationException("Metal failed to resolve shader entry points.");
            }

            using MTLRenderPipelineDescriptor descriptor = new()
            {
                VertexFunction = vertexFunction,
                FragmentFunction = fragmentFunction,
                RasterSampleCount = samples
            };
            ConfigureColorAttachment(descriptor.ColorAttachments[0], blend, drawMode);
            IMTLRenderPipelineState? pipeline = this.device.CreateRenderPipelineState(descriptor, out error);
            if (pipeline == null)
            {
                throw new InvalidOperationException("Metal pipeline creation failed: " + error?.LocalizedDescription);
            }

            return pipeline;
        }

        private static void ConfigureColorAttachment(MTLRenderPipelineColorAttachmentDescriptor colorAttachment, bool blend, DrawMode drawMode)
        {
            colorAttachment.PixelFormat = MTLPixelFormat.BGRA8Unorm;
            colorAttachment.WriteMask = MTLColorWriteMask.All;
            colorAttachment.BlendingEnabled = blend;
            if (blend)
            {
                colorAttachment.RgbBlendOperation = MTLBlendOperation.Add;
                colorAttachment.AlphaBlendOperation = MTLBlendOperation.Add;
                colorAttachment.SourceRgbBlendFactor = drawMode == DrawMode.Multiply ? MTLBlendFactor.DestinationColor : MTLBlendFactor.One;
                colorAttachment.DestinationRgbBlendFactor = drawMode switch
                {
                    DrawMode.Screen => MTLBlendFactor.OneMinusSourceColor,
                    DrawMode.SourceAlphaDestinationAlpha => MTLBlendFactor.DestinationAlpha,
                    _ => MTLBlendFactor.OneMinusSourceAlpha
                };
                bool sourceAlphaDestinationAlpha = drawMode == DrawMode.SourceAlphaDestinationAlpha;
                colorAttachment.SourceAlphaBlendFactor = sourceAlphaDestinationAlpha ? MTLBlendFactor.SourceAlpha : MTLBlendFactor.One;
                colorAttachment.DestinationAlphaBlendFactor = sourceAlphaDestinationAlpha ? MTLBlendFactor.DestinationAlpha : MTLBlendFactor.OneMinusSourceAlpha;
            }
        }

        private IMTLRenderPipelineState? GetRenderEffectPipeline(RenderEffectPass pass, DrawMode drawMode)
        {
            var key = (pass, drawMode, currentContext.TargetCount, CurrentSampleCount);
            if (this.renderEffectPipelines.TryGetValue(key, out IMTLRenderPipelineState? cached))
            {
                return cached;
            }

            WindFxShader? vertexShader = pass.VertexShader;
            WindFxShader? pixelShader = pass.PixelShader;
            if (!IsMetalRenderEffectShader(vertexShader, WindFxShaderStage.Vertex) || !IsMetalRenderEffectShader(pixelShader, WindFxShaderStage.Fragment))
            {
                return null;
            }

            try
            {
                NSError? error;
                using MTLCompileOptions options = new();
                using IMTLLibrary? vertexLibrary = this.device.CreateLibrary(PrepareRenderEffectVertexShaderSource(vertexShader.GetSourceText()), options, out error);
                if (vertexLibrary == null)
                {
                    throw new InvalidOperationException("Metal vertex shader compilation failed: " + error?.LocalizedDescription);
                }

                using IMTLLibrary? pixelLibrary = this.device.CreateLibrary(pixelShader.GetSourceText(), options, out error);
                if (pixelLibrary == null)
                {
                    throw new InvalidOperationException("Metal fragment shader compilation failed: " + error?.LocalizedDescription);
                }

                using IMTLFunction? vertexFunction = vertexLibrary.CreateFunction(vertexShader.EntryPoint);
                using IMTLFunction? fragmentFunction = pixelLibrary.CreateFunction(pixelShader.EntryPoint);
                if (vertexFunction == null || fragmentFunction == null)
                {
                    throw new InvalidOperationException("Metal failed to resolve render-effect shader entry points.");
                }

                using MTLVertexDescriptor vertexDescriptor = new();
                vertexDescriptor.Attributes[0].Format = MTLVertexFormat.Float2;
                vertexDescriptor.Attributes[0].Offset = 0;
                vertexDescriptor.Attributes[0].BufferIndex = 0;
                vertexDescriptor.Attributes[1].Format = MTLVertexFormat.Float2;
                vertexDescriptor.Attributes[1].Offset = 8;
                vertexDescriptor.Attributes[1].BufferIndex = 0;
                vertexDescriptor.Attributes[2].Format = MTLVertexFormat.UChar4Normalized;
                vertexDescriptor.Attributes[2].Offset = 16;
                vertexDescriptor.Attributes[2].BufferIndex = 0;
                vertexDescriptor.Layouts[0].Stride = (nuint)sizeof(MetalVertex);
                vertexDescriptor.Layouts[0].StepFunction = MTLVertexStepFunction.PerVertex;
                using MTLRenderPipelineDescriptor descriptor = new()
                {
                    VertexFunction = vertexFunction,
                    FragmentFunction = fragmentFunction,
                    VertexDescriptor = vertexDescriptor,
                    RasterSampleCount = CurrentSampleCount
                };
                for (int i = 0; i < currentContext.TargetCount; i++) ConfigureColorAttachment(descriptor.ColorAttachments[i], true, drawMode);
                IMTLRenderPipelineState? pipeline = this.device.CreateRenderPipelineState(descriptor, out error);
                if (pipeline == null)
                {
                    throw new InvalidOperationException("Metal render-effect pipeline creation failed: " + error?.LocalizedDescription);
                }

                this.renderEffectPipelines.Add(key, pipeline);
                return pipeline;
            }
            catch (Exception exception)
            {
                Debug.Log(DebugType.Warn, $"[Metal] Failed to create render-effect pipeline for pass '{pass.Definition.Name}': {exception.Message}");
                return null;
            }
        }

        private static bool IsMetalRenderEffectShader(WindFxShader? shader, WindFxShaderStage stage)
        {
            return shader != null && shader.Stage == stage && shader.CodeKind == WindFxShaderCodeKind.Source && string.Equals(shader.Backend, "metal", StringComparison.OrdinalIgnoreCase) && string.Equals(shader.Format, "msl", StringComparison.OrdinalIgnoreCase);
        }

        private static string PrepareRenderEffectVertexShaderSource(string source)
        {
            return Regex.Replace(source, @"\[\[buffer\((\d+)\)\]\]", match => $"[[buffer({int.Parse(match.Groups[1].Value) + 1})]]", RegexOptions.CultureInvariant);
        }

        private IMTLSamplerState CreateSamplerState(MTLSamplerAddressMode addressMode = MTLSamplerAddressMode.ClampToEdge)
        {
            using MTLSamplerDescriptor descriptor = new()
            {
                MinFilter = MTLSamplerMinMagFilter.Linear,
                MagFilter = MTLSamplerMinMagFilter.Linear,
                MipFilter = MTLSamplerMipFilter.Linear,
                SAddressMode = addressMode,
                TAddressMode = addressMode,
                NormalizedCoordinates = true
            };
            return this.device.CreateSamplerState(descriptor) ?? throw new InvalidOperationException("Metal failed to create a sampler.");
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

            if (this.currentScreenScaleEnabled)
            {
                x = x * this.currentScreenScaleRatioX + this.currentScreenTranslationX;
                y = y * this.currentScreenScaleRatioY + this.currentScreenTranslationY;
            }

            float ndcX = (2.0f * x / this.currentTargetWidth) - 1.0f;
            float ndcY = 1.0f - (2.0f * y / this.currentTargetHeight);
            this.vertices[this.vertexCount++] = new MetalVertex(ndcX, ndcY, u, v, color.R, color.G, color.B, color.A);
        }

        private void EnsureVertexCapacity(int required)
        {
            if (required > this.vertices.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(required), "The Metal vertex batch is too small for this draw.");
            }

            if (this.vertexCount + required > this.vertices.Length)
            {
                Flush(MetalFlushReason.Capacity);
                SubmitPendingDraws();
            }
        }

        private void EnsurePendingDrawCommandCapacity()
        {
            if (this.pendingDrawCommandCount < this.pendingDrawCommands.Length)
            {
                return;
            }

            Array.Resize(ref this.pendingDrawCommands, checked(this.pendingDrawCommands.Length * 2));
        }

        private void EnsureRenderEffectParameterSnapshotCapacity()
        {
            if (this.renderEffectParameterSnapshotCount >= this.renderEffectParameterSnapshots.Length)
            {
                Array.Resize(ref this.renderEffectParameterSnapshots, checked(this.renderEffectParameterSnapshots.Length * 2));
            }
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

        private void Flush(MetalFlushReason reason = MetalFlushReason.Other)
        {
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.FlushRequests++;
            }

            int drawVertexCount = this.vertexCount - this.batchStartVertex;
            if (drawVertexCount == 0)
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.EmptyFlushes++;
                }

                return;
            }

            if (this.currentTexture == null)
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.DroppedFlushes++;
                }

                this.batchStartVertex = this.vertexCount;
                return;
            }

            int drawIndexCount = 0;
            if (this.currentPrimitiveKind == MetalPrimitiveKind.IndexedQuads)
            {
                if ((this.batchStartVertex & 3) != 0 || (drawVertexCount & 3) != 0)
                {
                    throw new InvalidOperationException("Metal indexed quad batches must start on and contain a multiple of four vertices.");
                }

                drawIndexCount = checked(drawVertexCount / 4 * 6);
            }

            IMTLRenderPipelineState? effectPipeline = !this.currentReplace && this.activeRenderEffectPass != null && this.currentContext == this.activeRenderEffectContext
                ? GetRenderEffectPipeline(this.activeRenderEffectPass, (DrawMode)this.currentDrawMode)
                : null;
            EnsurePendingDrawCommandCapacity();
            int parameterSnapshotIndex = -1;
            if (effectPipeline != null)
            {
                EnsureRenderEffectParameterSnapshotCapacity();
                parameterSnapshotIndex = this.renderEffectParameterSnapshotCount++;
                this.renderEffectParameterSnapshots[parameterSnapshotIndex] = this.activeRenderEffectParameters;
            }

            this.pendingDrawCommands[this.pendingDrawCommandCount++] = new PendingDrawCommand
            {
                RenderEffectPipeline = effectPipeline,
                Textures = effectPipeline != null ? effectTextures : null,
                RenderEffectParameterSnapshotIndex = parameterSnapshotIndex,
                FirstVertex = this.batchStartVertex,
                VertexCount = drawVertexCount,
                PrimitiveKind = this.currentPrimitiveKind,
                Texture = this.currentTexture,
                DrawMode = this.currentDrawMode,
                Replace = this.currentReplace,
                ScissorEnabled = this.currentScissorEnabled,
                ScissorRect = this.currentScissorRect
            };
            this.batchStartVertex = this.vertexCount;
            if (this.frameStatsInterval > 0)
            {
                RecordDrawFlush(reason);
                this.frameStats.VertexCount += drawVertexCount;
                this.frameStats.IndexCount += drawIndexCount;
                this.frameStats.MaxBatchVertices = Math.Max(this.frameStats.MaxBatchVertices, drawVertexCount);
                this.frameStats.MaxBatchIndices = Math.Max(this.frameStats.MaxBatchIndices, drawIndexCount);
            }
        }

        private void SubmitPendingDraws()
        {
            if (this.pendingDrawCommandCount == 0)
            {
                this.vertexCount = 0;
                this.batchStartVertex = 0;
                return;
            }

            EnsureEncoder(pendingDrawCommands[0].RenderEffectPipeline == null ? 1 : currentContext.TargetCount);
            if (this.encoder == null)
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.DroppedFlushes += this.pendingDrawCommandCount;
                }

                ClearPendingDraws();
                return;
            }

            int uploadByteCount = checked(this.vertexCount * sizeof(MetalVertex));
            IMTLBuffer buffer = AllocateVertexUploadBuffer(uploadByteCount, out UIntPtr uploadOffset);
            fixed (MetalVertex* source = this.vertices)
            {
                byte* destination = ((byte*)buffer.Contents) + (int)uploadOffset;
                System.Buffer.MemoryCopy(source, destination, uploadByteCount, uploadByteCount);
            }

            if (this.frameStatsInterval > 0)
            {
                this.frameStats.VertexUploadBytes += uploadByteCount;
            }

            for (int i = 0; i < this.pendingDrawCommandCount; i++)
            {
                EnsureEncoder(pendingDrawCommands[i].RenderEffectPipeline == null ? 1 : currentContext.TargetCount);
                SetVertexBuffer(buffer, uploadOffset);
                ExecutePendingDraw(this.pendingDrawCommands[i]);
            }

            ClearPendingDraws();
        }

        private void ExecutePendingDraw(in PendingDrawCommand command)
        {
            if (this.encoder == null || command.Texture == null || command.Texture.IsDisposed)
            {
                return;
            }

            ApplyScissorToEncoder(command.ScissorEnabled, command.ScissorRect);
            if (command.RenderEffectPipeline != null)
            {
                ExecutePendingRenderEffectDraw(command);
                return;
            }

            ApplyPipelineState(this.multisampleTarget != null ? GetMultisampleBatchPipeline(command.Replace, command.DrawMode)
                : command.Replace ? this.replacePipeline : GetBlendPipeline(command.DrawMode));
            ApplyFragmentTexture(command.Texture.Texture);
            ApplyFragmentSampler(this.samplerState);
            DrawPendingGeometry(command);
        }

        private IMTLRenderPipelineState GetBlendPipeline(int drawMode)
        {
            return (DrawMode)drawMode switch
            {
                DrawMode.Multiply => this.multiplyPipeline,
                DrawMode.Screen => this.screenPipeline,
                DrawMode.SourceAlphaDestinationAlpha => this.sourceAlphaDestinationAlphaPipeline,
                _ => this.blendPipeline
            };
        }

        private void DrawPendingGeometry(in PendingDrawCommand command)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (command.PrimitiveKind == MetalPrimitiveKind.IndexedQuads)
            {
                int firstIndex = checked(command.FirstVertex / 4 * 6);
                int indexCount = checked(command.VertexCount / 4 * 6);
                this.encoder.DrawIndexedPrimitives(MTLPrimitiveType.Triangle, (UIntPtr)indexCount, MTLIndexType.UInt16, this.quadIndexBuffer, (UIntPtr)checked(firstIndex * sizeof(ushort)));
                return;
            }

            this.encoder.DrawPrimitives(command.PrimitiveKind == MetalPrimitiveKind.Lines ? MTLPrimitiveType.Line : MTLPrimitiveType.Triangle, (UIntPtr)command.FirstVertex, (UIntPtr)command.VertexCount);
        }

        private void ExecutePendingRenderEffectDraw(in PendingDrawCommand command)
        {
            if (this.encoder == null || command.Texture == null)
            {
                return;
            }

            ref readonly RenderEffectParameterSnapshot effectConstants = ref this.renderEffectParameterSnapshots[command.RenderEffectParameterSnapshotIndex];
            ApplyPipelineState(command.RenderEffectPipeline!);
            fixed (RenderEffectParameterSnapshot* source = &effectConstants)
            {
                SetVertexBytes((IntPtr)source, RenderEffectParameterSnapshot.Capacity * sizeof(float), 1);
                SetFragmentBytes((IntPtr)source, RenderEffectParameterSnapshot.Capacity * sizeof(float), 0);
            }

            var primary = command.Texture;
            if (command.Textures is { } textures)
                for (int i = 0; i < textures.Length; i++)
                {
                    var sampled = textures[i] is { } image ? GetTexture(image) : i == 0 ? primary : GetWhitePixelImage().Texture;
                    if (i == 0) primary = sampled;
                    else
                    {
                        encoder.SetFragmentTexture(sampled.Texture, (nuint)i);
                        encoder.SetFragmentSamplerState(samplerState, (nuint)i);
                    }
                    for (int slot = 0; !currentContext.IsScreen && slot < currentContext.TargetCount; slot++)
                        if (ReferenceEquals(sampled.Texture, GetTexture(currentContext.GetTarget(slot)).Texture))
                            throw new InvalidOperationException("Cannot sample a render attachment.");
                }
            ApplyFragmentTexture(primary.Texture);
            ApplyFragmentSampler(this.samplerState);
            DrawPendingGeometry(command);
            if (command.Textures is { } bound)
                for (int i = 1; i < bound.Length; i++) encoder.SetFragmentTexture(GetWhitePixelImage().Texture.Texture, (nuint)i);
        }

        private void ClearPendingDraws()
        {
            Array.Clear(this.pendingDrawCommands, 0, this.pendingDrawCommandCount);
            this.pendingDrawCommandCount = 0;
            this.renderEffectParameterSnapshotCount = 0;
            this.vertexCount = 0;
            this.batchStartVertex = 0;
        }

        private void BeginVertexUploadFrame()
        {
            int nextFrameIndex = (this.lastVertexUploadFrameIndex + 1) % VertexUploadFrameCount;
            this.vertexUploadFrameReady[nextFrameIndex].Wait();
            this.vertexUploadFrameReady[nextFrameIndex].Reset();
            this.lastVertexUploadFrameIndex = nextFrameIndex;
            ++vertexUploadGeneration;
            this.vertexUploadFrameIndex = nextFrameIndex;
            this.vertexUploadBufferIndex = 0;
            this.vertexUploadOffset = 0;
        }

        private void ReleaseUnsubmittedVertexUploadFrame()
        {
            if (this.vertexUploadFrameIndex < 0)
            {
                return;
            }

            this.vertexUploadFrameReady[this.vertexUploadFrameIndex].Set();
            this.vertexUploadFrameIndex = -1;
        }

        private void WaitForVertexUploadFrames()
        {
            foreach (ManualResetEventSlim frameReady in this.vertexUploadFrameReady)
            {
                frameReady.Wait();
            }
        }

        private void BeginFrameStats()
        {
            if (this.frameStatsInterval <= 0)
            {
                return;
            }

            this.frameStats = new MetalFrameStats(++this.frameNumber, this.currentTargetWidth, this.currentTargetHeight);
        }

        private void LogFrameStatsIfNeeded()
        {
            if (this.frameStatsInterval <= 0 || this.frameStats.FrameNumber == 0 || this.frameStats.FrameNumber % this.frameStatsInterval != 0)
            {
                return;
            }

            long bufferUploadBytes = this.frameStats.VertexUploadBytes;
            Debug.Log(DebugType.Info, "Metal frame stats " + $"#{this.frameStats.FrameNumber} " + $"{this.frameStats.TargetWidth}x{this.frameStats.TargetHeight}: " + $"draws={this.frameStats.DrawCalls}, " + $"flushRequests={this.frameStats.FlushRequests}, " + $"flushes={this.frameStats.Flushes}, " + $"emptyFlushes={this.frameStats.EmptyFlushes}, " + $"droppedFlushes={this.frameStats.DroppedFlushes}, " + $"passes={this.frameStats.RenderPasses}, " + $"vertices={this.frameStats.VertexCount}, " + $"indices={this.frameStats.IndexCount}, " + $"maxBatch={this.frameStats.MaxBatchVertices}v/{this.frameStats.MaxBatchIndices}i, " + $"quads={this.frameStats.QuadCount}, " + $"triVerts={this.frameStats.TriangleVertexCount}, " + $"colorTris={this.frameStats.ColorTriangleCount}, " + $"texSwitches={this.frameStats.TextureSwitches}, " + $"scissorSwitches={this.frameStats.ScissorSwitches}, " + $"blendSwitches={this.frameStats.BlendSwitches}, " + $"primitiveSwitches={this.frameStats.PrimitiveSwitches}, " + $"offsetSwitches={this.frameStats.OffsetSwitches}, " + $"transformSwitches={this.frameStats.TransformSwitches}, " + $"contextSwitches={this.frameStats.ContextSwitches}, " + $"fullScissorElisions={this.frameStats.FullScissorElisions}, " + $"stateSets=pipeline:{this.frameStats.PipelineStateSets}/texture:{this.frameStats.FragmentTextureSets}/" + $"sampler:{this.frameStats.FragmentSamplerSets}/vertexBuffer:{this.frameStats.VertexBufferSets}/" + $"vertexBytes:{this.frameStats.VertexBytesCalls}/fragmentBytes:{this.frameStats.FragmentBytesCalls}/" + $"scissor:{this.frameStats.ScissorSets}/elided:{this.frameStats.StateSubmissionElisions}, " + $"flushReasons={FormatFlushReasons(this.frameStats)}, " + $"vertexUpload={FormatByteCount(this.frameStats.VertexUploadBytes)}, " + $"indexUpload=0 B, " + $"bufferUpload={FormatByteCount(bufferUploadBytes)}, " + $"uploadBufferAllocs={this.frameStats.UploadBufferAllocations}/{FormatByteCount(this.frameStats.UploadBufferAllocatedBytes)}, " + $"uploadBufferReplacements={this.frameStats.UploadBufferReplacements}, " + $"textureUploads={this.frameStats.TextureUploadCalls}/{FormatByteCount(this.frameStats.TextureUploadBytes)}");
        }

        private void RecordDrawFlush(MetalFlushReason reason)
        {
            this.frameStats.Flushes++;
            this.frameStats.DrawCalls++;
            switch (reason)
            {
                case MetalFlushReason.Present:
                    this.frameStats.PresentFlushes++;
                    break;
                case MetalFlushReason.EndFrame:
                    this.frameStats.EndFrameFlushes++;
                    break;
                case MetalFlushReason.DrawBoundary:
                    this.frameStats.DrawBoundaryFlushes++;
                    break;
                case MetalFlushReason.TextureUpload:
                    this.frameStats.TextureUploadFlushes++;
                    break;
                case MetalFlushReason.TextureReadback:
                    this.frameStats.TextureReadbackFlushes++;
                    break;
                case MetalFlushReason.ContextSwitch:
                    this.frameStats.ContextSwitchFlushes++;
                    break;
                case MetalFlushReason.Clear:
                    this.frameStats.ClearFlushes++;
                    break;
                case MetalFlushReason.StateChange:
                    this.frameStats.StateChangeFlushes++;
                    break;
                case MetalFlushReason.Capacity:
                    this.frameStats.CapacityFlushes++;
                    break;
                default:
                    this.frameStats.OtherFlushes++;
                    break;
            }
        }

        private static string FormatFlushReasons(MetalFrameStats stats)
        {
            return $"state:{stats.StateChangeFlushes}/" + $"capacity:{stats.CapacityFlushes}/" + $"end:{stats.EndFrameFlushes}/" + $"present:{stats.PresentFlushes}/" + $"context:{stats.ContextSwitchFlushes}/" + $"boundary:{stats.DrawBoundaryFlushes}/" + $"clear:{stats.ClearFlushes}/" + $"upload:{stats.TextureUploadFlushes}/" + $"read:{stats.TextureReadbackFlushes}/" + $"other:{stats.OtherFlushes}";
        }

        private static int GetFrameStatsInterval()
        {
            string? value = Environment.GetEnvironmentVariable(FrameStatsEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(value) || value.Equals("0", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (value.Equals("1", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                return DefaultFrameStatsInterval;
            }

            if (int.TryParse(value, out int interval))
            {
                return Math.Max(1, interval);
            }

            return DefaultFrameStatsInterval;
        }

        private static string FormatByteCount(long bytes)
        {
            const double Kibi = 1024.0;
            const double Mebi = Kibi * 1024.0;
            if (bytes >= Mebi)
            {
                return $"{bytes / Mebi:0.0} MiB";
            }

            if (bytes >= Kibi)
            {
                return $"{bytes / Kibi:0.0} KiB";
            }

            return $"{bytes} B";
        }

        private IMTLBuffer AllocateVertexUploadBuffer(int byteCount, out UIntPtr bufferOffset)
        {
            if (byteCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(byteCount));
            }

            if (this.vertexUploadFrameIndex < 0)
            {
                BeginVertexUploadFrame();
            }

            int alignedByteCount = Align(byteCount, VertexUploadAlignment);
            List<IMTLBuffer> frameBuffers = this.vertexUploadBuffers[this.vertexUploadFrameIndex];
            while (true)
            {
                if (this.vertexUploadBufferIndex >= frameBuffers.Count)
                {
                    int bufferByteCount = Math.Max(DefaultVertexUploadBufferBytes, alignedByteCount);
                    frameBuffers.Add(CreateVertexUploadBuffer(bufferByteCount));
                    RecordUploadBufferAllocation(bufferByteCount, false);
                }

                IMTLBuffer buffer = frameBuffers[this.vertexUploadBufferIndex];
                int bufferLength = checked((int)buffer.Length);
                if (bufferLength < byteCount)
                {
                    // Earlier draws in this frame can still reference the current page.
                    if (this.vertexUploadOffset != 0)
                    {
                        ++this.vertexUploadBufferIndex;
                        this.vertexUploadOffset = 0;
                        continue;
                    }
                    buffer.Dispose();
                    int bufferByteCount = Math.Max(DefaultVertexUploadBufferBytes, alignedByteCount);
                    buffer = CreateVertexUploadBuffer(bufferByteCount);
                    frameBuffers[this.vertexUploadBufferIndex] = buffer;
                    RecordUploadBufferAllocation(bufferByteCount, true);
                    bufferLength = checked((int)buffer.Length);
                }

                int alignedOffset = Align(this.vertexUploadOffset, VertexUploadAlignment);
                if (alignedOffset + byteCount <= bufferLength)
                {
                    this.vertexUploadOffset = alignedOffset + alignedByteCount;
                    bufferOffset = (UIntPtr)alignedOffset;
                    return buffer;
                }

                this.vertexUploadBufferIndex++;
                this.vertexUploadOffset = 0;
            }
        }

        private void RecordUploadBufferAllocation(int byteCount, bool replacement)
        {
            if (this.frameStatsInterval <= 0)
            {
                return;
            }

            this.frameStats.UploadBufferAllocations++;
            this.frameStats.UploadBufferAllocatedBytes += byteCount;
            if (replacement)
            {
                this.frameStats.UploadBufferReplacements++;
            }
        }

        private IMTLBuffer CreateVertexUploadBuffer(int byteCount)
        {
            IMTLBuffer? buffer = this.device.CreateBuffer((nuint)byteCount, MTLResourceOptions.CpuCacheModeWriteCombined | MTLResourceOptions.StorageModeShared);
            if (buffer == null)
            {
                throw new InvalidOperationException("Metal failed to create a vertex upload buffer.");
            }

            return buffer;
        }

        private IMTLBuffer CreateQuadIndexBuffer()
        {
            ushort[] quadIndices = new ushort[MaxVertices / 4 * 6];
            for (int quad = 0; quad < MaxVertices / 4; quad++)
            {
                int vertex = quad * 4;
                int index = quad * 6;
                quadIndices[index] = (ushort)vertex;
                quadIndices[index + 1] = (ushort)(vertex + 1);
                quadIndices[index + 2] = (ushort)(vertex + 2);
                quadIndices[index + 3] = (ushort)(vertex + 1);
                quadIndices[index + 4] = (ushort)(vertex + 3);
                quadIndices[index + 5] = (ushort)(vertex + 2);
            }

            int byteCount = checked(quadIndices.Length * sizeof(ushort));
            IMTLBuffer buffer = this.device.CreateBuffer((nuint)byteCount, MTLResourceOptions.StorageModeShared) ?? throw new InvalidOperationException("Metal failed to create the static quad index buffer.");
            fixed (ushort* source = quadIndices)
            {
                System.Buffer.MemoryCopy(source, (void*)buffer.Contents, byteCount, byteCount);
            }

            return buffer;
        }

        private static int Align(int value, int alignment)
        {
            int mask = alignment - 1;
            return (value + mask) & ~mask;
        }

        private void EnsureEncoder(int colorCount = 1)
        {
            // The 2D pipelines have no depth attachment. Preserve the color target across the pass boundary.
            if (meshPass || encoderColorCount != colorCount) EndEncoder();
            if (this.encoder != null)
            {
                return;
            }

            using MTLRenderPassDescriptor descriptor = CreateRenderPassDescriptor(MTLLoadAction.Load, Color.Black, colorCount);
            this.encoder = CreateEncoder(descriptor);
            encoderColorCount = colorCount;
        }

        private void EnsureDrawableFrameResources()
        {
            if (this.drawableAcquireAttempted)
            {
                return;
            }

            this.drawableAcquireAttempted = true;
            if (this.drawableView == null)
            {
                return;
            }

            long drawableStartTimestamp = this.timingCollector == null ? 0 : Stopwatch.GetTimestamp();
            this.drawable = this.drawableView.CurrentDrawable;
            this.drawableAcquireMilliseconds = this.timingCollector == null ? 0.0 : GetElapsedMilliseconds(drawableStartTimestamp, Stopwatch.GetTimestamp());
            this.drawableTexture = (this.drawable as ICAMetalDrawable)?.Texture;
            if (this.drawable != null)
            {
                EnsureCommandBuffer();
            }
        }

        private void EnsureCommandBuffer()
        {
            this.commandBuffer ??= this.commandQueue.CommandBuffer();
        }

        private IMTLRenderCommandEncoder? CreateEncoder(MTLRenderPassDescriptor descriptor)
        {
            if (this.commandBuffer == null)
            {
                return null;
            }

            IMTLRenderCommandEncoder? created = this.commandBuffer.CreateRenderCommandEncoder(descriptor);
            if (created != null)
            {
                InvalidateEncoderState();
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.RenderPasses++;
                }

                created.SetViewport(new MTLViewport(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight(), 0, 1));
            }

            return created;
        }

        private void EndEncoder()
        {
            meshPass = false;
            IMTLRenderCommandEncoder? endingEncoder = this.encoder;
            this.encoder = null;
            if (endingEncoder == null)
            {
                return;
            }

            try
            {
                endingEncoder.EndEncoding();
            }
            finally
            {
                endingEncoder.Dispose();
            }
        }

        private void InvalidateEncoderState()
        {
            this.appliedPipelineState = null;
            this.appliedFragmentTexture = null;
            this.appliedFragmentSampler = null;
            this.appliedScissorValid = false;
            foreach (RenderConstantCache cache in this.vertexConstantCaches)
            {
                cache.Invalidate();
            }

            foreach (RenderConstantCache cache in this.fragmentConstantCaches)
            {
                cache.Invalidate();
            }
        }

        private void ApplyPipelineState(IMTLRenderPipelineState pipelineState)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (ReferenceEquals(this.appliedPipelineState, pipelineState))
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.StateSubmissionElisions++;
                }

                return;
            }

            this.encoder.SetRenderPipelineState(pipelineState);
            this.appliedPipelineState = pipelineState;
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.PipelineStateSets++;
            }
        }

        private void ApplyFragmentTexture(IMTLTexture texture)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (ReferenceEquals(this.appliedFragmentTexture, texture))
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.StateSubmissionElisions++;
                }

                return;
            }

            this.encoder.SetFragmentTexture(texture, UIntPtr.Zero);
            this.appliedFragmentTexture = texture;
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.FragmentTextureSets++;
            }
        }

        private void ApplyFragmentSampler(IMTLSamplerState sampler)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (ReferenceEquals(this.appliedFragmentSampler, sampler))
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.StateSubmissionElisions++;
                }

                return;
            }

            this.encoder.SetFragmentSamplerState(sampler, UIntPtr.Zero);
            this.appliedFragmentSampler = sampler;
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.FragmentSamplerSets++;
            }
        }

        private void SetVertexBuffer(IMTLBuffer buffer, UIntPtr offset)
        {
            if (this.encoder == null)
            {
                return;
            }

            this.encoder.SetVertexBuffer(buffer, offset, UIntPtr.Zero);
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.VertexBufferSets++;
            }
        }

        private void SetVertexBytes(IntPtr bytes, int byteCount, int index)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (!this.vertexConstantCaches[index].UpdateBytes(new ReadOnlySpan<byte>((void*)bytes, byteCount)))
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.StateSubmissionElisions++;
                }

                return;
            }

            this.encoder.SetVertexBytes(bytes, (UIntPtr)byteCount, (UIntPtr)index);
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.VertexBytesCalls++;
            }
        }

        private void SetFragmentBytes(IntPtr bytes, int byteCount, int index)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (!this.fragmentConstantCaches[index].UpdateBytes(new ReadOnlySpan<byte>((void*)bytes, byteCount)))
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.StateSubmissionElisions++;
                }

                return;
            }

            this.encoder.SetFragmentBytes(bytes, (UIntPtr)byteCount, (UIntPtr)index);
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.FragmentBytesCalls++;
            }
        }

        private void ApplyScissorRect(MTLScissorRect scissorRect)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (this.appliedScissorValid && this.appliedScissorRect.X == scissorRect.X && this.appliedScissorRect.Y == scissorRect.Y && this.appliedScissorRect.Width == scissorRect.Width && this.appliedScissorRect.Height == scissorRect.Height)
            {
                if (this.frameStatsInterval > 0)
                {
                    this.frameStats.StateSubmissionElisions++;
                }

                return;
            }

            this.encoder.SetScissorRect(scissorRect);
            this.appliedScissorRect = scissorRect;
            this.appliedScissorValid = true;
            if (this.frameStatsInterval > 0)
            {
                this.frameStats.ScissorSets++;
            }
        }

        private MTLRenderPassDescriptor CreateRenderPassDescriptor(MTLLoadAction requestedLoadAction, Color clearColor, int colorCount = 1)
        {
            if (IsScreenTarget)
            {
                EnsureDrawableFrameResources();
            }
            else
            {
                EnsureCommandBuffer();
            }

            MTLRenderPassDescriptor descriptor = MTLRenderPassDescriptor.CreateRenderPassDescriptor();
            MTLRenderPassColorAttachmentDescriptor attachment = descriptor.ColorAttachments[0];
            attachment.Texture = IsScreenTarget ? this.drawableTexture : GetTexture(this.currentContext.Image).Texture;
            attachment.LoadAction = IsScreenTarget && this.screenPassHasLoaded ? MTLLoadAction.Load : requestedLoadAction;
            attachment.StoreAction = MTLStoreAction.Store;
            if (this.multisampleTarget?.MultisampleColor is { } multisample)
            {
                attachment.ResolveTexture = attachment.Texture;
                attachment.Texture = multisample;
                attachment.StoreAction = MTLStoreAction.StoreAndMultisampleResolve;
            }
            for (int i = 1; i < colorCount; i++)
            {
                var target = GetTexture(currentContext.GetTarget(i));
                if (!target.IsRenderTarget) throw new ArgumentException("Invalid Metal render attachment.");
                var extra = descriptor.ColorAttachments[i];
                extra.Texture = target.Texture;
                extra.LoadAction = MTLLoadAction.Load;
                extra.StoreAction = MTLStoreAction.Store;
            }
            attachment.ClearColor = new MTLClearColor(ToFloat(clearColor.Red), ToFloat(clearColor.Green), ToFloat(clearColor.Blue), ToFloat(clearColor.Alpha));
            if (IsScreenTarget)
            {
                this.screenPassHasLoaded = true;
            }

            return descriptor;
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            Rect nextRect = enabled ? rect : default;
            if (this.frameStatsInterval > 0 && (this.currentScissorEnabled != enabled || this.currentScissorRect != nextRect))
            {
                this.frameStats.ScissorSwitches++;
            }

            this.currentScissorEnabled = enabled;
            this.currentScissorRect = nextRect;
        }

        private void ApplyScissorToEncoder(bool enabled, Rect scissorRect)
        {
            if (this.encoder == null)
            {
                return;
            }

            if (!enabled || scissorRect.Width <= 0 || scissorRect.Height <= 0)
            {
                ApplyScissorRect(new MTLScissorRect { X = 0, Y = 0, Width = (nuint)GetCurrentTargetWidth(), Height = (nuint)GetCurrentTargetHeight() });
                return;
            }

            Rect rect = scissorRect.Intersection(new Rect(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight()));
            ApplyScissorRect(new MTLScissorRect { X = (nuint)Math.Max(0, rect.X), Y = (nuint)Math.Max(0, rect.Y), Width = (nuint)Math.Max(0, rect.Width), Height = (nuint)Math.Max(0, rect.Height) });
        }

        private bool IsFullTargetScissor(Rect rect)
        {
            return rect.Width > 0 && rect.Height > 0 && rect.X <= 0 && rect.Y <= 0 && rect.X + rect.Width >= GetCurrentTargetWidth() && rect.Y + rect.Height >= GetCurrentTargetHeight();
        }

        private int GetCurrentTargetWidth()
        {
            return this.currentTargetWidth;
        }

        private int GetCurrentTargetHeight()
        {
            return this.currentTargetHeight;
        }

        private void RefreshCurrentTargetMetrics()
        {
            if (this.currentContext.IsScreen)
            {
                this.currentTargetWidth = Math.Max(1, BackBufferWidth);
                this.currentTargetHeight = Math.Max(1, BackBufferHeight);
                ScreenScales? scales = Context.ScreenScales;
                this.currentScreenScaleEnabled = scales != null;
                if (scales != null)
                {
                    this.currentScreenScaleRatioX = scales.ScaleRatioX;
                    this.currentScreenScaleRatioY = scales.ScaleRatioY;
                    this.currentScreenTranslationX = scales.TranslationX;
                    this.currentScreenTranslationY = scales.TranslationY;
                }
                else
                {
                    this.currentScreenScaleRatioX = this.currentScreenScaleRatioY = 1f;
                    this.currentScreenTranslationX = 0f;
                    this.currentScreenTranslationY = 0f;
                }

                return;
            }

            this.currentTargetWidth = Math.Max(1, this.currentContext.Image?.Width ?? BackBufferWidth);
            this.currentTargetHeight = Math.Max(1, this.currentContext.Image?.Height ?? BackBufferHeight);
            this.currentScreenScaleEnabled = false;
            this.currentScreenScaleRatioX = this.currentScreenScaleRatioY = 1f;
            this.currentScreenTranslationX = 0f;
            this.currentScreenTranslationY = 0f;
        }

        private Transform2D? GetCurrentTransform()
        {
            if (!this.currentContext.IsScreen)
            {
                return null;
            }

            return Context.TransformStack.Count > 0 ? Context.TransformStack.Peek() : null;
        }

        private bool RefreshCurrentTransform()
        {
            ulong transformStackVersion = Context.TransformStackVersion;
            if (this.currentTransformStackVersion == transformStackVersion)
            {
                return false;
            }

            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = transformStackVersion;
            this.cachedBatchClipValid = false;
            return true;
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

        private static MTLStorageMode GetTextureStorageMode(bool renderTarget)
        {
            if (renderTarget)
            {
                return MTLStorageMode.Private;
            }

            if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
            {
                // Apple MTLResource.h 允许 Mac Catalyst 13.0+；Intel 独显需要 Managed 纹理存储。
#pragma warning disable CA1416
                return MTLStorageMode.Managed;
#pragma warning restore CA1416
            }

            return MTLStorageMode.Shared;
        }

        private static byte[] ConvertPackedAbgrToRgba(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                uint value = unchecked((uint)data[i]);
                rgba[dst] = (byte)(value & 0xFF);
                rgba[dst + 1] = (byte)((value >> 8) & 0xFF);
                rgba[dst + 2] = (byte)((value >> 16) & 0xFF);
                rgba[dst + 3] = (byte)(value >> 24);
            }

            return rgba;
        }

        private static byte[] ConvertPackedArgbToRgba(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                uint value = unchecked((uint)data[i]);
                rgba[dst] = (byte)((value >> 16) & 0xFF);
                rgba[dst + 1] = (byte)((value >> 8) & 0xFF);
                rgba[dst + 2] = (byte)(value & 0xFF);
                rgba[dst + 3] = (byte)(value >> 24);
            }

            return rgba;
        }

        private static byte[] RgbaToBgra(ReadOnlySpan<byte> rgba, int width, int height)
        {
            int byteCount = checked(width * height * 4);
            byte[] bgra = new byte[byteCount];
            int count = Math.Min(byteCount, rgba.Length);
            for (int i = 0; i + 3 < count; i += 4)
            {
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = rgba[i + 3];
            }

            return bgra;
        }




        private static byte Expand4(int value)
        {
            return (byte)((value << 4) | value);
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.cursorCache.Clear();
            this.whitePixelImage?.Dispose();
            this.whitePixelImage = null;
            this.whitePixel?.Dispose();
            EndEncoder();
            ReleaseUnsubmittedVertexUploadFrame();
            this.commandBuffer?.Dispose();
            this.commandBuffer = null;
            this.drawableTexture?.Dispose();
            this.drawableTexture = null;
            this.drawable?.Dispose();
            this.drawable = null;
            WaitForVertexUploadFrames();
            foreach (List<IMTLBuffer> frameBuffers in this.vertexUploadBuffers)
            {
                foreach (IMTLBuffer buffer in frameBuffers)
                {
                    buffer.Dispose();
                }

                frameBuffers.Clear();
            }

            this.quadIndexBuffer.Dispose();
            DisposeMeshResources();
            this.samplerState.Dispose();
            foreach (var pipeline in this.multisampleBatchPipelines.Values) pipeline.Dispose();
            this.multisampleBatchPipelines.Clear();
            foreach (IMTLRenderPipelineState pipeline in this.renderEffectPipelines.Values)
            {
                pipeline.Dispose();
            }

            this.renderEffectPipelines.Clear();
            this.sourceAlphaDestinationAlphaPipeline.Dispose();
            this.screenPipeline.Dispose();
            this.multiplyPipeline.Dispose();
            this.blendPipeline.Dispose();
            this.replacePipeline.Dispose();
            this.commandQueue.Dispose();
        }

        private const string ShaderSource = """
        #include <metal_stdlib>
        using namespace metal;
        struct VertexIn { packed_float2 position; packed_float2 texCoord; uchar4 color; };
        struct VertexOut { float4 position [[position]]; float2 texCoord; float4 color; };
        vertex VertexOut vertex_main(const device VertexIn* vertices [[buffer(0)]], uint vid [[vertex_id]])
        {
            VertexIn input = vertices[vid];
            VertexOut output;
            output.position = float4(input.position, 0.0, 1.0);
            output.texCoord = input.texCoord;
            output.color = float4(input.color) / 255.0;
            return output;
        }
        fragment float4 fragment_main(VertexOut input [[stage_in]], texture2d<float> texture [[texture(0)]], sampler textureSampler [[sampler(0)]])
        {
            return input.color * texture.sample(textureSampler, input.texCoord);
        }
        """;
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private readonly struct MetalVertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly byte R;
            public readonly byte G;
            public readonly byte B;
            public readonly byte A;
            public MetalVertex(float x, float y, float u, float v, byte r, byte g, byte b, byte a)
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

        private readonly record struct VertexColor(byte R, byte G, byte B, byte A);
        private readonly record struct TextureRegion(float OffsetX, float OffsetY, float ScaleX, float ScaleY, float TexelX, float TexelY, float FlipY);
        private struct PendingDrawCommand
        {
            public IMTLRenderPipelineState? RenderEffectPipeline;
            public Image[]? Textures;
            public int RenderEffectParameterSnapshotIndex;
            public int FirstVertex;
            public int VertexCount;
            public MetalPrimitiveKind PrimitiveKind;
            public MetalTexture? Texture;
            public int DrawMode;
            public bool Replace;
            public bool ScissorEnabled;
            public Rect ScissorRect;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct MetalFloat4
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float W;
            public MetalFloat4(float x, float y, float z, float w)
            {
                this.X = x;
                this.Y = y;
                this.Z = z;
                this.W = w;
            }
        }

        private struct MetalFrameStats
        {
            public MetalFrameStats(long frameNumber, int targetWidth, int targetHeight)
            {
                this.FrameNumber = frameNumber;
                this.TargetWidth = targetWidth;
                this.TargetHeight = targetHeight;
            }

            public long FrameNumber;
            public int TargetWidth;
            public int TargetHeight;
            public int Flushes;
            public int FlushRequests;
            public int EmptyFlushes;
            public int DroppedFlushes;
            public int DrawCalls;
            public int RenderPasses;
            public int PresentFlushes;
            public int EndFrameFlushes;
            public int DrawBoundaryFlushes;
            public int TextureUploadFlushes;
            public int TextureReadbackFlushes;
            public int ContextSwitchFlushes;
            public int ClearFlushes;
            public int StateChangeFlushes;
            public int CapacityFlushes;
            public int OtherFlushes;
            public int TextureSwitches;
            public int ScissorSwitches;
            public int BlendSwitches;
            public int PrimitiveSwitches;
            public int OffsetSwitches;
            public int TransformSwitches;
            public int ContextSwitches;
            public int FullScissorElisions;
            public int PipelineStateSets;
            public int FragmentTextureSets;
            public int FragmentSamplerSets;
            public int VertexBufferSets;
            public int VertexBytesCalls;
            public int FragmentBytesCalls;
            public int ScissorSets;
            public int StateSubmissionElisions;
            public int TextureUploadCalls;
            public int UploadBufferAllocations;
            public int UploadBufferReplacements;
            public int QuadCount;
            public int TriangleVertexCount;
            public int ColorTriangleCount;
            public int MaxBatchVertices;
            public int MaxBatchIndices;
            public long VertexUploadBytes;
            public long TextureUploadBytes;
            public long UploadBufferAllocatedBytes;
            public long VertexCount;
            public long IndexCount;
        }

        internal sealed class MetalTexture : IDisposable
        {
            public MetalTexture(IMTLTexture texture, int width, int height, MTLPixelFormat pixelFormat, bool isRenderTarget)
            {
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                Width = width;
                Height = height;
                PixelFormat = pixelFormat;
                IsRenderTarget = isRenderTarget;
            }

            public IMTLTexture Texture { get; private set; }
            public int Width { get; }
            public int Height { get; }
            public MTLPixelFormat PixelFormat { get; }
            public bool IsRenderTarget { get; }
            public IMTLTexture? MeshDepth;
            public IMTLTexture? MultisampleColor;
            public bool IsDisposed => Texture == null;

            public void Dispose()
            {
                MeshDepth?.Dispose();
                MeshDepth = null;
                MultisampleColor?.Dispose();
                MultisampleColor = null;
                Texture?.Dispose();
                Texture = null!;
            }
        }

        internal sealed class MetalDeviceImage : DeviceImage
        {
            private readonly MetalGraphicsDriver driver;
            private readonly bool ownsTexture;
            public MetalDeviceImage(MetalGraphicsDriver driver, MetalTexture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (texture.MultisampleColor != null)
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

            public MetalTexture Texture { get; private set; }
            internal MetalGraphicsDriver Owner => driver;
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

                byte[] textureData = this.driver.ReadTextureData(Texture);
                this.Bits = new int[Texture.Width * Texture.Height];
                for (int i = 0, src = 0; i < this.Bits.Length && src + 3 < textureData.Length; i++, src += 4)
                {
                    this.Bits[i] = Texture.PixelFormat == MTLPixelFormat.BGRA8Unorm ? ((textureData[src + 3] << 24) | (textureData[src + 2] << 16) | (textureData[src + 1] << 8) | textureData[src]) : ((textureData[src + 3] << 24) | (textureData[src] << 16) | (textureData[src + 1] << 8) | textureData[src + 2]);
                }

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
                MetalTexture? texture = Texture;
                int[]? bits = this.Bits;
                bool uploadNativeData = this.LockCount == 1 && bits != null && texture != null && !texture.IsDisposed;
                base.Unlock();
                if (!uploadNativeData)
                {
                    return;
                }

                MetalTexture uploadTexture = texture!;
                byte[] rgba = ConvertPackedArgbToRgba(bits!, uploadTexture.Width, uploadTexture.Height);
                this.driver.UploadRgbaTextureData(uploadTexture, 0, 0, uploadTexture.Width, uploadTexture.Height, rgba);
                SetNativeData(uploadTexture, this.NativeDataExplicit);
            }

            public override void FillRect(Rect rect, Color color, int drawMode)
            {
                this.driver.RenderDevice.FillRect(rect, color, drawMode);
            }

            public override void ClearRect(Rect rect)
            {
                this.driver.RenderDevice.ClearRect(rect);
            }

            public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
            {
                this.driver.RenderDevice.Blt(image, x, y, srcRect, color, drawMode);
            }

            public override void BltF(Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode)
            {
                this.driver.RenderDevice.BltF(image, x, y, srcRect, clipRect, color, drawMode);
            }

            public override void BltRotated(Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode, double rot, float rotCenterX, float rotCenterY)
            {
                this.driver.RenderDevice.BltRotated(image, x, y, srcRect, clipRect, color, drawMode, rot, rotCenterX, rotCenterY);
            }

            public override void StretchBlt(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
            {
                this.driver.RenderDevice.BltStretched(image, destRect, srcRect, clipRect, color, drawMode, fastStretch, false);
            }

            public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
            {
                this.driver.RenderDevice.BltMirror(image, x, y, srcRect, color, drawMode);
            }

            public override void StretchBltMirror(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
            {
                this.driver.RenderDevice.BltStretched(image, destRect, srcRect, clipRect, color, drawMode, fastStretch, true);
            }

            public override void BltMatrix(Image image, float x, float y, ref Transform2D matrix, Rect clipRect, Color color, int drawMode, Rect srcRect, bool blend)
            {
                this.driver.RenderDevice.BltMatrix(image, x, y, ref matrix, clipRect, color, drawMode, srcRect, blend);
            }

            public override void BltTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Rect clipRect, Color color, int drawMode, float tx, float ty, bool blend)
            {
                this.driver.RenderDevice.BltTriangles(texture, vertices, numTriangles, clipRect, color, drawMode, tx, ty, blend);
            }

            public override void Dispose()
            {
                if (this.ownsTexture)
                {
                    if (Texture is { MultisampleColor: not null } multisampled && !this.driver.disposed)
                        this.driver.InvokeOnMainThread(() => this.driver.DisposeMultisampleTarget(multisampled));
                    else
                        Texture?.Dispose();
                }

                Texture = null!;
                SetNativeData(null, this.NativeDataExplicit);
                base.Dispose();
            }
        }
    }
}
