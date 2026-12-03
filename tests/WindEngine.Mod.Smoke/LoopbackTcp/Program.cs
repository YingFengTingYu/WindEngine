using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

if (args is ["--player-info"])
{
    var version = typeof(DotNetModBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported} {version}");
    return;
}

if (args is not [var mode, ..] || mode is not ("standalone" or "game"))
{
    throw new ArgumentException("Usage: LoopbackTcp (standalone|game) [--guests directory] [--nkg directory] [--nkg-stream directory] [--replay-cases manifest.tsv] | --player-info");
}

string? guests = null;
string? nkg = null;
string? nkgStream = null;
string? replayCases = null;
for (int i = 1; i < args.Length; i += 2)
{
    switch (args[i..])
    {
        case ["--guests", var directory, ..] when guests == null:
            guests = directory;
            break;
        case ["--nkg", var directory, ..] when nkg == null:
            nkg = directory;
            break;
        case ["--nkg-stream", var directory, ..] when nkgStream == null:
            nkgStream = directory;
            break;
        case ["--replay-cases", var manifest, ..] when replayCases == null:
            replayCases = manifest;
            break;
        default:
            throw new ArgumentException($"Unexpected or incomplete option {args[i]}.");
    }
}

using var host = new LoopbackHookHost(mode == "game");
if (guests != null || (nkg == null && nkgStream == null && replayCases == null))
{
    guests ??= Path.Combine(AppContext.BaseDirectory, "guests");
    const string invalid = "FailedEntry.dll";
    var failedEntry = new ModPackage(invalid, new Dictionary<string, byte[]>
    {
        [invalid] = File.ReadAllBytes(Path.Combine(guests, invalid))
    });
    foreach (string framework in new[] { "net10.0", "net11.0" })
    {
        const string name = "LoopbackGuest.dll";
        byte[] image = File.ReadAllBytes(Path.Combine(guests, framework, name));
        Console.WriteLine($"{mode} {framework} guest SHA-256 {Convert.ToHexString(SHA256.HashData(image))}");
        var package = new ModPackage(name, new Dictionary<string, byte[]> { [name] = image });
        new LoopbackScenario(host, package, failedEntry).Run();
        Console.WriteLine($"PASS {mode} {framework} loopback TCP");
    }
}

if (nkg != null)
{
    NkgLoopbackScenario.Run(host, mode, nkg);
}
if (replayCases != null)
{
    ContractReplay.Verify(replayCases, () => host.Invoke("leanclr.case", []));
}
if (nkgStream != null)
{
    try
    {
        NkgLoopbackScenario.RunStream(host, mode, nkgStream);
    }
    catch (Exception error)
    {
        Console.Error.WriteLine(error);
        Environment.ExitCode = 1;
    }
}
