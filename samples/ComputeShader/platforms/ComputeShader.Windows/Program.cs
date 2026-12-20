using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Windows;
using WindEngine.Samples.ComputeShader;

DesktopLaunch launch = DesktopLaunch.Parse(args, GraphicsBackend.Direct3D11, GraphicsBackend.Direct3D12,
    GraphicsBackend.Vulkan, GraphicsBackend.OpenGL);
string storage = Path.Combine(WindowsHost.GetGameDataRoot("WindEngine"), "ComputeShader");
using var host = new WindowsHost(new WindowOptions(WindEngine.Generated.AppInfo.Title, storage)
{
    Width = DesktopLaunch.Width,
    Height = DesktopLaunch.Height,
    Backend = launch.Backend,
    EnableAudio = false
});
host.Run(launch.CreateApp);
