using WindEngine.Display;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;

namespace WindEngine.Graphics.Rendering
{
    public sealed class RenderContext : IDisposable
    {
        internal GraphicsPool GraphicsPool { get; }
        public RenderTargetPool RenderTargets { get; }
        public RenderTargetLease BorrowRenderTarget(int width, int height, bool enableMsaa = false) =>
            RenderTargets.Borrow(width, height, enableMsaa);
        internal bool IsDisposed => disposed;
        public IGraphicsDriver GraphicsDriver { get; }
        public GraphicsMemory Memory => RenderDevice.Memory;
        public GraphicsCapabilities Capabilities => GraphicsDriver.GetCapabilities();
        public RenderDevice RenderDevice => GraphicsDriver.RenderDevice;
#nullable enable annotations
        public ComputeDevice? ComputeDevice => GraphicsDriver.ComputeDevice;
#nullable restore annotations
        public Image WhiteImage { get; }
        internal bool SpriteBatchBegan { get; set; }
        internal Stack<Transform2D> TransformStack { get; } = new();
        internal ulong TransformStackVersion { get; private set; }
        public int ScreenWidth => GraphicsDriver.BackBufferWidth;
        public int ScreenHeight => GraphicsDriver.BackBufferHeight;
        public bool SupportsRenderEffects => GraphicsDriver.SupportsRenderEffects;

        /// <summary>The entire application's render resolution. Changes take effect when drawing the next frame.</summary>
        public FrameRenderResolution FrameResolution { get; set; }
        /// <summary>Requests 4× MSAA with depth for reduced-resolution frames when supported.</summary>
        public bool FrameMultisampling { get; set; }
        /// <summary>The frame's pixel size, independent of the logical viewport and the output window.</summary>
        public (int Width, int Height) FrameRenderSize => frame?.Size ??
            FrameResolution.GetSize(Math.Max(1, ScreenWidth), Math.Max(1, ScreenHeight));

        private sealed record Output(ViewportTransform Transform, FRect Area, Color? Bars, Rect Clip)
        {
            internal RenderTargetTransform Native { get; } = new((float)Transform.ScaleX, (float)Transform.ScaleY,
                (float)Transform.OffsetX, (float)Transform.OffsetY);
        }

        private readonly record struct Frame((int Width, int Height) Size, RenderTargetTransform Mapping, FRect Area, Color? Bars);

        private Output output = new(ViewportTransform.Identity, default, null, default);
        private Frame? frame;
        private DeviceImage frameTarget;
        // Embedded compositors can attach a fresh texture to the same FBO between game draws.
        internal bool RetainAppFrame { get; set; }
        private bool HasActiveFrameTarget => frame.HasValue && frameTarget != null;
        internal Rect LogicalClipBounds => output.Clip;
        private bool disposed;
        public RenderContext(IGraphicsDriver driver)
        {
            GraphicsDriver = driver ?? throw new ArgumentNullException(nameof(driver));
            if (driver.RenderDevice.Context != null)
            {
                throw new InvalidOperationException("Renderer already has an owner.");
            }

            GraphicsPool = new GraphicsPool(this);
            RenderTargets = new RenderTargetPool(this);
            driver.RenderDevice.Context = this;
            try
            {
                Memory.Attach(driver);
                WhiteImage = driver.CreateImage(1, 1);
                driver.SetImageData(WhiteImage, new[] { unchecked((int)0xFFFFFFFF) });
            }
            catch (Exception error)
            {
                Memory.Detach();
                driver.RenderDevice.Context = null;
                throw DisposalBatch.Preserve(error, () => WhiteImage?.Dispose());
            }
        }

        /// <summary>Creates a retained surface. Call DrawingContext.PrepareForReuse before releasing its target.</summary>
        public DrawingContext CreateGraphics(Image? target = null) => GraphicsPool.Create(SingleTarget(target));

        /// <summary>Temporarily draws to the screen or an image. Dispose the scope before sampling the image.</summary>
        public GraphicsScope BorrowGraphics(Image? target = null) => GraphicsPool.Borrow(SingleTarget(target));

