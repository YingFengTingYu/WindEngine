using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.SDL
{
    public sealed class SdlGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<SdlHost, ISdlGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> fallbackOrder = new();
        public SdlGraphicsDrivers Register(GraphicsBackend backend, Func<SdlHost, ISdlGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto)
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            ArgumentNullException.ThrowIfNull(factory);
            factories.Add(backend, factory);
            fallbackOrder.Add(backend);
            return this;
        }

        internal ISdlGraphicsBackend Create(SdlHost host)
        {
            GraphicsBackend requested = host.Options.Backend;
            if (requested == GraphicsBackend.Auto && Enum.TryParse(host.Registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<SdlHost, ISdlGraphicsBackend> factory) ? factory(host) : throw new NotSupportedException($"Backend {requested} was not registered.");
            }

            List<Exception> failures = new();
            foreach (GraphicsBackend backend in fallbackOrder)
            {
                try
                {
                    return factories[backend](host);
                }
                catch (Exception error)
                {
                    host.DestroyGraphicsWindow();
                    failures.Add(error);
                }
            }

            throw new AggregateException("No registered graphics backend could create a device.", failures);
        }

        public static SdlGraphicsDrivers CreateDefault() => new SdlGraphicsDrivers()
            .Register(GraphicsBackend.Vulkan, host => new SdlVulkanGraphicsBackend(host))
            .Register(GraphicsBackend.OpenGL, host => new SdlOpenGLGraphicsBackend(host))
            .Register(GraphicsBackend.OpenGLES, host => new SdlOpenGLGraphicsBackend(host, true));
    }
}
