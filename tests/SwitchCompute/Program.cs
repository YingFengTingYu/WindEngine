using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Switch.Homebrew;

internal static class Program
{
    private static int Main()
    {
        try
        {
            using var host = new SwitchHost(services => new ComputeProbe(services), new("sdmc:/switch/wind-compute")
            {
                GraphicsBackend = GraphicsBackend.Deko3d,
                SaveMode = SwitchSaveMode.DevelopmentSd
            });
            host.Run();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}

internal sealed class ComputeProbe(AppHostServices services) : Application(services)
{
    private Color status = new(0, 0, 0);
    protected override void OnInitialize()
    {
        try
        {
            ComputeReadback.Run(Render);
            ChannelTextureReadback.Run(Render, requireAll: true);
            status = new Color(0, 255, 0);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            status = new Color(255, 0, 0);
        }
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(status);
}
