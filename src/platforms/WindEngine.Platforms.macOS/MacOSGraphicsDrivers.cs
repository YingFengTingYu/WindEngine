using WindEngine.Platforms.macOS.Input;
using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.macOS
{
    public sealed class MacOSGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<MacOSHost, MacOSInputSource, IMacOSGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        public MacOSGraphicsDrivers Register(GraphicsBackend backend, Func<MacOSHost, MacOSInputSource, IMacOSGraphicsBackend> factory)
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

        internal IMacOSGraphicsBackend Create(GraphicsBackend requested, IRegistry registry, MacOSHost host, MacOSInputSource input)
        {
            return GraphicsBackendSelection.Create(requested, registry, order,
                backend => factories[backend](host, input));
        }

        public static MacOSGraphicsDrivers CreateDefault() => new MacOSGraphicsDrivers()
            .Register(GraphicsBackend.Metal, (host, input) => new MacOSMetalGraphicsBackend(host, input))
            .Register(GraphicsBackend.OpenGL, (host, input) => new MacOSOpenGLGraphicsBackend(host, input));
    }
}
