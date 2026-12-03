using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Bootsharp;
using Hello.Mod.Game;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

public static partial class WebModProbe
{
    [Export]
    public static string GetLinkedGamePlayerInfo()
    {
        RequireNativeBrowser();
        var version = typeof(DotNetModBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return $"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported} {version}";
    }

    [Export]
    public static string RunLinkedCoinGame(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] initial, byte[] initialModule, byte[] replacement, byte[] replacementModule, int initialBonus, int replacementBonus)
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        using var errors = new StringWriter();
        var backend = new DotNetModBackend().WithExplicitGarbageCollection().WithConsole(results, errors);
        CoinGameScenario.Run(ModPackage.FromText("bonus.lua", lua), ModPackage.FromText("bonus-v2.lua", luaReplacement),
            ModPackage.FromText("round.js", roundJs), ModPackage.FromText("ungranted.js", ungrantedJs),
            CreateLinkedAwards(initial, initialModule), results.WriteLine, PresentCoinGameFrame,
            CreateLinkedAwards(replacement, replacementModule), backend, csharpBonuses: (initialBonus, replacementBonus));
        if (errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException(errors.ToString());
        }
        return results.ToString();
    }

    [Export]
    public static string GetNativeTupleLayout()
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        TupleLayout.Measure(results);
        return results.ToString();
    }

    [Export]
    public static string GetInterpretedTupleLayout(byte[] adapter, byte[] guest)
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        using var errors = new StringWriter();
        ConformanceProbe.Run(new() { ["Adapter.dll"] = adapter, ["TupleLayout.dll"] = guest },
            new DotNetModBackend().WithConsole(results, errors));
        if (errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException(errors.ToString());
        }
        return results.ToString();
    }

    private static ModPackage CreateLinkedAwards(byte[] assembly, byte[] module) =>
        new("CoinAwards.dll", new Dictionary<string, byte[]>
        {
            ["CoinAwards.dll"] = assembly,
            ["CoinAwardRules.netmodule"] = module
        });
}
