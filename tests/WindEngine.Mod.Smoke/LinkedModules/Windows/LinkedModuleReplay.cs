using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hello.Mod;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

namespace Hello.Mod.Game
{
    internal static class LinkedModuleReplay
    {
        internal static bool TryRun(string[] arguments)
        {
            switch (arguments)
            {
                case ["--native-wide-layout"]:
                    WideTupleLayout.Measure(Console.Out);
                    return true;
                case ["--linked-player-info"]:
                    Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported}");
                    foreach (Type type in new[] { typeof(ModPackage), typeof(DotNetModBackend), typeof(JavaScriptModBackend), typeof(LuaModBackend) })
                    {
                        var assembly = type.Assembly;
                        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                        Console.WriteLine($"{assembly.GetName().Name} {version}");
                    }
                    return true;
                case ["--linked-coins", var directory, var target, .. var options]
                    when target is "net10.0" or "net11.0" && options is [] or ["--check-rejected-reloads"] or ["--check-rejected-reloads", _]:
                    bool fromNet10 = target == "net10.0";
                    PlayCoins(directory, target, fromNet10 ? "net11.0" : "net10.0", fromNet10 ? (6, 9) : (9, 6),
                        checkRejectedReloads: options.Length != 0, javascriptReplacement: options.Length == 2 ? options[1] : null);
                    return true;
                case ["--linked-rewards", var directory]:
                    RewardReplay.Run("cast", directory);
                    return true;
                case ["--replay-cases", var manifest]:
                    ContractReplay.Verify(manifest);
                    return true;
                default:
                    return false;
            }
        }

        private static void PlayCoins(string directory, string initial, string replacement, (int Initial, int Replacement) bonuses,
            bool checkRejectedReloads, string? javascriptReplacement)
        {
            var scripts = new ModFiles(Path.Combine(AppContext.BaseDirectory, "mods"));
            var rejected = checkRejectedReloads
                ? File.ReadAllBytes(Path.Combine(directory, "rejected", replacement, LinkedCoinReplay.Manifest))
                : null;
            LinkedCoinReplay.Run(scripts.Text("bonus.lua"), scripts.Text("bonus-v2.lua"), scripts.Text("round.js"),
                scripts.Text("ungranted.js"), ReadAwards(initial, bonuses.Initial), ReadAwards(replacement, bonuses.Replacement),
                rejected, new DotNetModBackend().WithExplicitGarbageCollection(), Console.WriteLine,
                javascriptReplacement: javascriptReplacement == null ? null :
                    ModPackage.FromText(Path.GetFileName(javascriptReplacement), File.ReadAllText(javascriptReplacement)));

            (byte[], byte[], int) ReadAwards(string target, int bonus) =>
                (File.ReadAllBytes(Path.Combine(directory, target, LinkedCoinReplay.Manifest)),
                 File.ReadAllBytes(Path.Combine(directory, target, LinkedCoinReplay.Module)), bonus);
        }
    }
}
