using WindEngine.Hosts.SDL2;
using WindEngine.Samples.UiGallery;

DesktopLaunch launch = DesktopLaunch.Parse(args);
var options = SdlWindowOptions.ForGame(WindEngine.Generated.AppInfo.Title, WindEngine.Generated.AppInfo.Id) with
{
    Width = DesktopLaunch.Width,
    Height = DesktopLaunch.Height,
    Backend = launch.Backend
};
using SdlHost host = new(options);
host.Run(launch.CreateApp);
Console.WriteLine($"PASS {host.GraphicsBackendName}: tutorial gallery exited.");
