using Bootsharp;
using WindEngine;
using WindEngine.Platforms.Web;

public static partial class Program
{
    public static void Main()
    {
    }

    [Import]
    public static partial IBrowserBridge GetBridge();
    [Export]
    public static IBrowserSession Create(string backend, int width, int height)
    {
        GraphicsBackend kind = backend switch
        {
            "webgpu" => GraphicsBackend.WebGPU,
            _ => GraphicsBackend.WebGL
        };
        return new BrowserHost(GetBridge(), services => new HelloApp(services, backend, 0), new BrowserHostOptions { GraphicsBackend = kind, Width = width, Height = height, LogicalWidth = 960, LogicalHeight = 540 });
    }
}
