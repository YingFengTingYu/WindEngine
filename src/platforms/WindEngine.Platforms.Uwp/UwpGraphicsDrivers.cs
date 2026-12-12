using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
using Windows.UI.Core;
using WinRT;

namespace WindEngine.Platforms.Uwp
{
    public sealed class UwpGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, nint, UwpGraphics>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        public UwpGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, nint, UwpGraphics> factory)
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

        internal UwpGraphics Create(GraphicsBackend requested, IRegistry registry, IGraphicsDriverHost host, CoreWindow window)
        {
            using IObjectReference reference = MarshalInspectable<CoreWindow>.CreateMarshaler(window);
            if (requested == GraphicsBackend.Auto && Enum.TryParse(registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<IGraphicsDriverHost, nint, UwpGraphics> factory) ? factory(host, reference.ThisPtr) : throw new NotSupportedException($"Backend {requested} was not registered.");
            }

            List<Exception> failures = new();
            foreach (GraphicsBackend backend in order)
            {
                try
                {
                    return factories[backend](host, reference.ThisPtr);
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }

            throw new AggregateException("No registered UWP backend could initialize.", failures);
        }

        public static UwpGraphicsDrivers CreateDefault() => new UwpGraphicsDrivers().Register(GraphicsBackend.Direct3D11, (host, window) => UwpGraphics.CreateD3D11(host, window, false)).Register(GraphicsBackend.Direct3D12, UwpGraphics.CreateD3D12);
    }
}
