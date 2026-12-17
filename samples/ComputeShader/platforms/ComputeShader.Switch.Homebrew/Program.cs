using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Switch.Homebrew;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.Switch.Homebrew
{
    internal static class Program
    {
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
