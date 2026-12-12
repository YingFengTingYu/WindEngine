using WindEngine.App;
using WindEngine.Graphics.Rendering;
using WindEngine;

namespace WindEngine.Samples.UiGallery
{
    internal sealed record DesktopLaunch(GraphicsBackend Backend, int FrameLimit, string Demo)
    {
        internal const string Title = "WindEngine 项目教程";
        internal const int Width = 1280;
        internal const int Height = 720;

        internal static DesktopLaunch Parse(string[] args)
        {
            GraphicsBackend backend = args.Length > 0 ? Enum.Parse<GraphicsBackend>(args[0], true) : GraphicsBackend.Auto;
            int frames = args.Length > 1 ? int.Parse(args[1]) : 0;
            string demo = args.Length > 2 ? args[2] : null;
            return new(backend, frames, demo);
        }

        internal Application CreateApp(AppHostServices services) => new GalleryApp(services, initialDemo: Demo, frameLimit: FrameLimit);
    }
}
