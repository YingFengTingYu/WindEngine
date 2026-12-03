using NKGGameFramework.Hosting.Diagnostics;
using WindEngine.Mod;

public static class NkgHealthGuest
{
    private static GameDebugHost? host;

    [ModCallback("nkg.health.start")]
    public static int Start()
    {
        if (host != null)
        {
            throw new InvalidOperationException("The NKG debug host is already running.");
        }

        host = GameDebugHost.StartAsync(options => options.Url = "http://127.0.0.1:0", default).GetAwaiter().GetResult();
        return host.BaseAddress.Port;
    }

    // Enter the session so it can resume the original host's socket awaiters.
    [ModCallback("nkg.health.pump")]
    public static void Pump() { }

    [ModCallback("nkg.health.stop")]
    public static void Stop()
    {
        if (host is { } active)
        {
            active.DisposeAsync().GetAwaiter().GetResult();
            host = null;
        }
    }
}
