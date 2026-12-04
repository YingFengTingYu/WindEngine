using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class GuestContractsReplay
{
    internal static string Run(byte[] image)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        using var session = new ModSession(typeof(GuestContractsReplay).Assembly);
        var backend = new DotNetModBackend().WithAssemblyStreams().WithExplicitGarbageCollection().WithConsole(output, errors);
        var package = new ModPackage("GuestContracts.dll", new Dictionary<string, byte[]> { ["GuestContracts.dll"] = image });
        session.Reload(backend, package);
        if (Varargs() != 9) throw new InvalidOperationException("Guest varargs result differs.");
        output.WriteLine("PASS guest varargs, typed references, constructor, and invalid cookie rejection.");

        Isolation();
        Collection();
        // Isolation installs a dependency in the default context. Start Resolving in a fresh VM.
        session.Reload(backend, package);
        Resolving();
        output.WriteLine("PASS guest custom AssemblyLoadContext identity, isolation, collectible unload, and Resolving callbacks.");

        session.Reload(backend, package);
        Contexts();
        output.WriteLine("PASS guest collectible Task cache and cross-context AssemblyRef fallback.");
        if (errors.GetStringBuilder().Length != 0) throw new InvalidOperationException(errors.ToString());
        return output.ToString();
    }

    [ModHook("evidence.varargs")]
    private static int Varargs() => -1;

    [ModHook("evidence.isolation")]
    private static void Isolation() => throw new InvalidOperationException("Guest isolation hook was skipped.");

    [ModHook("evidence.collection")]
    private static void Collection() => throw new InvalidOperationException("Guest collection hook was skipped.");

    [ModHook("evidence.resolving")]
    private static void Resolving() => throw new InvalidOperationException("Guest resolving hook was skipped.");

    [ModHook("evidence.contexts")]
    private static void Contexts() => throw new InvalidOperationException("Guest context regressions were skipped.");
}
