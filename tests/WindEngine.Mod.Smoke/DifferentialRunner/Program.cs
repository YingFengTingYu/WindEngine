using System.Runtime.Loader;
using Hello.Mod;
using VmSemantics;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

if (args.Length != 1)
{
    throw new ArgumentException("Pass the directory containing the staged smoke-test mods.");
}

var rules = new ScoreRules(0);
var libraryContext = new AssemblyLoadContext("game-supplied class library", isCollectible: true);
try
{
    var profile = Path.Combine(args[0], "LibraryProfileGuest");
    using var immutable = File.OpenRead(Path.Combine(args[0], "..", "game-libraries", "System.Collections.Immutable.dll"));
    using var rulesImage = File.OpenRead(Path.Combine(profile, "ImmutableRules.dll"));
    using var entryImage = File.OpenRead(Path.Combine(profile, "LibraryProfileGuest.dll"));
    libraryContext.LoadFromStream(immutable);
    libraryContext.LoadFromStream(rulesImage);
    var entry = libraryContext.LoadFromStream(entryImage).GetType("LibraryProfileGuest.Awards", true)!
        .GetMethod("Award")!.CreateDelegate<Func<int, int>>();
    if (entry(11) != 52)
    {
        throw new InvalidOperationException("Unexpected CLR immutable stack result.");
    }
}
finally { libraryContext.Unload(); }
IndirectIlProbe.Run();
TailIlProbe.Run();
PackageFileSystemProbe.Run(Path.Combine(args[0], "VmSemantics", "VmSemantics.dll"));
DomainIsolationProbe.Run(Path.Combine(args[0], "VmSemantics", "VmSemantics.dll"));
ForwarderProbe.Run(Path.Combine(args[0], "ForwarderGuest"));
Console.WriteLine($"Registered P/Invoke and internal call = {ImportProbe.Run(File.ReadAllBytes(Path.Combine(args[0], "NativeImports", "NativeImports.dll")))}");
var backend = new DotNetModBackend();
using var session = new ModSession(typeof(ScoreRules).Assembly);
var probe = ReadFixture("VmSemantics", "VmSemantics.DifferentialCases", "Evaluate");
ConsoleIsolationProbe.Run(probe.Package);
session.Reload(backend, probe.Package);

foreach (var test in DifferentialPlan.Stateless.Concat([
    DifferentialCase.Success, DifferentialCase.ReadHistory, DifferentialCase.Overflow, DifferentialCase.ReadHistory]))
{
    var clr = Observe(probe.Evaluate, (int)test);
    var vm = Observe(rules.Award, (int)test);
    var expectedException = test == DifferentialCase.Overflow ? typeof(OverflowException) : null;
    if (clr.Exception != expectedException || clr != vm)
    {
        throw new InvalidOperationException($"Mismatch for {test}. CLR {clr}; VM {vm}.");
    }
    Console.WriteLine($"  {test,-12} {clr.Exception?.Name ?? clr.Value.ToString()}");
}

int privateClr = probe.Evaluate((int)DifferentialCase.BoundPrivate);
int privateVm = rules.Award((int)DifferentialCase.BoundPrivate);
if (privateClr <= 0 || privateVm != privateClr)
{
    throw new InvalidOperationException($"Runtime-private framework member visibility: CLR {privateClr}, VM {privateVm}.");
}

Console.WriteLine($"Runtime-private framework members: CLR {privateClr}, VM {privateVm}.");

var collection = ReadFixture("ExplicitGc", "ExplicitGc.Awards", "Award");
int collected = collection.Evaluate(0);
session.Reload(backend.WithExplicitGarbageCollection(), collection.Package);
if (collected != 42 || rules.Award(0) != collected)
{
    throw new InvalidOperationException("Explicit GC differential failed.");
}

Console.WriteLine($"Explicit GC = {collected} (CLR and VM)");
if (rules.Award(61) != 61)
{
    throw new InvalidOperationException("Finalizer probe did not allocate.");
}

GC.Collect();
GC.WaitForPendingFinalizers();
if (rules.Award(62) != 263)
{
    throw new InvalidOperationException("Guest finalizer inherited the caller's gameplay hook.");
}

rules.Award(61);
GC.Collect();
GC.WaitForPendingFinalizers();
session.Reload(backend.WithExplicitGarbageCollection(), collection.Package);
if (rules.Award(62) != 63)
{
    throw new InvalidOperationException("Retired mod finalizers reached the replacement session.");
}

// This fixture is valid on the CLR. In the mod VM the framework call must be denied.
var denied = ReadFixture("Unsupported", "Unsupported.Awards", "Award");
if (denied.Evaluate(1) != Environment.ProcessorCount)
{
    throw new InvalidOperationException("Unexpected CLR result for Environment.ProcessorCount.");
}
try
{
    session.Reload(backend, denied.Package);
    rules.Award(1);
}
catch (Exception error) when (error.ToString().Contains("System.Environment::get_ProcessorCount", StringComparison.Ordinal))
{
    Console.WriteLine("CLR/VM differential checks passed, including restricted framework access.");
    return;
}
throw new InvalidOperationException("Expected the VM to reject Environment.ProcessorCount.");

(ModPackage Package, Func<int, int> Evaluate) ReadFixture(string name, string type, string method)
{
    // Both runtimes consume this byte array. The production player references neither this runner nor the guest DLL.
    string entry = name + ".dll";
    byte[] bytes = File.ReadAllBytes(Path.Combine(args[0], name, entry));
    using var stream = new MemoryStream(bytes, writable: false);
    var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
    var callback = assembly.GetType(type, throwOnError: true)!.GetMethod(method)!.CreateDelegate<Func<int, int>>();
    return (new ModPackage(entry, new Dictionary<string, byte[]> { [entry] = bytes }), callback);
}

static (int Value, Type? Exception) Observe(Func<int, int> evaluate, int input)
{
    try { return (evaluate(input), null); }
    catch (Exception error) when (error.GetBaseException() is OverflowException)
    {
        return (0, typeof(OverflowException));
    }
}
