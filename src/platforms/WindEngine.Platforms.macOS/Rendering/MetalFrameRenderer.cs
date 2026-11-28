namespace WindEngine.Platforms.macOS
{
    using MetalKit;

    internal sealed class MetalFrameRenderer : MTKViewDelegate
    {
        private readonly MacOSHost app;
        private bool disposed;
        public MetalFrameRenderer(MacOSHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
        }

        public override void Draw(MTKView view)
        {
            if (disposed)
            {
                return;
            }

            app.DrawFrame();
        }

        public override void DrawableSizeWillChange(MTKView view, CoreGraphics.CGSize size)
        {
            app.OnDrawableSizeWillChange(size);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
            }

            base.Dispose(disposing);
        }
    }
}
