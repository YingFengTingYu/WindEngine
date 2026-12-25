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
            if (backend == GraphicsBackend.Auto || !Enum.IsDefined(backend))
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
            return GraphicsBackendSelection.Create(requested, registry, order,
                backend => factories[backend](host, input, text));
        }

        public static IOSGraphicsDrivers CreateDefault() => new IOSGraphicsDrivers()
            .Register(GraphicsBackend.Metal, (host, input, text) => new IOSMetalGraphicsBackend(host, input, text))
            .Register(GraphicsBackend.OpenGLES, (host, input, text) => new IOSOpenGLESGraphicsBackend(host, input, text));
    }
}
