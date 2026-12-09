using Hello.Mod;
using Hello.Mod.Game;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
#if DELEGATE_REPLAY
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#endif

#if EXTERNAL_CORECLR_CONTRACTS
if (ExternalCoreClrProbe.TryRunCommandLine(args)) return;
#endif
#if LINKED_MODULE_REPLAY
if (LinkedModuleReplay.TryRun(args)) return;
#endif
#if SHARPZIP_RULES_REPLAY
if (args is ["--sharpzip-rules", var ruleDirectory])
{
    SharpZipRulesReplay.Run(ruleDirectory);
    return;
}
#endif
#if GUEST_CONTRACTS_REPLAY
if (args is ["--guest-contracts", var guestContracts])
{
    Console.Write(GuestContractsReplay.Run(File.ReadAllBytes(guestContracts)));
    return;
}
#endif

var mods = new ModFiles(Path.Combine(AppContext.BaseDirectory, "mods"));
ModPackage? replacement = null;
DotNetModBackend? backend = null;
#if DELEGATE_REPLAY
if (args is ["--delegate-player-info"])
{
    var version = typeof(DotNetModBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported} {version}");
    return;
}

if (args is ["--framework-map", var frameworkMapDirectory, .. var dependencyNames])
{
    var dependencies = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    foreach (var name in dependencyNames)
    {
        if (name != Path.GetFileName(name) || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Expected a fixture DLL filename, got '{name}'.");
        dependencies.Add(name, File.ReadAllBytes(Path.Combine(frameworkMapDirectory, name)));
    }
    FrameworkMapReplay.Verify(File.ReadAllBytes(Path.Combine(frameworkMapDirectory, "Adapter.dll")),
        File.ReadAllBytes(Path.Combine(frameworkMapDirectory, "FrameworkMap.dll")),
        File.ReadAllLines(Path.Combine(frameworkMapDirectory, "expected.txt")), Console.WriteLine, dependencies);
    return;
}

if (args is ["--csharp-replacement", var directory])
{
    replacement = new ModFiles(directory).Assembly("CSharpAwards", "MathNet.Numerics.dll");
    backend = new DotNetModBackend().WithConsole(Console.Out, Console.Error);
}
else if (args.Length != 0)
{
    throw new ArgumentException("Usage: Hello.Mod.Game [--delegate-player-info | --framework-map directory [dependency.dll ...] | --csharp-replacement directory]");
}
#endif

CoinGameScenario.Run(mods.Text("bonus.lua"), mods.Text("bonus-v2.lua"), mods.Text("round.js"),
    mods.Text("ungranted.js"), mods.Assembly("CSharpAwards", "MathNet.Numerics.dll"), Console.WriteLine,
    csharpReplacement: replacement, csharpBackend: backend);
