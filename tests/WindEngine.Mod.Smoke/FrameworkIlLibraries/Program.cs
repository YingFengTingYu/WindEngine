using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("linked", "System.Int32", new string[0])]
[assembly: ModHookExport("sorted", "System.Int32", new string[0])]
[assembly: ModHookExport("linked-reflect", "System.Int32", new string[0])]
[assembly: ModHookExport("sorted-reflect", "System.Int32", new string[0])]
[assembly: ModHookExport("linked-activate", "System.Int32", new string[0])]
[assembly: ModHookExport("sorted-activate", "System.Int32", new string[0])]
[assembly: ModHookExport("linked-activate-args", "System.Int32", new string[0])]
[assembly: ModHookExport("sorted-activate-args", "System.Int32", new string[0])]
[assembly: ModHookExport("body", "System.Int32", new string[0])]
[assembly: ModHookExport("array-search", "System.Int32", new string[0])]

if (args is ["--observe", var image])
{
    var fixture = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(File.ReadAllBytes(image)));
    fixture.GetType("PortableReplay", throwOnError: true)!.GetMethod("Observe")!.Invoke(null, null);
    return;
}

const string collections = "System.Collections.dll";
const string coreLib = "System.Private.CoreLib.dll";
const string guestName = "FrameworkIlGuest.dll";
var guest = File.ReadAllBytes(args[0]);
var library = File.ReadAllBytes(Path.Combine(args[1], collections));
var core = File.ReadAllBytes(Path.Combine(args[1], coreLib));
using (var pe = new PEReader(new MemoryStream(library)))
{
    var header = pe.PEHeaders.CorHeader!;
    uint signature = pe.GetSectionData(header.ManagedNativeHeaderDirectory.RelativeVirtualAddress).GetReader().ReadUInt32();
    if (header.Flags.HasFlag(CorFlags.ILOnly) || signature != 0x00525452)
    {
        throw new InvalidOperationException("The fixture requires the original ReadyToRun framework library.");
    }
}
var nativeLibrary = File.ReadAllBytes(typeof(LinkedList<int>).Assembly.Location);
if (!library.AsSpan().SequenceEqual(nativeLibrary))
{
    throw new InvalidOperationException("The desktop CLR and Wind must use the same System.Collections image.");
}
Console.WriteLine($"System.Collections SHA-256 {Convert.ToHexString(SHA256.HashData(library))}");

var desktop = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(guest)).GetType("Guest", throwOnError: true)!;
var package = new ModPackage(guestName, new Dictionary<string, byte[]> { [guestName] = guest });
var libraries = new ModPackage(collections, new Dictionary<string, byte[]> { [collections] = library });
var backend = new DotNetModBackend().WithLibraries(libraries);
foreach (var (key, method) in new[] { ("linked", "Linked"), ("sorted", "Sorted"), ("linked-reflect", "LinkedReflection"),
    ("sorted-reflect", "SortedReflection"), ("linked-activate", "LinkedActivate"), ("sorted-activate", "SortedActivate"),
    ("linked-activate-args", "LinkedActivateArguments"), ("sorted-activate-args", "SortedActivateArguments"),
    ("body", "HasBody"), ("array-search", "ArraySearch") })
{
    int expected = (int)desktop.GetMethod(method)!.Invoke(null, null)!;
    int observed = Invoke(backend, package, key);
    if (observed != expected)
    {
        throw new InvalidOperationException($"{key} returned {observed}, desktop returned {expected}.");
    }
    Console.WriteLine($"{key} matched CLR ({observed})");
}

var suppliedByMod = new ModPackage(guestName, new Dictionary<string, byte[]> { [guestName] = guest, [collections] = library });
Reject<BadImageFormatException>(() => Invoke(new DotNetModBackend(), suppliedByMod, "body"), "Expected an IL-only managed image");
var reservedLibrary = new ModPackage(coreLib, new Dictionary<string, byte[]> { [coreLib] = core });
Reject<InvalidDataException>(() => Invoke(new DotNetModBackend().WithLibraries(reservedLibrary), package, "body"),
    "reserved assembly name 'System.Private.CoreLib'");
if (Invoke(new DotNetModBackend(), package, "body") != 0)
{
    throw new InvalidOperationException("The framework metadata catalog supplied an IL method body.");
}
Console.WriteLine("Mod-supplied ReadyToRun and game-supplied CoreLib rejected. Framework catalog has no method body.");

static int Invoke(DotNetModBackend backend, ModPackage package, string name)
{
    var host = typeof(Program).Assembly;
    using var session = new ModSession(host);
    session.Reload(backend, package);
    if (!ModDispatch.TryInvoke(host.GetName().Name + ":" + name, null, [], (_, _) => throw new InvalidOperationException(),
        out var result))
    {
        throw new InvalidOperationException($"No guest hook for '{name}'.");
    }
    return (int)result!;
}

static void Reject<TException>(Action action, string message) where TException : Exception
{
    try { action(); }
    catch (Exception error) when (error.GetBaseException() is TException failure && failure.Message.Contains(message, StringComparison.Ordinal))
    {
        return;
    }
    throw new InvalidOperationException($"Expected {typeof(TException).Name} containing '{message}'.");
}
