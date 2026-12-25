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
            if (backend == GraphicsBackend.Auto || !Enum.IsDefined(backend))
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
            return GraphicsBackendSelection.Create(requested, registry, order,
                backend => factories[backend](host, reference.ThisPtr));
        }

        public static UwpGraphicsDrivers CreateDefault() => new UwpGraphicsDrivers()
            .Register(GraphicsBackend.Direct3D11, (host, window) => UwpGraphics.CreateD3D11(host, window, false))
            .Register(GraphicsBackend.Direct3D12, UwpGraphics.CreateD3D12);
    }
}
