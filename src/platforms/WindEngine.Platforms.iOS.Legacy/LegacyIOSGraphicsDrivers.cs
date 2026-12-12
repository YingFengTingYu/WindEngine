using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Platforms.iOS.Legacy
{
    public sealed class LegacyIOSGraphicsBackend : IDisposable
    {
        private readonly Action present;
        private readonly Action<int, int, uint> resize;
        private readonly Action? shutdown;
        public IGraphicsDriver Driver { get; }

        public LegacyIOSGraphicsBackend(IGraphicsDriver driver, Action present, Action<int, int, uint> resize, Action? shutdown = null)
        {
            Driver = driver;
            this.present = present;
            this.resize = resize;
            this.shutdown = shutdown;
        }

        public void PrepareFrame(int width, int height, uint framebuffer) => this.resize(width, height, framebuffer);
        public void Present() => this.present();
        public void Dispose()
        {
            Driver.Dispose();
            this.shutdown?.Invoke();
        }
    }

    public sealed class LegacyIOSGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, LegacyIOSGraphicsBackend>> factories = new();
        public LegacyIOSGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, LegacyIOSGraphicsBackend> factory)
        {
            this.factories.Add(backend, factory);
            return this;
        }

        public LegacyIOSGraphicsBackend Create(IGraphicsDriverHost host, GraphicsBackend requested)
        {
            if (requested is not (GraphicsBackend.Auto or GraphicsBackend.OpenGLES))
                throw new NotSupportedException($"Unsupported legacy iOS backend: {requested}.");
            return factories[GraphicsBackend.OpenGLES](host);
        }

        public static LegacyIOSGraphicsDrivers CreateDefault() => new LegacyIOSGraphicsDrivers().Register(GraphicsBackend.OpenGLES, host =>
        {
            nint library = NativeLibrary.Load("/System/Library/Frameworks/OpenGLES.framework/OpenGLES");
            OpenGLApi? api = null;
            try
            {
                api = OpenGLApi.GetApi(name => NativeLibrary.TryGetExport(library, name, out nint address) ? address : 0);
                OpenGLESGraphicsDriver driver = new(host, api);
                return new(driver, driver.Present, (width, height, framebuffer) =>
                {
                    driver.DefaultFramebuffer = framebuffer;
                    driver.OnDrawableSizeChanged();
                }, () =>
                {
                    api.Dispose();
                    NativeLibrary.Free(library);
                });
            }
            catch
            {
                api?.Dispose();
                NativeLibrary.Free(library);
                throw;
            }
        });
    }
}
