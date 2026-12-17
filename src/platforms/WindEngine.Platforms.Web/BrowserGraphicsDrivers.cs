using WindEngine.Graphics.OpenGL.WebGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.WebGPU;
namespace WindEngine.Platforms.Web
{
    public sealed record BrowserGraphicsBackend(IGraphicsDriver Driver, Action Begin, Action Present, Action<int, int> Resize, Action<bool> SetFullScreenState);
    public sealed class BrowserGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<BrowserHost, IBrowserBridge, BrowserGraphicsBackend>> factories = new();
        public void Register(GraphicsBackend backend, Func<BrowserHost, IBrowserBridge, BrowserGraphicsBackend> factory) => this.factories.Add(backend, factory);
        internal BrowserGraphicsBackend Create(BrowserHost host, IBrowserBridge bridge, GraphicsBackend backend) => this.factories.TryGetValue(backend, out Func<BrowserHost, IBrowserBridge, BrowserGraphicsBackend> factory) ? factory(host, bridge) : throw new NotSupportedException($"Browser backend {backend} is not registered.");
        public static BrowserGraphicsDrivers CreateDefault() => CreateDefault(null);

        public static BrowserGraphicsDrivers CreateDefault(Func<bool, int, int, int, bool> allocateMultisampleTexture)
            => CreateDefault(allocateMultisampleTexture, null);

        public static BrowserGraphicsDrivers CreateDefault(Func<bool, int, int, int, bool> allocateMultisampleTexture, Func<int> getDeviceMemoryMiB)
        {
            BrowserGraphicsDrivers drivers = new();
            drivers.Register(GraphicsBackend.WebGL, (host, bridge) =>
            {
                WebGLGraphicsDriver driver = new(new BrowserWebGLHost(bridge, allocateMultisampleTexture, getDeviceMemoryMiB), host.BackBufferWidth, host.BackBufferHeight);
                return new(driver, driver.BeginGpuFrame, driver.Present, driver.ResizeBackBuffer, driver.SetFullScreenState);
            });
            drivers.Register(GraphicsBackend.WebGPU, (host, bridge) =>
            {
                WebGPUGraphicsDriver driver = new(new BrowserWebGPUHost(bridge, allocateMultisampleTexture, getDeviceMemoryMiB), host.BackBufferWidth, host.BackBufferHeight);
                return new(driver, driver.BeginGpuFrame, driver.Present, driver.ResizeBackBuffer, driver.SetFullScreenState);
            });
            return drivers;
        }
    }
}
