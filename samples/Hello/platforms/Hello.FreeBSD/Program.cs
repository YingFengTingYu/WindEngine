using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.FreeBSD;
using WindEngine.Samples;

var system = FreeBSDWindowSystem.X11;
var backend = GraphicsBackend.Auto;
foreach (string option in args)
{
    switch (option)
    {
        case "--x11": system = FreeBSDWindowSystem.X11; break;
        case "--wayland": system = FreeBSDWindowSystem.Wayland; break;
        case "--backend=auto": backend = GraphicsBackend.Auto; break;
        case "--backend=gles": backend = GraphicsBackend.OpenGLES; break;
        case "--backend=gl": backend = GraphicsBackend.OpenGL; break;
        case "--backend=vulkan": backend = GraphicsBackend.Vulkan; break;
        default: throw new ArgumentException($"Unknown option {option}. Use --x11|--wayland and --backend=auto|gles|gl|vulkan.");
    }
}
var host = new FreeBSDHost(new FreeBSDWindowOptions { Title = WindEngine.Generated.AppInfo.Title, ApplicationId = WindEngine.Generated.AppInfo.Id, WindowSystem = system, Backend = backend });
host.Run(services =>
{
    Console.WriteLine($"{system} graphics: {host.ActiveGraphicsBackend}");
    return new HelloApp(services);
});