        private RenderTargetBinding SingleTarget(Image target)
        {
            BclCompat.ThrowIfDisposed(disposed, this);
            if (target == null) return RenderTargetBinding.Screen;
            var binding = new RenderTargetBinding(target);
            binding.Validate(RenderDevice);
            return binding;
        }

        internal RenderTargetBinding ResolveFrameTarget(RenderTargetBinding target)
            => HasActiveFrameTarget && target.IsLogicalScreen ? new(frameTarget) : target;

        internal void SetOutput(ViewportTransform transform, FRect content, Color? bars, Rect logicalBounds)
        {
            // Drawing may clip before applying a translated or scaled game camera.
            output = new(transform, content, bars, logicalBounds.Inflate(logicalBounds.Width / 2, logicalBounds.Height / 2));
        }

        internal RenderTargetTransform? GetTargetTransform(RenderTargetBinding target)
            => target.IsLogicalScreen ? frame?.Mapping ?? output.Native :
                HasActiveFrameTarget && ReferenceEquals(target.Image, frameTarget) ? frame.Value.Mapping : null;

        internal Transform2D? GetTargetCamera(RenderTargetBinding target) =>
            GetTargetTransform(target).HasValue ? CurrentTransform : null;

        internal Rect MapClip(RenderTargetBinding target, Rect clip, Transform2D? camera) =>
            RenderTargetTransform.Clip(clip, GetTargetTransform(target), camera,
                target.Image?.Width ?? ScreenWidth, target.Image?.Height ?? ScreenHeight);

        internal void BeginAppFrame()
        {
            Memory.BeginFrame();
            int outputWidth = Math.Max(1, ScreenWidth), outputHeight = Math.Max(1, ScreenHeight);
            var (width, height) = FrameResolution.GetSize(outputWidth, outputHeight);
            var window = output;
            FRect area = window.Bars.HasValue ? window.Area : new(0, 0, outputWidth, outputHeight);
            void DrawDirectly()
            {
                var unused = frameTarget;
                frameTarget = null;
                unused?.Dispose();
                frame = new((outputWidth, outputHeight), window.Native, area, null);
            }

            if (!RetainAppFrame && !window.Bars.HasValue && width == outputWidth && height == outputHeight)
            {
                DrawDirectly();
                return;
            }

            // A fitted viewport uses the same app frame target as render-resolution scaling, sized to its visible area.
            int targetWidth = Math.Max(1, (int)Math.Round(area.Width * width / outputWidth));
            int targetHeight = Math.Max(1, (int)Math.Round(area.Height * height / outputHeight));
            int samples = FrameMultisampling ? IMultisampleRenderTargetDriver.SampleCount : 1;
            bool needsTarget = frameTarget == null || frameTarget.Width != targetWidth || frameTarget.Height != targetHeight ||
                frameTarget.RequestedSampleCount != samples;
            if (needsTarget)
            {
                // An optional frame surface may be unavailable or exceed the limit after POT padding.
                var caps = Capabilities;
                if (!caps.QueryTexture(targetWidth, targetHeight, TextureUsage.RenderTarget).Available)
                {
                    DrawDirectly();
                    return;
                }
                var previous = frameTarget;
                frameTarget = AllocateSceneTarget(targetWidth, targetHeight, samples, caps.Targets);
                previous?.Dispose();
            }

            var mapping = RenderTargetTransform.FromOutput(window.Transform, area, targetWidth, targetHeight);
            frame = new((width, height), mapping, area, window.Bars);
            RenderDevice.BindTargets(RenderTargetBinding.Screen);
            if (needsTarget)
                RenderDevice.Clear(Color.Transparent);
        }

        internal void CompositeAppFrame()
        {
            if (!HasActiveFrameTarget) return;
            CompositeFrame(frame.Value.Area, frame.Value.Bars);
        }

        internal bool ReplayAppFrame()
        {
            if (!RetainAppFrame || frameTarget == null || frame.HasValue) return false;
            var area = output.Bars.HasValue ? output.Area : new FRect(0, 0, ScreenWidth, ScreenHeight);
            try { CompositeFrame(area, output.Bars); }
            finally { RenderDevice.BindTargets(RenderTargetBinding.Screen); }
            return true;
        }

