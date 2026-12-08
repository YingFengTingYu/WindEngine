namespace WindEngine
{
    public sealed class RenderContext : IDisposable
    {
        internal GraphicsPool GraphicsPool { get; } = new();
        internal DictionaryLineBreaks DictionaryBreaks { get; set; }
        public IGraphicsDriver GraphicsDriver { get; }
        public RenderDevice RenderDevice => GraphicsDriver.RenderDevice;
        public ScreenScales ScreenScales { get; } = new();
        public Image WhiteImage { get; }
        public bool SpriteBatchBegan { get; set; }
        public Stack<Transform2D> TransformStack { get; } = new();
        public ulong TransformStackVersion { get; private set; }
        public int ScreenWidth => GraphicsDriver.BackBufferWidth;
        public int ScreenHeight => GraphicsDriver.BackBufferHeight;
        public bool SupportsRenderEffects => GraphicsDriver.SupportsRenderEffects;

        private bool disposed;
        public RenderContext(IGraphicsDriver driver)
        {
            GraphicsDriver = driver ?? throw new ArgumentNullException(nameof(driver));
            if (driver.RenderDevice.Context != null)
            {
                throw new InvalidOperationException("Renderer already has an owner.");
            }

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

        public Graphics CreateGraphics(Image target = null)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return Graphics.GetNew(this, target);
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
                if (target is not DeviceImage device || !ReferenceEquals(device.GraphicsDriver, GraphicsDriver) || target.S != 0 || target.T != 0 ||
                    target.GetWidth() * target.InvScale != target.TextureWidth || target.GetHeight() * target.InvScale != target.TextureHeight ||
                    !ReferenceEquals(target.GetRenderSource(), target) || target.GetWidth() != first.GetWidth() || target.GetHeight() != first.GetHeight())
                    throw new ArgumentException("Render attachments must be full images of identical dimensions.");
                for (int j = 0; j < i; j++)
                    if (ReferenceEquals(target, targets[j]) || (target is DeviceImage a && targets[j] is DeviceImage b &&
                        a.NativeImageData != null && ReferenceEquals(a.NativeImageData, b.NativeImageData)))
                        throw new ArgumentException("Duplicate render attachment.");
            }
            Graphics surface = CreateGraphics(first);
            surface.RenderContext = new HRenderContext(targets);
            if (surface.Graphics3D != null) surface.Graphics3D.RenderContext = surface.RenderContext;
            return surface;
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
