using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Hosts.SDL2;
using WindEngine.Samples.ComputeShader;

DesktopLaunch launch = DesktopLaunch.Parse(args, GraphicsBackend.Auto, GraphicsBackend.Vulkan, GraphicsBackend.OpenGL,
    GraphicsBackend.OpenGLES);
var options = SdlWindowOptions.ForGame(WindEngine.Generated.AppInfo.Title, WindEngine.Generated.AppInfo.Id) with
{
    Width = DesktopLaunch.Width,
    Height = DesktopLaunch.Height,
    Backend = launch.Backend,
    EnableAudio = false
};
using var host = new SdlHost(options);
host.Run(launch.CreateApp);
