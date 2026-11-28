namespace WindEngine.Platforms.iOS
{
    using CoreGraphics;
    using GLKit;

#pragma warning disable CA1422
    internal sealed class IOSOpenGLESFrameRenderer : GLKViewDelegate
    {
        private readonly IOSHost app;
        private bool disposed;
        public IOSOpenGLESFrameRenderer(IOSHost app)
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
