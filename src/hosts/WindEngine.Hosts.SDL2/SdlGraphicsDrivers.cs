using WindEngine.Graphics.Rendering;
namespace WindEngine.Hosts.SDL2
{
    public sealed class SdlGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<SdlHost, ISdlGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        public SdlGraphicsDrivers Register(GraphicsBackend backend, Func<SdlHost, ISdlGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto || !Enum.IsDefined(backend))
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            ArgumentNullException.ThrowIfNull(factory);
            factories.Add(backend, factory);
            order.Add(backend);
            return this;
        }

        internal ISdlGraphicsBackend Create(SdlHost host)
        {
            GraphicsBackend requested = host.Options.Backend;
            return GraphicsBackendSelection.Create(requested, host.Registry, order,
                backend =>
                {
                    try
                    {
                        return factories[backend](host);
                    }
                    catch (Exception error)
                    {
                        throw DisposalBatch.Preserve(error, host.DestroyGraphicsWindow);
                    }
                });
        }

        public static SdlGraphicsDrivers CreateDefault() => new SdlGraphicsDrivers()
            .Register(GraphicsBackend.Vulkan, host => new SdlVulkanGraphicsBackend(host))
            .Register(GraphicsBackend.OpenGL, host => new SdlOpenGLGraphicsBackend(host))
            .Register(GraphicsBackend.OpenGLES, host => new SdlOpenGLGraphicsBackend(host, true));
    }
}
