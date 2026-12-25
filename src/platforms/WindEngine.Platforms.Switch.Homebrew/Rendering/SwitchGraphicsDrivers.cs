using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Deko3d;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.OpenGL.Bindings;

namespace WindEngine.Platforms.Switch.Homebrew
{
    public sealed class SwitchGraphicsBackend : IDisposable
    {
        private readonly Action present;
        private readonly Action shutdown;
        internal Func<PresentMode, PresentationSupport>? ConfigurePresentation { get; init; }
        public IGraphicsDriver Driver { get; }

        public SwitchGraphicsBackend(IGraphicsDriver driver, Action present, Action? shutdown = null)
        {
            Driver = driver;
            this.present = present;
            this.shutdown = shutdown;
        }

        public void Present() => this.present();
        public void Dispose()
        {
            Driver.Dispose();
            this.shutdown?.Invoke();
        }
    }

    public sealed class SwitchGraphicsDrivers
    {
        private static readonly GraphicsBackend[] DefaultOrder = [GraphicsBackend.Deko3d, GraphicsBackend.OpenGL];
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, SwitchGraphicsBackend>> factories = new();
        public SwitchGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, SwitchGraphicsBackend> factory)
        {
            if (!DefaultOrder.Contains(backend))
            {
                throw new ArgumentException("Register a supported Switch backend.", nameof(backend));
            }

            this.factories.Add(backend, factory ?? throw new ArgumentNullException(nameof(factory)));
            return this;
        }

        public SwitchGraphicsBackend Create(IGraphicsDriverHost host, GraphicsBackend requested)
            => Create(host, requested, null);

        internal SwitchGraphicsBackend Create(IGraphicsDriverHost host, GraphicsBackend requested, IRegistry? registry)
        {
            return GraphicsBackendSelection.Create(requested, registry, DefaultOrder.Where(factories.ContainsKey).ToArray(),
                backend => factories[backend](host));
        }

        public static SwitchGraphicsDrivers CreateDefault() => new SwitchGraphicsDrivers().Register(GraphicsBackend.Deko3d, host =>
        {
            Deko3dGraphicsDriver driver = new(host);
            return new(driver, () =>
            {
                driver.Present();
                Check(SwitchNative.PresentDeko3d());
            });
        }).Register(GraphicsBackend.OpenGL, host =>
        {
            Check(SwitchNative.InitializeOpenGL(host.BackBufferWidth, host.BackBufferHeight));
            OpenGLApi api = null;
            try
            {
                api = OpenGLApi.GetApi(SwitchNative.GetProcAddress);
                OpenGLGraphicsDriver driver = new(host, api);
                return new(driver, () =>
                {
                    driver.Present();
                    Check(SwitchNative.Present());
                }, () =>
                {
                    api.Dispose();
                    SwitchNative.ShutdownOpenGL();
                }) { ConfigurePresentation = SwitchNative.ConfigureSwapInterval };
            }
            catch
            {
                api?.Dispose();
                SwitchNative.ShutdownOpenGL();
                throw;
            }
        });
        private static void Check(int result)
        {
            if (result == 0)
            {
                throw new GraphicsDeviceException("Switch graphics initialization or presentation failed.");
            }
        }

    }
}
