using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Windows
{
    public sealed class WindowsGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<WindowsHost, IWindowsGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> fallbackOrder = new();
        public WindowsGraphicsDrivers Register(GraphicsBackend backend, Func<WindowsHost, IWindowsGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto)
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            ArgumentNullException.ThrowIfNull(factory);
            factories.Add(backend, factory);
            fallbackOrder.Add(backend);
            return this;
        }

        internal IWindowsGraphicsBackend Create(WindowsHost host)
        {
            GraphicsBackend requested = host.Options.Backend;
            if (requested == GraphicsBackend.Auto && Enum.TryParse(host.Registry.GetString("graphics.backend"), out GraphicsBackend saved))
            {
                requested = saved;
            }

            if (requested != GraphicsBackend.Auto)
            {
                return factories.TryGetValue(requested, out Func<WindowsHost, IWindowsGraphicsBackend> factory) ? factory(host) : throw new NotSupportedException($"Backend {requested} was not registered.");
            }

            List<Exception> failures = new();
            foreach (GraphicsBackend backend in fallbackOrder)
            {
                try
                {
                    return factories[backend](host);
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }

            throw new AggregateException("No registered graphics backend could create a device.", failures);
        }

        public static WindowsGraphicsDrivers CreateDefault() => new WindowsGraphicsDrivers().Register(GraphicsBackend.Direct3D11, host => new D3D11WindowsGraphicsBackend(host)).Register(GraphicsBackend.Direct3D9, host => new D3D9WindowsGraphicsBackend(host)).Register(GraphicsBackend.Direct3D12, host => new D3D12WindowsGraphicsBackend(host)).Register(GraphicsBackend.Vulkan, host => new VulkanWindowsGraphicsBackend(host)).Register(GraphicsBackend.OpenGL, host => new OpenGLWindowsGraphicsBackend(host));
    }
}
