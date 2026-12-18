using WindEngine.App;
using WindEngine.Graphics.Rendering;
using WindEngine;

namespace WindEngine.Samples.ComputeShader;

internal sealed record DesktopLaunch(GraphicsBackend Backend, int FrameLimit)
{
    internal const int Width = 1100;
    internal const int Height = 720;

    internal static DesktopLaunch Parse(string[] args, params GraphicsBackend[] supported)
    {
        GraphicsBackend backend = supported[0];
        int frameLimit = 0;
        if (args.Length > 0 && (!Enum.TryParse(args[0], ignoreCase: true, out backend) || !supported.Contains(backend)))
            throw new ArgumentException($"Choose a graphics backend from: {string.Join(", ", supported)}.");
        if (args.Length > 2 || (args.Length == 2 && (!int.TryParse(args[1], out frameLimit) || frameLimit <= 0)))
            throw new ArgumentException("Pass a backend and, optionally, a positive frame count.");
        return new(backend, frameLimit);
    }

    internal Application CreateApp(AppHostServices services) => new ComputeApp(services, FrameLimit);
}
