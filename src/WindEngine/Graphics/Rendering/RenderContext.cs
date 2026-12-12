using WindEngine.Drawing;
using WindEngine.Text.Unicode;

namespace WindEngine
{
    public sealed class RenderContext : IDisposable
    {
        internal GraphicsPool GraphicsPool { get; }
        internal bool IsDisposed => disposed;
        internal DictionaryLineBreaks DictionaryBreaks { get; set; }
        public IGraphicsDriver GraphicsDriver { get; }
        public RenderDevice RenderDevice => GraphicsDriver.RenderDevice;
        public ComputeDevice ComputeDevice => GraphicsDriver.ComputeDevice;
        public ScreenScales ScreenScales { get; } = new();
        public Image WhiteImage { get; }
        public bool SpriteBatchBegan { get; set; }
        public Stack<Transform2D> TransformStack { get; } = new();
        public ulong TransformStackVersion { get; private set; }
        public int ScreenWidth => GraphicsDriver.BackBufferWidth;
        public int ScreenHeight => GraphicsDriver.BackBufferHeight;
        public bool SupportsRenderEffects => GraphicsDriver.SupportsRenderEffects;

        /// <summary>The entire application's render resolution. Changes take effect when drawing the next frame.</summary>
        public FrameRenderResolution FrameResolution { get; set; }
        /// <summary>Requests 4× MSAA with depth for reduced-resolution frames when supported.</summary>
        public bool FrameMultisampling { get; set; }
        /// <summary>The frame's pixel size, independent of the logical viewport and the output window.</summary>
        public (int Width, int Height) FrameRenderSize => drawingFrameSize ??
            FrameResolution.GetSize(Math.Max(1, ScreenWidth), Math.Max(1, ScreenHeight));

        private readonly ScreenScales frameScales = new();
        private DeviceImage frameTarget;
        private (int Width, int Height)? drawingFrameSize;
        private FRect frameOutputBounds;
        private Color? frameBarColor;
        private bool HasActiveFrameTarget => drawingFrameSize.HasValue && frameTarget != null;
        private bool disposed;
        public RenderContext(IGraphicsDriver driver)
        {
            GraphicsDriver = driver ?? throw new ArgumentNullException(nameof(driver));
            if (driver.RenderDevice.Context != null)
            {
                throw new InvalidOperationException("Renderer already has an owner.");
            }

            GraphicsPool = new GraphicsPool(this);
            driver.RenderDevice.Context = this;
            try
            {
                WhiteImage = driver.CreateImage(1, 1);
                driver.SetImageData(WhiteImage, new[] { unchecked((int)0xFFFFFFFF) });
                ScreenScales.Init(Math.Max(1, ScreenWidth), Math.Max(1, ScreenHeight), Math.Max(1, ScreenWidth), Math.Max(1, ScreenHeight));
            }
            catch (Exception error)
            {
                driver.RenderDevice.Context = null;
                throw DisposalBatch.Preserve(error, () => WhiteImage?.Dispose());
            }
        }

        /// <summary>Creates a retained surface. Call Graphics.PrepareForReuse before releasing its target.</summary>
        public Graphics CreateGraphics(Image target = null) => GraphicsPool.Create(SingleTarget(target));

        /// <summary>Temporarily draws to the screen or an image. Dispose the scope before sampling the image.</summary>
        public GraphicsScope BorrowGraphics(Image target = null) => GraphicsPool.Borrow(SingleTarget(target));

        private HRenderContext SingleTarget(Image target)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (target == null || ReferenceEquals(target, WhiteImage)) return HRenderContext.Screen;
            if (target.IsDisposed || target is not DeviceImage { IsDisposed: false, IsRenderTarget: true } device ||
                !ReferenceEquals(device.GraphicsDriver?.RenderDevice, RenderDevice))
                throw new ArgumentException("Expected a live device render target.", nameof(target));
            return new(target);
        }

        internal HRenderContext ResolveFrameTarget(HRenderContext target)
            => HasActiveFrameTarget && target.IsLogicalScreen ? new(frameTarget) : target;

