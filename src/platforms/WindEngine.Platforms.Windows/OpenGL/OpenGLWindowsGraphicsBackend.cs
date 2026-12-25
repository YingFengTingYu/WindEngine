using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;

    internal sealed class OpenGLWindowsGraphicsBackend : IWindowsGraphicsBackend
    {
        private readonly WglContext context;
        private readonly OpenGLGraphicsDriver graphicsDriver;
        private readonly WindowsHost app;
        public OpenGLWindowsGraphicsBackend(WindowsHost app, bool fixedFunction = false)
        {
            this.app = app;
            this.context = WglContext.Create(app.WindowHandle, fixedFunction);
            try
            {
                this.context.SetVerticalSync(app.VerticalSync);
                this.graphicsDriver = new OpenGLGraphicsDriver(app, this.context.Gl);
            }
            catch
            {
                this.context.Dispose();
                throw;
            }
        }

        internal App.PresentationSupport Configure(App.PresentMode mode) => context.Configure(mode);

        public string Name => "OpenGL";
        public IGraphicsDriver GraphicsDriver => this.graphicsDriver;
        public bool RequiresCompositedFullscreen => true;


        public void OnClientSizeChanged()
        {
            this.context.MakeCurrent();
            this.graphicsDriver.OnDrawableSizeChanged(this.app.ScreenFramebufferExtraHeight);
        }

        public void Present()
        {
            this.context.MakeCurrent();
            this.graphicsDriver.Present();
            this.context.SwapBuffers();
        }

        public void Dispose()
        {
            DisposalBatch cleanup = new();
            cleanup.Run(this.context.MakeCurrent);
            cleanup.Run(this.graphicsDriver.Dispose);
            cleanup.Dispose(this.context);
            cleanup.ThrowIfFailed();
        }
    }
}
