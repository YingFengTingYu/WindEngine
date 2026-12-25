using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.OpenHarmony
{
    public sealed class OpenHarmonyGraphicsDrivers
    {
        private static readonly GraphicsBackend[] DefaultOrder = [GraphicsBackend.Vulkan, GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES];
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, nint, IOpenHarmonyGraphicsBackend>> factories = new();
        public OpenHarmonyGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, nint, IOpenHarmonyGraphicsBackend> factory)
        {
            if (!DefaultOrder.Contains(backend))
            {
                throw new ArgumentException("Register a supported OpenHarmony backend.", nameof(backend));
            }

            this.factories.Add(backend, factory ?? throw new ArgumentNullException(nameof(factory)));
            return this;
        }

        public IOpenHarmonyGraphicsBackend Create(IGraphicsDriverHost host, nint window, GraphicsBackend requested)
            => Create(host, window, requested, null);

        internal IOpenHarmonyGraphicsBackend Create(IGraphicsDriverHost host, nint window, GraphicsBackend requested, IRegistry? registry)
        {
            return GraphicsBackendSelection.Create(requested, registry, DefaultOrder.Where(factories.ContainsKey).ToArray(),
                backend => factories[backend](host, window));
        }

        public static OpenHarmonyGraphicsDrivers CreateDefault()
        {
            OpenHarmonyGraphicsDrivers drivers = new();
            foreach (GraphicsBackend backend in DefaultOrder)
            {
                drivers.Register(backend, (host, window) => OpenHarmonyGraphicsBackend.Create(backend, host, window));
            }

            return drivers;
        }
    }
}
