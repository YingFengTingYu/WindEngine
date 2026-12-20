using WindEngine.App;
using WindEngine.Graphics.Rendering;
using AppKit;
using Foundation;
using WindEngine;
using WindEngine.Platforms.macOS;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.macOS
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            NSApplication.Init();
            NSApplication.SharedApplication.Delegate = new GameDelegate();
            NSApplication.Main(args);
        }
    }

    [Register("GameDelegate")]
    public sealed class GameDelegate : MacOSAppDelegate
    {
        protected override MacOSHostOptions HostOptions => new()
        {
            Title = WindEngine.Generated.AppInfo.Title,
            Backend = GraphicsBackend.Metal,
            EnableAudio = false
        };
        protected override Application CreateApp(AppHostServices services) => new ComputeApp(services);
    }
}
