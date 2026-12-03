using Mono.Cecil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("task.cancellation", "System.Int32", ["System.Int32"])]

var observations = new (int Mode, string Name, int Expected)[]
{
    (0, "token defaults, state and identity", 1),
    (1, "LIFO callbacks and reentrant cancellation", 3421),
    (2, "disposing and unregistering callbacks during cancellation", 41),
    (3, "registration on live, inactive and already canceled tokens", 64),
    (4, "callback arguments and registration identity", 321),
    (5, "aggregate callback exceptions in invocation order", 321),
    (6, "Cancel(true) preserves and propagates the first exception", 3),
    (7, "TryReset removes pending registrations", 2),
    (8, "disposed source and previously obtained tokens", 1),
    (9, "linked source for one or two tokens", 21),
    (10, "linked arrays, sliced spans and invalid arguments", 21),
    (11, "disposing a linked source disconnects its parents", 1),
    (12, "completion source cancellation preserves the token", 2),
    (13, "async method cancellation preserves the token", 1),
    (14, "disposing a registration asynchronously", 1),
    (15, "linked callback order and nested aggregates", 4321),
    (16, "cancellation down a linked chain", 250),
    (18, "derived source cancellation and virtual disposal", 1),
    (19, "asynchronous cancellation state, callback order and faults", 21),
    (20, "asynchronous cancellation of a disposed source", 1),
    (21, "semaphore grants, count limits and disposal", 1),
    (22, "semaphore waits preserve cancellation tokens and permits", 1),
    (23, "asynchronous cancellation without callbacks", 1),
    (24, "semaphore argument validation and granted-wait cancellation", 3)
};

foreach (var (mode, name, expected) in observations)
{
    var actual = CancellationCases.Run(mode);
    if (actual != expected)
    {
        throw new Exception($"Unexpected CLR observation for {name}: expected {expected}, got {actual}.");
    }

    Console.WriteLine($"CLR | {name} | {actual}");
}

var path = typeof(CancellationCases).Assembly.Location;
var assemblyName = Path.GetFileName(path);
var bytes = File.ReadAllBytes(path);
var backend = new DotNetModBackend(new DotNetModLimits(500_000, TimeSpan.FromSeconds(3)));
using var session = new ModSession(typeof(Program).Assembly);
session.Reload(backend, Package(bytes));

foreach (var (mode, name, expected) in observations)
{
    var actual = Call(mode);
    if (actual != expected)
    {
        throw new Exception($"Guest differed from CLR for {name}: expected {expected}, got {actual}.");
    }

    Console.WriteLine($"Guest | {name} | {actual}");
}

if (Call(17) != 5_000)
{
    throw new Exception("Cancellation did not propagate through all 5,000 linked sources.");
}

Reject(nameof(CancellationCases.TimedSource), "CancellationTokenSource::.ctor(System.Int32)");
Reject(nameof(CancellationCases.CancelAfter), "CancellationTokenSource::CancelAfter(System.Int32)");
Reject(nameof(CancellationCases.GetWaitHandle), "CancellationToken::get_WaitHandle()");
if (Call(0) != observations[0].Expected)
{
    throw new Exception("An unsupported cancellation operation corrupted the mod session.");
}

Console.WriteLine($"All {observations.Length} cancellation observations matched the CLR.");
Console.WriteLine("The guest canceled a chain of 5,000 linked sources and rejected timer and wait handle APIs.");

int Call(int mode) => ModDispatch.TryInvoke("Cancellation:task.cancellation", null, [mode], (_, _) => null, out var result)
    ? (int)result! : throw new Exception("No active mod.");

ModPackage Package(byte[] content) => new(assemblyName, new Dictionary<string, byte[]> { [assemblyName] = content });

void Reject(string guestMethod, string frameworkMethod)
{
    // Export only the selected probe since validation checks the calls reachable from every export.
    using var guest = ModuleDefinition.ReadModule(new MemoryStream(bytes));
    var methods = guest.GetType(nameof(CancellationCases)).Methods;
    var run = methods.Single(method => method.Name == nameof(CancellationCases.Run));
    var export = run.CustomAttributes.Single(attribute => attribute.AttributeType.Name == nameof(ModCallbackAttribute));
    run.CustomAttributes.Remove(export);
    methods.Single(method => method.Name == guestMethod).CustomAttributes.Add(export);
    using var image = new MemoryStream();
    guest.Write(image);

    try
    {
        session.Reload(backend, Package(image.ToArray()));
    }
    catch (Exception error) when (error.Message.Contains("unavailable framework call", StringComparison.Ordinal) &&
                                  error.Message.Contains(frameworkMethod, StringComparison.Ordinal))
    {
        return;
    }

    throw new Exception($"Guest unexpectedly supported {frameworkMethod}.");
}
