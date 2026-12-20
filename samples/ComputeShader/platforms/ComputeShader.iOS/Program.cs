using WindEngine.App;
using WindEngine.Graphics.Rendering;
using UIKit;
using Foundation;
using WindEngine;
using WindEngine.Platforms.iOS;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.iOS
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            UIApplication.Main(args, null, typeof(GameDelegate));
        }
    }

    [Register("GameDelegate")]
    public sealed class GameDelegate : IOSAppDelegate
    {
        protected override IOSHostOptions HostOptions => new() { Backend = GraphicsBackend.Metal, EnableAudio = false };
        protected override Application CreateApp(AppHostServices services) => new ComputeApp(services);
    }
}
