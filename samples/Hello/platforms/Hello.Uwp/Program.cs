using WindEngine.Platforms.Uwp;
using WindEngine.Samples;

namespace Hello.Uwp
{
    internal static class Program
    {
        [MTAThread]
        private static void Main() => UwpEntryPoint.Run(services => new HelloApp(services),
            new UwpHostOptions { Title = WindEngine.Generated.AppInfo.Title });
    }
}
