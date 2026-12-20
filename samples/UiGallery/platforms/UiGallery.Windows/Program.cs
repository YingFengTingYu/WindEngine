using WindEngine.Platforms.Windows;
using WindEngine.Samples.UiGallery;

DesktopLaunch launch = DesktopLaunch.Parse(args);
string storage = Path.Combine(WindowsHost.GetGameDataRoot("WindEngine"), "UiGallery");
using WindowsHost host = new(new WindowOptions(WindEngine.Generated.AppInfo.Title, storage)
{
    Width = DesktopLaunch.Width,
    Height = DesktopLaunch.Height,
    Backend = launch.Backend
});
host.Run(launch.CreateApp);
Console.WriteLine($"PASS {host.GraphicsBackendName}: tutorial gallery exited.");
