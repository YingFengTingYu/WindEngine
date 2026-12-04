using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("leanclr.case", "System.Void", new string[0])]

if (args.Length is < 2 or > 4) throw new ArgumentException("guest adapter [game-library [timeout-seconds]]");

var files = new Dictionary<string, byte[]>
{
    [Path.GetFileName(args[0])] = File.ReadAllBytes(args[0]),
    ["Adapter.dll"] = File.ReadAllBytes(args[1])
};
var backend = new DotNetModBackend();
if (args.Length >= 3)
{
    const string libraryName = "System.Runtime.Numerics.dll";
    var libraryPath = args[2];
    if (Path.GetFileName(libraryPath) != libraryName)
        throw new InvalidDataException($"Expected game library '{libraryName}'.");
    var image = File.ReadAllBytes(libraryPath);
    using var reader = new PEReader(new MemoryStream(image));
    var nativeHeader = reader.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.RelativeVirtualAddress;
    Console.Error.WriteLine($"game library SHA-256={Convert.ToHexString(SHA256.HashData(image))} readyToRun={nativeHeader != 0}");
    var time = args.Length == 4 ? TimeSpan.FromSeconds(int.Parse(args[3], CultureInfo.InvariantCulture)) :
        DotNetModLimits.Default.MaximumDuration;
    backend = new DotNetModBackend(new DotNetModLimits(DotNetModLimits.Default.MaximumInstructions, time))
        .WithLibraries(new ModPackage(libraryName, new Dictionary<string, byte[]> { [libraryName] = image }));
}
backend = backend.WithConsole(Console.Out, Console.Error);

var host = typeof(Program).Assembly;
using var session = new ModSession(host);
Console.Error.WriteLine($"host CLR numerics loaded before reload: {HasHostNumerics()}");
try
{
    session.Reload(backend, new ModPackage("Adapter.dll", files));
    Console.Error.WriteLine("game package loaded");
    if (!ModDispatch.TryInvoke(host.GetName().Name + ":leanclr.case", null, [],
        (_, _) => throw new InvalidOperationException("No test callback."), out _))
        throw new InvalidOperationException("No active callback.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    if (DotNetModBackend.GetGuestStackTrace(error) is { } guestTrace)
        Console.Error.WriteLine(guestTrace);
    return 1;
}
finally
{
    Console.Error.WriteLine($"host CLR numerics loaded after replay: {HasHostNumerics()}");
}

static bool HasHostNumerics() => AppDomain.CurrentDomain.GetAssemblies().Any(assembly =>
    assembly.GetName().Name == "System.Runtime.Numerics");
