using WindEngine.App;
using WindEngine.Graphics.Rendering;
using UIKit;
using Foundation;
using WindEngine;
using WindEngine.Platforms.MacCatalyst;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.MacCatalyst
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            UIApplication.Main(args, null, typeof(GameDelegate));
        }
    }

    [Register("GameDelegate")]
    public sealed class GameDelegate : MacCatalystAppDelegate
    {
        protected override MacCatalystHostOptions HostOptions => new() { Backend = GraphicsBackend.Metal, EnableAudio = false };
        protected override Application CreateApp(AppHostServices services) => new ComputeApp(services);
    }
}
