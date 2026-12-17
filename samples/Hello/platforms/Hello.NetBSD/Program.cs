using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.NetBSD;

var requested = GraphicsBackend.Auto;
if (args.Length > 1 || args.Length == 1 && !Enum.TryParse(args[0], true, out requested))
    throw new ArgumentException("Usage: mono Hello.NetBSD.dll [Auto|OpenGL|OpenGLES|Vulkan]");
var host = new NetBSDHost(new()
{
    Title = WindEngine.Generated.AppInfo.Title, ApplicationId = WindEngine.Generated.AppInfo.Id, Width = 640, Height = 400, Backend = requested
});
host.Run(services =>
{
    Console.WriteLine($"NetBSD graphics: {host.ActiveGraphicsBackend}");
    return new Hello(services);
});

sealed class Hello(AppHostServices services) : Application(services)
{
    protected override void OnInitialize() => RunWhenInactive = true;
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(28, 38, 55));
        graphics.SetColor(new Color(149, 211, 246));
        graphics.FillRect(80, 100, 480, 200);
    }
}
