using Hello.Mod;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class LibraryProfileProbe
{
    public static int Run(byte[] entry, byte[] rules, byte[] immutable)
    {
        const string name = "LibraryProfileGuest.dll";
        const string library = "System.Collections.Immutable.dll";
        var files = new Dictionary<string, byte[]> { [name] = entry, ["ImmutableRules.dll"] = rules };
        var gameLibraries = new ModPackage(library, new Dictionary<string, byte[]> { [library] = immutable });
        var backend = new DotNetModBackend().WithLibraries(gameLibraries);
        using var session = new ModSession(typeof(ScoreRules).Assembly);
        session.Reload(backend, new ModPackage(name, files));
        var game = new ScoreRules(0);
        if (game.Award(9) != 50)
        {
            throw new InvalidOperationException("Host-supplied immutable stack returned an incorrect value.");
        }
        // A mod cannot replace the host-supplied assembly, even with its original bytes.
        files[library] = immutable;
        try { session.Reload(backend, new ModPackage(name, files)); }
        catch (InvalidDataException error) when (error.Message.Contains("reserved assembly name", StringComparison.Ordinal))
        {
            return game.Award(11);
        }
        throw new InvalidOperationException("The mod replaced a game-supplied library.");
    }
}
