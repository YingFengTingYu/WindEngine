using WindEngine.Platforms.iOS.Input;
using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.iOS
{
    public sealed class IOSGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<IOSHost, IOSInputSource, IOSNativeTextInputHandler, IIOSGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        public IOSGraphicsDrivers Register(GraphicsBackend backend, Func<IOSHost, IOSInputSource, IOSNativeTextInputHandler, IIOSGraphicsBackend> factory)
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

        internal IIOSGraphicsBackend Create(GraphicsBackend requested, IRegistry registry, IOSHost host, IOSInputSource input, IOSNativeTextInputHandler text)
        {
            if (requested == GraphicsBackend.Auto && Enum.TryParse(registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<IOSHost, IOSInputSource, IOSNativeTextInputHandler, IIOSGraphicsBackend> factory) ? factory(host, input, text) : throw new NotSupportedException($"Backend {requested} was not registered.");
            }

            List<Exception> failures = new();
            foreach (GraphicsBackend backend in order)
            {
                try
                {
                    return factories[backend](host, input, text);
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }

            throw new AggregateException("No registered iOS backend could initialize.", failures);
        }

        public static IOSGraphicsDrivers CreateDefault() => new IOSGraphicsDrivers().Register(GraphicsBackend.Metal, (host, input, text) => new IOSMetalGraphicsBackend(host, input, text)).Register(GraphicsBackend.OpenGLES, (host, input, text) => new IOSOpenGLESGraphicsBackend(host, input, text));
    }
}
