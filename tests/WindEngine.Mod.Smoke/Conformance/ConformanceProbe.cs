#nullable enable
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("leanclr.case", "System.Void", new string[0])]

internal static class ConformanceProbe
{
    internal static void Run(Dictionary<string, byte[]> files) => Run(files, new DotNetModBackend());

    internal static void Run(Dictionary<string, byte[]> files, DotNetModBackend backend, Action? dispatch = null)
    {
        var host = typeof(ConformanceProbe).Assembly;
        using var session = new ModSession(host);
        session.Reload(backend, new ModPackage("Adapter.dll", files));
        if (dispatch != null)
        {
            dispatch();
            return;
        }

        if (!ModDispatch.TryInvoke(host.GetName().Name + ":leanclr.case", null, [],
            (_, _) => throw new InvalidOperationException("No test adapter."), out _))
        {
            throw new InvalidOperationException("No active test callback.");
        }
    }
}
