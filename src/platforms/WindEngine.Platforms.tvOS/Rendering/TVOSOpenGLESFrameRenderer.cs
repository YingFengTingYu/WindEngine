namespace WindEngine.Platforms.tvOS
{
    using CoreGraphics;
    using GLKit;

#pragma warning disable CA1422
    internal sealed class TVOSOpenGLESFrameRenderer : GLKViewDelegate
    {
        private readonly TVOSHost app;
        private bool disposed;
        public TVOSOpenGLESFrameRenderer(TVOSHost app)
        {
            this.app = app ?? throw new ArgumentNullException(nameof(app));
        }

        public override void DrawInRect(GLKView view, CGRect rect)
        {
            if (!disposed)
            {
                app.OnDrawableSizeWillChange(new CGSize(view.DrawableWidth, view.DrawableHeight));
                app.DrawFrame();
            }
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
#pragma warning restore CA1422
}
