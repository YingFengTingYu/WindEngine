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
            if (backend == GraphicsBackend.Auto)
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
            if (requested == GraphicsBackend.Auto && Enum.TryParse(registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<MacOSHost, MacOSInputSource, IMacOSGraphicsBackend> factory) ? factory(host, input) : throw new NotSupportedException($"Backend {requested} was not registered.");
            }

            List<Exception> failures = new();
            foreach (GraphicsBackend backend in order)
            {
                try
                {
                    return factories[backend](host, input);
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }

            throw new AggregateException("No registered iOS backend could initialize.", failures);
        }

        public static MacOSGraphicsDrivers CreateDefault() => new MacOSGraphicsDrivers().Register(GraphicsBackend.Metal, (host, input) => new MacOSMetalGraphicsBackend(host, input)).Register(GraphicsBackend.OpenGL, (host, input) => new MacOSOpenGLGraphicsBackend(host, input));
    }
}
