using System.Runtime.CompilerServices;
using Hello.Mod;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

#if EXTERNAL_CORECLR_CONTRACTS
if (ExternalCoreClrProbe.TryRunCommandLine(args)) return;
#endif

bool verify = args.Contains("--verify");
#if STANDALONE_CONTRACTS
if (args.Contains("--standalone-contracts"))
{
    Console.WriteLine(StandalonePlayerProbe.RunDirectory(Path.Combine(AppContext.BaseDirectory, "mods", "standalone")));
    if (!verify) return;
}
#endif
if (verify && !args.Contains("--managed") && RuntimeFeature.IsDynamicCodeSupported)
{
    throw new InvalidOperationException("Run --verify on the published native player.");
}

var files = new ModFiles(Path.Combine(AppContext.BaseDirectory, "mods"));
var rules = new ScoreRules(bonus: 3);
var gameplay = typeof(ScoreRules).Assembly;
var lua = new LuaModBackend();
var js = new JavaScriptModBackend();
var dotnet = new DotNetModBackend();
var bindings = ModBindings.FromAssemblies(gameplay);

ModSession OpenMod() => new(gameplay)
{
    GameApi = bindings.Allow("bonus", "round")
};

void Show(string change, int expected)
{
    int score = rules.Award(10);
    Console.WriteLine($"{change,-22} {score}");
    if (verify && score != expected)
    {
        throw new InvalidOperationException($"Expected score {expected} after {change}, got {score}.");
    }
}

Show("Game", 11);
using (var bonus = OpenMod())
{
    using (var doubled = OpenMod())
    {
        using (var cs = OpenMod())
        {
            using (var vb = OpenMod())
            {
                using (var fs = OpenMod())
                {
                    bonus.Reload(lua, files.Text("bonus.lua"));
                    Show("+ Lua", 14);
                    doubled.Reload(js, files.Text("double.js"));
                    Show("+ JavaScript", 28);
                    cs.Reload(dotnet, files.Assembly("CSharpAwards", "MathNet.Numerics.dll"));
                    Show("+ C# and Math.NET", 34);
                    vb.Reload(dotnet, files.Assembly("VisualBasicAwards"));
                    Show("+ VB", 38);
                    fs.Reload(dotnet, files.Assembly("FSharpAwards"));
                    Show("+ F#", 114);

                    bonus.Reload(lua, ModPackage.FromText("update.lua", """
        hook("score.award.v1", function() return proceed() + 1 end)
        """));
                    Show("Reload Lua", 102);
                    doubled.Dispose();
                    Show("Unload JavaScript", 66);
                }
            }
        }
    }
}

Show("Unload all", 11);
if (verify)
{
    SmokeTests.Run(files, Path.Combine(AppContext.BaseDirectory, "mods", "clr-results.json"));
#if MONO_CONTRACTS
    if (args.Contains("--mono-contracts"))
        MonoContractProbe.RunDirectory(Path.Combine(AppContext.BaseDirectory, "mods", "mono"));
#endif
#if CORECLR_CONTRACTS
    if (args.Contains("--coreclr-contracts"))
        CoreClrContractProbe.RunDirectory(Path.Combine(AppContext.BaseDirectory, "mods", "coreclr"));
#endif
}
