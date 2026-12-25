using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Linux;

internal sealed class GraphicsAutoSmoke(AppHostServices services) : Application(services)
{
    private int frames;

    internal static void Run(LinuxWindowSystem system, GraphicsBackend expected)
    {
        var directory = Directory.CreateTempSubdirectory("wind-linux-selection-");
        try
        {
            var host = new LinuxHost(new LinuxWindowOptions
            {
                StorageDirectory = directory.FullName, WindowSystem = system,
                Width = 320, Height = 200, EnableAudio = false, EnableMicrophone = false
            });
            GraphicsAutoSmoke app = null;
            host.Run(services => app = new GraphicsAutoSmoke(services) { RunWhenInactive = true });
            if (app is not { frames: 5, IsDisposed: true } || host.ActiveGraphicsBackend != expected || host.WindowHandle != 0)
                throw new Exception($"Expected {expected} and five frames, got {host.ActiveGraphicsBackend} and {app?.frames}.");
            Console.WriteLine($"PASS {system} Auto -> {host.ActiveGraphicsBackend}, five frames and clean shutdown.");
        }
        finally { directory.Delete(true); }
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(26, 72, 94));
        if (++frames == 5) RequestExit();
    }
}
