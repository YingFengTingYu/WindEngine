using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Hosts.SDL3;
using WindEngine.Samples.ComputeShader;

DesktopLaunch launch = DesktopLaunch.Parse(args, GraphicsBackend.Auto, GraphicsBackend.SDLGPU,
    GraphicsBackend.Vulkan, GraphicsBackend.Direct3D12, GraphicsBackend.Metal);
var options = SdlWindowOptions.ForGame(WindEngine.Generated.AppInfo.Title, WindEngine.Generated.AppInfo.Id) with
{
    Width = DesktopLaunch.Width,
    Height = DesktopLaunch.Height,
    Backend = launch.Backend,
    EnableAudio = false
};
using var host = new SdlHost(options);
host.Run(launch.CreateApp);
Console.WriteLine($"PASS {host.GraphicsBackendName} compute sample.");
