using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

#if GSHARP_CONFORMANCE_PROBE
if (args is ["--probe-info"])
{
    Console.WriteLine($"{RuntimeInformation.ProcessArchitecture} {System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported} {RuntimeInformation.FrameworkDescription}");
    return;
}
if (args is ["--probe", var guestPath, var adapterPath, .. var options])
{
    var probeBackend = options switch
    {
        [] or ["default", ..] => new DotNetModBackend(),
        [var profile, ..] when ConformanceProbe.IsLanguageRuntimeProfile(profile) => ConformanceProbe.CreateLanguageRuntimeBackend(profile),
        ["gc", ..] => new DotNetModBackend().WithExplicitGarbageCollection(),
        ["gc-extended", ..] => ConformanceProbe.CreateExtendedBackend().WithExplicitGarbageCollection(),
        ["extended-system", ..] => ConformanceProbe.CreateExtendedBackend().WithSystemInformation(),
        ["extended-system-files", ..] => ConformanceProbe.CreateExtendedBackend()
            .WithSystemInformation().WithPackageFileSystem(),
        _ => throw new ArgumentException("Expected --probe <guest.dll> <adapter.dll> [gc[-extended] | extended-system[-files] | language-runtime | dlr-suite] <dependency.dll> ... [--library <framework.dll>].")
    };
    var files = new Dictionary<string, byte[]>
    {
        [Path.GetFileName(guestPath)] = File.ReadAllBytes(guestPath),
        ["Adapter.dll"] = File.ReadAllBytes(adapterPath)
    };
    if (options.Length > 0)
    {
        var libraryPaths = new List<string>();
        for (int i = 1; i < options.Length; i++)
        {
            if (options[i] == "--library") libraryPaths.Add(options[++i]);
            else files.Add(Path.GetFileName(options[i]), File.ReadAllBytes(options[i]));
        }
        probeBackend = ConformanceProbe.WithLibraryFiles(probeBackend, libraryPaths);
    }
    ConformanceProbe.Run(files, probeBackend.WithConsole(Console.Out, Console.Error));
    return;
}
#endif

if (args.Length != 2)
{
    throw new ArgumentException("Pass the .NET 10 and .NET 11 G# guest output directories.");
}

var (first, firstHash, firstMvid) = ReadGuest(args[0], 10);
var (replacement, replacementHash, replacementMvid) = ReadGuest(args[1], 11);
if (firstHash == replacementHash || firstMvid == replacementMvid)
{
    throw new InvalidOperationException("The two G# builds must have different hashes and module IDs.");
}

var backend = new DotNetModBackend().WithPackageFileSystem();
var score = 0;
using (var session = new ModSession(typeof(ScoringGame).Assembly))
{
    session.Reload(backend, first);
    Check("initial award", points: 4, expected: 27);
    Check("second award", points: 4, expected: 28);

    session.Reload(backend, replacement);
    Check("reloaded award", points: 4, expected: 31);
    Check("next reloaded award", points: 5, expected: 36);
}

Check("unloaded award", points: 4, expected: 14);
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}: G# gameplay passed, final score {score}.");

void Check(string stage, int points, int expected)
{
    int actual = ScoringGame.Award(points);
    if (actual != expected)
    {
        throw new InvalidOperationException($"{stage}: expected CLR award {expected}, got {actual}.");
    }
    score += actual;
    Console.WriteLine($"{stage}: award {actual}, score {score}");
}

static (ModPackage Package, string Hash, Guid Mvid) ReadGuest(string directory, int expectedRuntime)
{
    const string guestName = "GSharpAwards.dll";
    const string runtimeName = "Gsharp.Runtime.Values.dll";
    byte[] guest = File.ReadAllBytes(Path.Combine(directory, guestName));
    using var pe = new PEReader(new MemoryStream(guest, writable: false));
    var metadata = pe.GetMetadataReader();
    var runtime = metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
        .Single(reference => metadata.GetString(reference.Name) == "System.Runtime");
    if (runtime.Version.Major != expectedRuntime)
    {
        throw new InvalidOperationException($"Expected a .NET {expectedRuntime} guest in '{directory}', found System.Runtime {runtime.Version}.");
    }

    string hash = Convert.ToHexString(SHA256.HashData(guest));
    Guid mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    Console.WriteLine($".NET {expectedRuntime} G# guest SHA-256 {hash}, MVID {mvid}");
    var package = new ModPackage(guestName, new Dictionary<string, byte[]>
    {
        [guestName] = guest,
        [runtimeName] = File.ReadAllBytes(Path.Combine(directory, runtimeName)),
        ["bonus.txt"] = "3"u8.ToArray()
    });
    return (package, hash, mvid);
}

internal static class ScoringGame
{
    [ModHook("gsharp.award")]
    internal static int Award(int points) => points + 10;
}
