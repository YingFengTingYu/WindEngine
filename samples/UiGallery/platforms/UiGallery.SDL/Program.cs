using WindEngine.Platforms.SDL;
using WindEngine.Samples.UiGallery;

DesktopLaunch launch = DesktopLaunch.Parse(args);
var options = SdlWindowOptions.ForGame(DesktopLaunch.Title, "wind-ui-gallery") with
{
    Width = DesktopLaunch.Width,
    Height = DesktopLaunch.Height,
    Backend = launch.Backend,
    EnableAudio = false
};
using SdlHost host = new(options);
host.Run(launch.CreateApp);
Console.WriteLine($"PASS {host.GraphicsBackendName}: UI gallery exited.");
