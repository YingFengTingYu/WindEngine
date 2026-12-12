using WindEngine.Graphics.Rendering;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.Switch;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.Switch
{
    internal static class Program
    {
        [UnmanagedCallersOnly(EntryPoint = "wind_switch_main", CallConvs = [typeof(CallConvCdecl)])]
        private static int Main()
        {
            try
            {
                using SwitchHost host = new(services => new ComputeApp(services), new("sdmc:/switch/wind-compute-shader")
                {
                    GraphicsBackend = GraphicsBackend.Deko3d,
                    SaveMode = SwitchSaveMode.DevelopmentSd,
                    EnableAudio = false
                });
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
