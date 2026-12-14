using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Platforms.Haiku;
using WindEngine.Samples;

namespace Hello.Haiku;

public static class Entry
{
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Run(nint services)
    {
        try
        {
            var host = new HaikuHost(services, new() { Title = "WindEngine · Haiku", ApplicationId = "windengine-hello" });
            host.Run(static app => new HelloApp(app));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
