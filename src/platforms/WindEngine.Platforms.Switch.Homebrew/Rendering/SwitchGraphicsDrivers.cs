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
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, SwitchGraphicsBackend>> factories = new();
        public SwitchGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, SwitchGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto)
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            this.factories.Add(backend, factory ?? throw new ArgumentNullException(nameof(factory)));
            return this;
        }

        public SwitchGraphicsBackend Create(IGraphicsDriverHost host, GraphicsBackend requested)
        {
            if (requested != GraphicsBackend.Auto)
            {
                return this.factories.TryGetValue(requested, out Func<IGraphicsDriverHost, SwitchGraphicsBackend> factory) ? factory(host) : throw new NotSupportedException($"DrawingContext backend {requested} is not registered.");
            }

            List<Exception> errors = new();
            foreach (GraphicsBackend backend in new[]
            {
                GraphicsBackend.Deko3d,
                GraphicsBackend.OpenGL,
            }

            )
            {
                if (!this.factories.TryGetValue(backend, out Func<IGraphicsDriverHost, SwitchGraphicsBackend> create))
                {
                    continue;
                }

                try
                {
                    return create(host);
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            throw new AggregateException("No Switch graphics backend could start.", errors);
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
                });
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
                throw new InvalidOperationException("Switch graphics initialization or presentation failed.");
            }
        }

    }
}
