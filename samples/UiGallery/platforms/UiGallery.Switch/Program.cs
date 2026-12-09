using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Platforms.Switch;
using WindEngine.Samples.UiGallery;

namespace UiGallery.Switch
{
    internal static class Program
    {
        [UnmanagedCallersOnly(EntryPoint = "wind_switch_main", CallConvs = [typeof(CallConvCdecl)])]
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
