using WindEngine.Platforms.Uwp;
using WindEngine.Samples.UiGallery;

namespace UiGallery.Uwp
{
    internal static class Program
    {
        [MTAThread]
        private static void Main() => UwpEntryPoint.Run(services => new GalleryApp(services),
            new UwpHostOptions { Title = WindEngine.Generated.AppInfo.Title });
    }
}
