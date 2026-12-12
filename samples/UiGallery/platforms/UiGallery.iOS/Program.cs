using WindEngine.App;
using UIKit;
using Foundation;
using WindEngine;
using WindEngine.Platforms.iOS;
using WindEngine.Samples.UiGallery;

namespace UiGallery.iOS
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
        protected override Application CreateApp(AppHostServices services) => new GalleryApp(services);
    }
}
