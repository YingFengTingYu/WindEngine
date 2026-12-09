using WindEngine.Platforms.Windows;
using WindEngine.Samples.UiGallery;

DesktopLaunch launch = DesktopLaunch.Parse(args);
string storage = Path.Combine(WindowsHost.GetGameDataRoot("WindEngine"), "UiGallery");
using WindowsHost host = new(new WindowOptions(DesktopLaunch.Title, storage, DesktopLaunch.Width, DesktopLaunch.Height,
    Backend: launch.Backend, EnableAudio: false));
host.Run(launch.CreateApp);
Console.WriteLine($"PASS {host.GraphicsBackendName}: UI gallery exited.");
