#nullable enable
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

namespace Hello.Mod.Game;

internal static class LinkedCoinReplay
{
    internal const string Manifest = "CoinAwards.dll";
    internal const string Module = "CoinAwardRules.netmodule";

    internal static void Run(ModPackage lua, ModPackage luaReplacement, ModPackage roundJs, ModPackage ungrantedJs,
        (byte[] Manifest, byte[] Module, int Bonus) initial, (byte[] Manifest, byte[] Module, int Bonus) next,
        byte[]? rejectedManifest, DotNetModBackend backend, Action<string> report,
        Action<string, int[], int, int>? present = null, ModPackage? javascriptReplacement = null)
    {
        (string Stage, int ExpectedAward, Action<ModSession> Attempt)[] rejections = [];
        if (rejectedManifest != null)
        {
            var missing = Awards(next.Manifest, null);
            var stale = Awards(next.Manifest, initial.Module);
            var failing = Awards(rejectedManifest, next.Module);
            int queuedAward = 28 + initial.Bonus;
            rejections = [
                ("Missing module", queuedAward, session => Reject<FileNotFoundException>(session, missing, Module)),
                ("Stale module", queuedAward, session => Reject<FileLoadException>(session, stale, $"Manifest hash mismatch for '{Module}'.")),
                ("Failed entry", 28, session => Reject<InvalidOperationException>(session, failing, "Rejected after initializing coin awards."))
            ];
        }

        CoinGameScenario.Run(lua, luaReplacement, roundJs, ungrantedJs, Awards(initial.Manifest, initial.Module),
            report, present, Awards(next.Manifest, next.Module), backend, (initial.Bonus, next.Bonus),
            verifyWideScore: true, javascriptReplacement: javascriptReplacement, rejectedReloads: rejections);

        void Reject<T>(ModSession session, ModPackage package, string message) where T : Exception
        {
            try { session.Reload(backend, package); }
            catch (T error) when (error.Message.Contains(message, StringComparison.Ordinal)) { return; }
            throw new InvalidOperationException($"Expected the reload to throw {typeof(T).Name} containing '{message}'.");
        }
    }

    private static ModPackage Awards(byte[] manifest, byte[]? module)
    {
        var files = new Dictionary<string, byte[]> { [Manifest] = manifest };
        if (module != null) files.Add(Module, module);
        return new ModPackage(Manifest, files);
    }
}
