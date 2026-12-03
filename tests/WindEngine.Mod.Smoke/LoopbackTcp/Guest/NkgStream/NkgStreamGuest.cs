using NKGGameFramework.Core;
using NKGGameFramework.Hosting.Diagnostics;
using WindEngine.Mod;

public static class NkgStreamGuest
{
    private static RuntimeContext? runtime;

    public static async Task Main()
    {
        var host = await GameDebugHost.StartAsync(options => options.Url = "http://127.0.0.1:0");
        int port = host.BaseAddress.Port;
        try
        {
            NkgStreamClient.Verify(port, () => { }, PublishFrame);
        }
        finally
        {
            try
            {
                Release();
            }
            finally
            {
                await host.DisposeAsync();
            }
        }
        NkgStreamClient.VerifyConnectionRefused(port);
        Console.WriteLine("PASS desktop listener refused connections after unload.");
        Console.WriteLine("PASS desktop NKG snapshot stream.");
    }

    [ModCallback("nkg.stream.frame")]
    public static int PublishFrame()
    {
        runtime ??= new RuntimeContext();
        runtime.Update(0.25, 0.25);
        return checked((int)runtime.Time.Frame);
    }

    [ModCallback("nkg.stream.release")]
    public static void Release()
    {
        runtime?.Dispose();
        runtime = null;
    }
}
