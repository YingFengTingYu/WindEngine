namespace WindEngine
{
    public sealed class RenderContext : IDisposable
    {
        internal GraphicsPool GraphicsPool { get; } = new();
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
}
