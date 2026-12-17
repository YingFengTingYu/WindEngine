using WindEngine.Platforms.Switch.Homebrew;
using WindEngine.Samples.UiGallery;

namespace UiGallery.Switch.Homebrew
{
    internal static class Program
    {
        private static int Main()
        {
            try
            {
                using SwitchHost host = new(services => new GalleryApp(services), new("sdmc:/switch/wind-ui-gallery") { SaveMode = SwitchSaveMode.DevelopmentSd });
                host.Run();
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}
