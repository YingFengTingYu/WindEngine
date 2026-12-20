using WindEngine.Platforms.Uwp;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.Uwp
{
    internal static class Program
    {
        [MTAThread]
        private static void Main() => UwpEntryPoint.Run(services => new ComputeApp(services),
            new UwpHostOptions { Title = WindEngine.Generated.AppInfo.Title, EnableAudio = false });
    }
}
