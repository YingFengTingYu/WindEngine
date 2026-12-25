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
            if (backend == GraphicsBackend.Auto || !Enum.IsDefined(backend))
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
            return GraphicsBackendSelection.Create(requested, registry, order,
                backend => factories[backend](host, input, text));
        }

        public static TVOSGraphicsDrivers CreateDefault() => new TVOSGraphicsDrivers()
            .Register(GraphicsBackend.Metal, (host, input, text) => new TVOSMetalGraphicsBackend(host))
            .Register(GraphicsBackend.OpenGLES, (host, input, text) => new TVOSOpenGLESGraphicsBackend(host));
    }
}
