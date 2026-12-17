using WindEngine.Platforms.Windows;
using WindEngine.Samples.UiGallery;

DesktopLaunch launch = DesktopLaunch.Parse(args);
string storage = Path.Combine(WindowsHost.GetGameDataRoot("WindEngine"), "UiGallery");
using WindowsHost host = new(new WindowOptions(WindEngine.Generated.AppInfo.Title, storage, DesktopLaunch.Width, DesktopLaunch.Height,
    Backend: launch.Backend));
host.Run(launch.CreateApp);
Console.WriteLine($"PASS {host.GraphicsBackendName}: tutorial gallery exited.");
