using Hello.Mod;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class ImportProbe
{
    public static int Run(byte[] guest)
    {
        const string identity = "NativeImports, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";
        const string file = "NativeImports.dll";
        var rules = new ScoreRules(3);
        var package = new ModPackage(file, new Dictionary<string, byte[]> { [file] = guest });
        var gain = DotNetModImport.PInvoke("mod_rules", "gain", "gain", typeof(int), typeof(int));
        var round = DotNetModImport.InternalCall(identity, "NativeImports.Awards", "Round", "round", typeof(string));
        var backend = new DotNetModBackend(gain, round);
        using var session = new ModSession(typeof(ScoreRules).Assembly)
        {
            GameApi = (receiver, id, args) => (id, args) switch
            {
                ("gain", [int points]) when ReferenceEquals(rules, receiver) => 2 * points,
                ("round", []) => "final",
                _ => throw new InvalidOperationException("Unexpected game call.")
            }
        };
        session.Reload(backend, package);
        using (var optional = new ModSession(typeof(ScoreRules).Assembly))
        {
            optional.Reload(new DotNetModBackend(round).WithOptionalPInvokes(), package);
            if (rules.Award(-1) != 42)
            {
                throw new InvalidOperationException("The mod did not run its managed P/Invoke fallback.");
            }
        }
        foreach (var incomplete in new[]
        {
            new DotNetModBackend(gain),
            new DotNetModBackend(round, DotNetModImport.PInvoke("mod_rules", "gain", "gain", typeof(int), typeof(long))),
            new DotNetModBackend(gain, DotNetModImport.InternalCall(identity.Replace("1.0.", "2.0."),
                "NativeImports.Awards", "Round", "round", typeof(string)))
        })
        {
            try { session.Reload(incomplete, package); }
            catch (Exception error) when (error.Message.Contains("Unregistered native/runtime import", StringComparison.Ordinal))
            {
                if (rules.Award(4) != 13)
                {
                    throw new InvalidOperationException("Failed reload changed the active mod.");
                }

                continue;
            }
            throw new InvalidOperationException("Expected an exact guest import match.");
        }
        using (var denied = new ModSession(typeof(ScoreRules).Assembly))
        {
            denied.Reload(backend, package);
            try { rules.Award(10); }
            catch (Exception error) when (error.GetBaseException().Message.Contains("has not granted", StringComparison.Ordinal))
            {
                denied.Dispose();
                var score = rules.Award(10);
                return score == 25 ? score : throw new InvalidOperationException($"Unexpected import result {score}.");
            }
            throw new InvalidOperationException("A registration requires the session game API grant.");
        }
    }
}
