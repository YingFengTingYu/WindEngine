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
                case ["--linked-player-info"]:
                    Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported}");
                    foreach (Type type in new[] { typeof(ModPackage), typeof(DotNetModBackend), typeof(JavaScriptModBackend), typeof(LuaModBackend) })
                    {
                        var assembly = type.Assembly;
                        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                        Console.WriteLine($"{assembly.GetName().Name} {version}");
                    }
                    return true;
                case ["--linked-coins", var directory, "net10.0"]:
                    PlayCoins(directory, "net10.0", "net11.0", (6, 9));
                    return true;
                case ["--linked-coins", var directory, "net11.0"]:
                    PlayCoins(directory, "net11.0", "net10.0", (9, 6));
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

        private static void PlayCoins(string directory, string initial, string replacement, (int Initial, int Replacement) bonuses)
        {
            var scripts = new ModFiles(Path.Combine(AppContext.BaseDirectory, "mods"));
            CoinGameScenario.Run(scripts.Text("bonus.lua"), scripts.Text("bonus-v2.lua"),
                scripts.Text("round.js"), scripts.Text("ungranted.js"), ReadAwards(initial), Console.WriteLine,
                csharpReplacement: ReadAwards(replacement),
                csharpBackend: new DotNetModBackend().WithExplicitGarbageCollection(),
                csharpBonuses: bonuses);

            ModPackage ReadAwards(string framework)
            {
                const string manifest = "CoinAwards.dll";
                const string module = "CoinAwardRules.netmodule";
                string package = Path.Combine(directory, framework);
                return new ModPackage(manifest, new Dictionary<string, byte[]>
                {
                    [manifest] = File.ReadAllBytes(Path.Combine(package, manifest)),
                    [module] = File.ReadAllBytes(Path.Combine(package, module))
                });
            }
        }
    }
}