        internal ScreenScales GetTargetScales(HRenderContext target)
            => target.IsLogicalScreen ? ScreenScales :
                HasActiveFrameTarget && ReferenceEquals(target.Image, frameTarget) ? frameScales : null;

        // Some native clear commands already take output pixels. Retain that convention on the reduced target.
        internal Rect MapOutputClearRect(HRenderContext target, Rect rect)
        {
            if (!HasActiveFrameTarget || !ReferenceEquals(target.Image, frameTarget)) return rect;

            double xScale = (double)frameTarget.Width / frameOutputBounds.Width;
            double yScale = (double)frameTarget.Height / frameOutputBounds.Height;
            int left = (int)Math.Floor((rect.X - frameOutputBounds.X) * xScale);
            int top = (int)Math.Floor((rect.Y - frameOutputBounds.Y) * yScale);
            int right = (int)Math.Ceiling((rect.X + (double)rect.Width - frameOutputBounds.X) * xScale);
            int bottom = (int)Math.Ceiling((rect.Y + (double)rect.Height - frameOutputBounds.Y) * yScale);
            return new(left, top, right - left, bottom - top);
        }

        internal void BeginAppFrame()
        {
            int outputWidth = Math.Max(1, ScreenWidth), outputHeight = Math.Max(1, ScreenHeight);
            var (width, height) = FrameResolution.GetSize(outputWidth, outputHeight);
            bool letterbox = ScreenScales.ClipsToContent;
            frameOutputBounds = letterbox ? ScreenScales.ContentPixels : new FRect(0, 0, outputWidth, outputHeight);
            frameBarColor = letterbox ? ScreenScales.BarColor : null;
            if (!letterbox && width == outputWidth && height == outputHeight)
            {
                var unused = frameTarget;
                frameTarget = null;
                unused?.Dispose();
                drawingFrameSize = (width, height);
                return;
            }

            // A fitted viewport uses the same app frame target as render-resolution scaling, sized to its visible area.
            int targetWidth = Math.Max(1, (int)Math.Round(frameOutputBounds.Width * width / outputWidth));
            int targetHeight = Math.Max(1, (int)Math.Round(frameOutputBounds.Height * height / outputHeight));
            int samples = FrameMultisampling ? IMultisampleRenderTargetDriver.SampleCount : 1;
            bool needsTarget = frameTarget == null || frameTarget.Width != targetWidth || frameTarget.Height != targetHeight ||
                frameTarget.RequestedSampleCount != samples;
            if (needsTarget)
            {
                var previous = frameTarget;
                frameTarget = CreateSceneRenderTarget(targetWidth, targetHeight, FrameMultisampling);
                previous?.Dispose();
            }

            frameScales.MapToRenderTarget(ScreenScales, targetWidth, targetHeight, frameOutputBounds);
            drawingFrameSize = (width, height);
            RenderDevice.SetCurrentContext(HRenderContext.Screen);
            if (needsTarget)
                RenderDevice.Clear(Color.Transparent);
        }

        internal void CompositeAppFrame()
        {
            if (!HasActiveFrameTarget) return;
            RenderDevice.SetCurrentContext(HRenderContext.Output);
            GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            try
            {
                // The frame is premultiplied. Transparent output preserves its alpha when there are no bars.
                RenderDevice.Clear(frameBarColor ?? Color.Transparent);
                FRect output = frameOutputBounds;
                RenderDevice.BltStretched(frameTarget, output, new Rect(0, 0, frameTarget.Width, frameTarget.Height),
                    output, Color.White, (int)DrawMode.Normal, fastStretch: false, mirror: false);
            }
            finally { GraphicsDriver.EndFrame(); }
        }

        internal void EndAppFrame()
        {
            bool resetTarget = HasActiveFrameTarget;
            drawingFrameSize = null;
            if (resetTarget) RenderDevice.SetCurrentContext(HRenderContext.Screen);
        }

