using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Platforms.Switch;
using WindEngine.Samples;

namespace Hello.Switch
{
    internal static class Program
    {
        [UnmanagedCallersOnly(EntryPoint = "wind_switch_main", CallConvs = [typeof(CallConvCdecl)])]
        private static int Main()
        {
            try
            {
                using SwitchHost host = new(services => new HelloApp(services), new("sdmc:/switch/wind-hello") { SaveMode = SwitchSaveMode.DevelopmentSd });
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
