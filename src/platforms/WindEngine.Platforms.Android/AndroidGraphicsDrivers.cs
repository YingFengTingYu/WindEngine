using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Android
{
    public sealed class AndroidGraphicsDrivers
    {
        private readonly List<GraphicsBackend> order = new();
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, nint, IAndroidGraphicsBackend>> factories = new();
        public AndroidGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, nint, IAndroidGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto || !Enum.IsDefined(backend))
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            ArgumentNullException.ThrowIfNull(factory);
            if (order.Contains(backend))
            {
                throw new ArgumentException("Backend already registered.");
            }

            factories.Add(backend, factory);
            order.Add(backend);
            return this;
        }

        internal IAndroidGraphicsBackend Create(GraphicsBackend requested, IRegistry registry, IGraphicsDriverHost host, nint window)
        {
            return GraphicsBackendSelection.Create(requested, registry, order,
                backend => factories[backend](host, window));
        }

        public static AndroidGraphicsDrivers CreateDefault() => new AndroidGraphicsDrivers()
            .Register(GraphicsBackend.Vulkan, (host, window) => AndroidGraphicsBackend.Create(GraphicsBackend.Vulkan, host, window))
            .Register(GraphicsBackend.OpenGLES, (host, window) => AndroidGraphicsBackend.Create(GraphicsBackend.OpenGLES, host, window));
    }
}
