using WindEngine.Platforms.tvOS.Input;
using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.tvOS
{
    public sealed class TVOSGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<TVOSHost, TVOSInputSource, TVOSNativeTextInputHandler, ITVOSGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        public TVOSGraphicsDrivers Register(GraphicsBackend backend, Func<TVOSHost, TVOSInputSource, TVOSNativeTextInputHandler, ITVOSGraphicsBackend> factory)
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

        internal ITVOSGraphicsBackend Create(GraphicsBackend requested, IRegistry registry, TVOSHost host, TVOSInputSource input, TVOSNativeTextInputHandler text)
        {
            if (requested == GraphicsBackend.Auto && Enum.TryParse(registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<TVOSHost, TVOSInputSource, TVOSNativeTextInputHandler, ITVOSGraphicsBackend> factory) ? factory(host, input, text) : throw new NotSupportedException($"Backend {requested} was not registered.");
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

        public static TVOSGraphicsDrivers CreateDefault() => new TVOSGraphicsDrivers().Register(GraphicsBackend.Metal, (host, input, text) => new TVOSMetalGraphicsBackend(host)).Register(GraphicsBackend.OpenGLES, (host, input, text) => new TVOSOpenGLESGraphicsBackend(host));
    }
}
