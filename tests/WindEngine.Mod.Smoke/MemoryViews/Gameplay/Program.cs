using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Mod.DotNet;

try
{
    if (args is ["--player-info"])
    {
        var version = typeof(DotNetModBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported} {version}");
        return 0;
    }
    if (args is ["--replay-cases", var manifest])
    {
        ContractReplay.Verify(manifest);
        return 0;
    }
    if (args is [var test, var mods] && test is ("cast" or "memory"))
    {
        RewardReplay.Run(test, mods);
        return 0;
    }
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
Console.Error.WriteLine("Usage: MemoryRewardGame <cast|memory> <mod directory> | --replay-cases <manifest.tsv> | --player-info");
return 2;
