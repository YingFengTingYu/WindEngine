namespace WindEngine.Platforms.tvOS
{
    using MetalKit;

    internal sealed class TVOSMetalFrameRenderer : MTKViewDelegate
    {
        private readonly TVOSHost app;
        private bool disposed;
        public TVOSMetalFrameRenderer(TVOSHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
        }

        public override void Draw(MTKView view)
        {
            if (!disposed)
            {
                app.DrawFrame();
            }
        }

        public override void DrawableSizeWillChange(MTKView view, CoreGraphics.CGSize size)
        {
            app.OnDrawableSizeWillChange(size);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                disposed = true;
            }

            base.Dispose(disposing);
        }
    }
}
