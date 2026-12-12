using WindEngine.Platforms.MacCatalyst.Input;
using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.MacCatalyst
{
    public sealed class MacCatalystGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<MacCatalystHost, MacCatalystInputSource, MacCatalystNativeTextInputHandler, IMacCatalystGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        public MacCatalystGraphicsDrivers Register(GraphicsBackend backend, Func<MacCatalystHost, MacCatalystInputSource, MacCatalystNativeTextInputHandler, IMacCatalystGraphicsBackend> factory)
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

        internal IMacCatalystGraphicsBackend Create(GraphicsBackend requested, IRegistry registry, MacCatalystHost host, MacCatalystInputSource input, MacCatalystNativeTextInputHandler text)
        {
            if (requested == GraphicsBackend.Auto && Enum.TryParse(registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<MacCatalystHost, MacCatalystInputSource, MacCatalystNativeTextInputHandler, IMacCatalystGraphicsBackend> factory) ? factory(host, input, text) : throw new NotSupportedException($"Backend {requested} was not registered.");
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

        public static MacCatalystGraphicsDrivers CreateDefault() => new MacCatalystGraphicsDrivers().Register(GraphicsBackend.Metal, (host, input, text) => new MacCatalystMetalGraphicsBackend(host, input, text));
    }
}
