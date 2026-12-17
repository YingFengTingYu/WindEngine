using WindEngine.Platforms.Switch.Homebrew;
using WindEngine.Samples;

namespace Hello.Switch.Homebrew
{
    internal static class Program
    {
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
