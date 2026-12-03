using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("task.combinators", "System.Int32", ["System.Int32"])]

var observations = new (int Mode, string Name, int Expected)[]
{
    (0, "completed, empty, span and single-task identity", 63),
    (1, "result order and struct array copies", 63),
    (2, "first completion and detached losers", 63),
    (3, "fault order, duplication and exception identity", 63),
    (4, "cancellation state, token and fault precedence", 63),
    (5, "enumerator disposal and input validation", 63),
    (6, "sliced spans and defensive copies", 63),
    (7, "awaiting and waiting on pending combinations", 63),
    (10, "task sources with asynchronous continuations", 1),
    (11, "captured guest exception traces", 1),
    (12, "collection Count and CopyTo", 1),
    (13, "repeated races against one pending loser", 1),
    (14, "deep chain of pending combinations", 1),
    (16, "deep chain of default task source continuations", 1)
};
foreach (var (mode, observation, expected) in observations)
{
    var actual = CombinatorCases.Run(mode);
    if (actual != expected)
    {
        throw new Exception($"Unexpected CLR observation for {observation}: {actual}.");
    }
}
Console.WriteLine($"{observations.Length} CLR observations passed.");

var path = typeof(CombinatorCases).Assembly.Location;
var name = Path.GetFileName(path);
var package = new ModPackage(name, new Dictionary<string, byte[]> { [name] = File.ReadAllBytes(path) });
using var session = new ModSession(typeof(Program).Assembly);
session.Reload(new DotNetModBackend(new DotNetModLimits(1_000_000, TimeSpan.FromSeconds(6))), package);

foreach (var (mode, observation, expected) in observations)
{
    var actual = Call(mode);
    if (actual != expected)
    {
        throw new Exception($"Guest differed from CLR for {observation}: {actual}.");
    }

    Console.WriteLine($"Matched CLR for {observation}.");
}

Reject(8, "no runnable producer");
Reject(9, "execution budget");
Reject(15, "execution budget");
if (Call(0) != observations[0].Expected)
{
    throw new Exception("A failed task operation corrupted the scheduler.");
}

Console.WriteLine("Guest task combinations respected the scheduler's producer and execution limits.");

int Call(int mode) => ModDispatch.TryInvoke("Combinators:task.combinators", null, [mode], (_, _) => null, out var result)
    ? (int)result! : throw new Exception("No active mod.");

void Reject(int mode, string reason)
{
    try { Call(mode); }
    catch (Exception error) when (error.ToString().Contains(reason, StringComparison.Ordinal)) { return; }
    throw new Exception("Expected mod failure: " + reason);
}