        /// <summary>Creates a single-color scene target. When enabled, requests 4× MSAA with depth and falls back to 1×.</summary>
        /// <remarks>Draw to the target with <see cref="CreateGraphics(Image)"/> and then draw the result as an image.
        /// Multisampled targets accept GPU drawing and expose their resolved color via normal sampling and readback.</remarks>
        public DeviceImage CreateSceneRenderTarget(int width, int height, bool enableMsaa = false)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            int requestedSamples = enableMsaa ? IMultisampleRenderTargetDriver.SampleCount : 1;
            DeviceImage multisampled = enableMsaa && GraphicsDriver is IMultisampleRenderTargetDriver driver
                ? driver.TryCreateMultisampleRenderTarget(width, height) : null;
            DeviceImage target = multisampled ?? GraphicsDriver.CreateRenderTarget(width, height);
            target.RequestedSampleCount = requestedSamples;
            target.ActualSampleCount = multisampled != null ? requestedSamples : 1;
            return target;
        }

        /// <summary>Creates a drawing surface with simultaneous color outputs in shader target order.</summary>
        public Graphics CreateGraphics(Image first, Image second, params Image[] additional)
            => GraphicsPool.Create(ColorTargets(first, second, additional));

        /// <summary>Temporarily draws to simultaneous color outputs in shader target order.</summary>
        public GraphicsScope BorrowGraphics(Image first, Image second, params Image[] additional)
            => GraphicsPool.Borrow(ColorTargets(first, second, additional));

        private HRenderContext ColorTargets(Image first, Image second, Image[] additional)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            ArgumentNullException.ThrowIfNull(additional);
            if (additional.Length + 2 > GraphicsDriver.MaxColorTargets)
                throw new NotSupportedException($"The device supports {GraphicsDriver.MaxColorTargets} simultaneous color targets.");
            Image[] targets = [first, second, .. additional];
            for (int i = 0; i < targets.Length; i++)
            {
                Image target = targets[i] ?? throw new ArgumentNullException(nameof(additional));
                ObjectDisposedException.ThrowIf(target.IsDisposed, target);
                if (target is DeviceImage { ActualSampleCount: > 1 })
                    throw new NotSupportedException("Multisampled scene targets require a single color attachment.");
                if (target is not DeviceImage { IsRenderTarget: true } device || !ReferenceEquals(device.GraphicsDriver?.RenderDevice, RenderDevice) || target.S != 0 || target.T != 0 ||
                    target.GetWidth() * target.InvScale != target.TextureWidth || target.GetHeight() * target.InvScale != target.TextureHeight ||
                    !ReferenceEquals(target.GetRenderSource(), target) || target.GetWidth() != first.GetWidth() || target.GetHeight() != first.GetHeight())
                    throw new ArgumentException("Render attachments must be full images of identical dimensions.");
                for (int j = 0; j < i; j++)
                    if (ReferenceEquals(target, targets[j]) || (target is DeviceImage a && targets[j] is DeviceImage b &&
                        a.NativeImageData != null && ReferenceEquals(a.NativeImageData, b.NativeImageData)))
                        throw new ArgumentException("Duplicate render attachment.");
            }
            return new HRenderContext(targets);
        }

        public void MarkTransformStackChanged() => TransformStackVersion++;
        public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch) => GraphicsDriver.EndDrawImageTransformed(graphics, startSpriteBatch);
        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Run(GraphicsPool.Clear);
            cleanup.Dispose(frameTarget);
            cleanup.Run(() => WhiteImage?.Dispose());
            cleanup.Dispose(GraphicsDriver);
            GraphicsDriver.RenderDevice.Context = null;
            cleanup.ThrowIfFailed("Render context cleanup failed.");
        }
    }

    internal interface IMultisampleRenderTargetDriver
    {
        const int SampleCount = 4;

        // Returns null when 4× color, resolve, or depth is unsupported.
        DeviceImage TryCreateMultisampleRenderTarget(int width, int height);
    }
}
