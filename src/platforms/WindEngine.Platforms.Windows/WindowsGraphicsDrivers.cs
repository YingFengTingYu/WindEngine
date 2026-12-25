using System.Runtime.InteropServices;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.Windows
{
    public sealed class WindowsGraphicsDrivers
    {
        private static bool IsX86 => RuntimeInformation.ProcessArchitecture == Architecture.X86;

        private readonly Dictionary<GraphicsBackend, Func<WindowsHost, IWindowsGraphicsBackend>> factories = new();
        private readonly List<GraphicsBackend> order = new();
        internal IReadOnlyList<GraphicsBackend> RegisteredBackends => order;

        public WindowsGraphicsDrivers Register(GraphicsBackend backend, Func<WindowsHost, IWindowsGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto || !Enum.IsDefined(backend))
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            ArgumentNullException.ThrowIfNull(factory);
            factories.Add(backend, factory);
            // Settings and custom registrations can be shared with an x86 build.
            if (backend != GraphicsBackend.Direct3D8 || IsX86)
            {
                order.Add(backend);
            }
            return this;
        }

        internal IWindowsGraphicsBackend Create(WindowsHost host)
        {
            GraphicsBackend requested = host.Options.Backend;
            if (requested == GraphicsBackend.Direct3D8 && !IsX86)
                throw new PlatformNotSupportedException("Direct3D 8 requires an x86 process.");

            return GraphicsBackendSelection.Create(requested, host.Registry, order,
                backend => factories[backend](host));
        }

        public static WindowsGraphicsDrivers CreateDefault()
        {
            WindowsGraphicsDrivers drivers = new();
            if (OperatingSystem.IsWindowsVersionAtLeast(10))
            {
                drivers.Register(GraphicsBackend.Direct3D12, host => new D3D12WindowsGraphicsBackend(host));
            }

            if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            {
                drivers.Register(GraphicsBackend.Direct3D11, host => new D3D11WindowsGraphicsBackend(host));
            }

            drivers.Register(GraphicsBackend.Vulkan, host => new VulkanWindowsGraphicsBackend(host));
            if (OperatingSystem.IsWindowsVersionAtLeast(6))
            {
                drivers.Register(GraphicsBackend.Direct3D10, host => new D3D10WindowsGraphicsBackend(host));
            }

            drivers.Register(GraphicsBackend.Direct3D9, host => new D3D9WindowsGraphicsBackend(host))
                .Register(GraphicsBackend.OpenGL, host => new OpenGLWindowsGraphicsBackend(host));
            if (IsX86)
            {
                drivers.Register(GraphicsBackend.Direct3D8, host => new D3D8WindowsGraphicsBackend(host));
            }

            return drivers;
        }
    }
}