        private void CompositeFrame(FRect area, Color? bars)
        {
            RenderDevice.BindTargets(RenderTargetBinding.Output);
            GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            try
            {
                // The frame is premultiplied. Transparent output preserves its alpha when there are no bars.
                RenderDevice.Clear(bars ?? Color.Transparent);
                RenderDevice.BltStretched(frameTarget, area, new Rect(0, 0, frameTarget.Width, frameTarget.Height),
                    area, Color.White, (int)DrawMode.Normal, fastStretch: false, mirror: false);
            }
            finally { GraphicsDriver.EndFrame(); }
        }

        internal void EndAppFrame()
        {
            bool resetTarget = HasActiveFrameTarget;
            frame = null;
            if (resetTarget) RenderDevice.BindTargets(RenderTargetBinding.Screen);
            try { RenderTargets.EndFrame(); }
            finally { Memory.EndFrame(); }
        }

        /// <summary>Creates a single-color scene target. When enabled, requests 4× MSAA with depth and falls back to 1×.</summary>
        /// <remarks>Draw to the target with <see cref="CreateGraphics(Image)"/> and then draw the result as an image.
        /// Multisampled targets accept GPU drawing and expose their resolved color via normal sampling and readback.</remarks>
        public DeviceImage CreateSceneRenderTarget(int width, int height, bool enableMsaa = false)
        {
            BclCompat.ThrowIfDisposed(this.disposed, this);
            BclCompat.ThrowIfNegativeOrZero(width);
            BclCompat.ThrowIfNegativeOrZero(height);
            int requestedSamples = enableMsaa ? IMultisampleRenderTargetDriver.SampleCount : 1;
            var caps = Capabilities;
            caps.QueryTexture(width, height, TextureUsage.RenderTarget).Require(width, height);
            return AllocateSceneTarget(width, height, requestedSamples, caps.Targets);
        }

        private DeviceImage AllocateSceneTarget(int width, int height, int requestedSamples, TargetCapabilities targets)
        {
            DeviceImage multisampled = requestedSamples > 1 && targets.Msaa4x != FeatureSupport.Unsupported
                && GraphicsDriver is IMultisampleRenderTargetDriver driver
                ? driver.TryCreateMultisampleRenderTarget(width, height) : null;
            DeviceImage target = multisampled ?? GraphicsDriver.CreateRenderTarget(width, height);
            target.RequestedSampleCount = requestedSamples;
            target.ActualSampleCount = multisampled != null ? requestedSamples : 1;
            return target;
        }

        /// <summary>Creates a drawing surface with simultaneous color outputs in shader target order.</summary>
        public DrawingContext CreateGraphics(Image first, Image second, params Image[] additional)
            => GraphicsPool.Create(ColorTargets(first, second, additional));

        /// <summary>Temporarily draws to simultaneous color outputs in shader target order.</summary>
        public GraphicsScope BorrowGraphics(Image first, Image second, params Image[] additional)
            => GraphicsPool.Borrow(ColorTargets(first, second, additional));

        private RenderTargetBinding ColorTargets(Image first, Image second, Image[] additional)
        {
            BclCompat.ThrowIfDisposed(this.disposed, this);
            BclCompat.ThrowIfNull(additional);
            var binding = new RenderTargetBinding([first, second, .. additional]);
            binding.Validate(RenderDevice);
            return binding;
        }

        public Transform2D? CurrentTransform => TransformStack.TryPeek(out var current) ? current : null;
        internal void MarkTransformStackChanged() => TransformStackVersion++;
        public void FlushDraws() => GraphicsDriver.FlushDraws();
        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(GraphicsPool.Clear);
            cleanup.Run(RenderTargets.Clear);
            cleanup.Dispose(frameTarget);
            cleanup.Run(() => WhiteImage?.Dispose());
            Memory.Detach();
            cleanup.Dispose(GraphicsDriver);
            GraphicsDriver.RenderDevice.Context = null;
            cleanup.ThrowIfFailed("Render context cleanup failed.");
        }
    }

    public interface IMultisampleRenderTargetDriver
    {
        const int SampleCount = 4;

        // Returns null when 4× color, resolve, or depth is unsupported.
        DeviceImage? TryCreateMultisampleRenderTarget(int width, int height);
    }
}
