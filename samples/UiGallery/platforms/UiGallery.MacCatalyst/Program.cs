using WindEngine.App;
using UIKit;
using Foundation;
using WindEngine;
using WindEngine.Platforms.MacCatalyst;
using WindEngine.Samples.UiGallery;

namespace UiGallery.MacCatalyst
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
        protected override Application CreateApp(AppHostServices services) => new GalleryApp(services);
    }
}
