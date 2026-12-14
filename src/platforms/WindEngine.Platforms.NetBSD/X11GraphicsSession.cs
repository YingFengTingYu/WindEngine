using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Vulkan;
using System.Runtime.InteropServices;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Platforms.NetBSD;

internal abstract class X11GraphicsSession : IDisposable
{
    internal abstract IGraphicsDriver Driver { get; }
    internal abstract (int Width, int Height) Size(int width, int height);
    internal abstract void SizeChanged();
    internal abstract void Present();
    public abstract void Dispose();

    internal static X11GraphicsSession Create(NetBSDHost host, GraphicsBackend backend, nint display,
        nuint window, nuint visual, bool allowGles2Fallback) =>
        new GlSession(host, backend == GraphicsBackend.OpenGL, display, window, visual, allowGles2Fallback);

    private sealed class GlSession : X11GraphicsSession
    {
        private readonly EglWindow egl;
        private OpenGLApi api;
        private OpenGLGraphicsDriver driver;

        internal GlSession(NetBSDHost host, bool desktop, nint display, nuint window, nuint visual, bool allowGles2)
        {
            egl = new EglWindow(display, window, visual, desktop, allowGles2, host.VerticalSync);
            try
            {
                api = OpenGLApi.GetApi(egl.GetProcAddress);
                driver = desktop ? new OpenGLGraphicsDriver(host, api) : new OpenGLESGraphicsDriver(host, api);
            }
            catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        }

        internal override IGraphicsDriver Driver => driver;
        internal override (int, int) Size(int width, int height) => egl.Size(width, height);
        internal override void SizeChanged() => driver.OnDrawableSizeChanged();

        internal override void Present()
        {
            driver.Present();
            egl.Swap();
        }

        public override void Dispose()
        {
            var cleanup = new DisposalBatch();
            cleanup.Dispose(driver);
            cleanup.Dispose(api);
            cleanup.Dispose(egl);
            driver = null;
            api = null;
            cleanup.ThrowIfFailed();
        }
    }

}
