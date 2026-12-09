using WindEngine;
using WindEngine.Platforms.iOS.Legacy;
using WindEngine.Samples.UiGallery;

namespace UiGallery.iOS.Legacy
{
    internal static class Program
    {
        private static int Main()
        {
            using LegacyIOSHost host = new(services => new GalleryApp(services));
            return host.Run();
        }
    }
}
