using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("event.test", "System.String", ["System.Int32", "System.Int32"])]
[assembly: ModHookExport("event.signal", "System.Void", ["System.Int32"])]

var assembly = typeof(EventCases).Assembly;
var filename = Path.GetFileName(assembly.Location);
var package = new ModPackage(filename, new Dictionary<string, byte[]> { [filename] = File.ReadAllBytes(assembly.Location) });
string prefix = typeof(Program).Assembly.GetName().Name + ":event.";
using var holdEntered = new ManualResetEventSlim();
using var releaseHold = new ManualResetEventSlim();
using var signalStarted = new ManualResetEventSlim();
var backend = new DotNetModBackend(new DotNetModLimits(25_000, TimeSpan.FromSeconds(3)));
using var session = new ModSession(typeof(Program).Assembly) { GameApi = GameApi };
session.Reload(backend, package);
var stages = new[] { (0, 0), (1, 7), (6, 0), (2, 19), (3, 0), (4, 0), (5, 0), (11, 0), (12, 0), (16, 0), (17, 0) };
var expected = stages.Select(stage => EventCases.Execute(stage.Item1, stage.Item2)).ToArray();
Console.WriteLine("CLR " + string.Join(", ", expected));
for (int i = 0; i < stages.Length; i++)
{
    var (operation, value) = stages[i];
    string actual = Call(operation, value);
    if (actual != expected[i])
    {
        throw new InvalidOperationException($"Operation {operation} returned {actual}. Expected {expected[i]}.");
    }

    if (operation == 1 && Call(7, 0) != "7:False" || operation == 2 && Call(7, 0) != "0:True")
    {
        throw new InvalidOperationException("A saved callback resumed a task without its guest registration.");
    }
}

Reject(13, 0, "failed to register its continuation", "event registration failed");
if (Call(15, 0) != "0")
{
    throw new InvalidOperationException("The invalid registration reached a guest filter or kept a runnable continuation.");
}
Reject(14, 10_000, "Managed mod call depth exceeded");

if (Call(8, 0) != "True:31")
{
    throw new InvalidOperationException("The nested hook did not signal the task during registration.");
}

var pending = Task.Run(() => Call(9, 0));
Task signal;
try
{
    Wait(holdEntered);
    signal = Task.Run(() =>
    {
        signalStarted.Set();
        Signal(37);
    });
    Wait(signalStarted);
    if (signal.Wait(TimeSpan.FromMilliseconds(25)))
    {
        throw new InvalidOperationException("The signal ran concurrently with the active hook.");
    }
}
finally
{
    releaseHold.Set();
}

if (await pending != "False")
{
    throw new InvalidOperationException("The active hook did not see the task in its suspended state.");
}
await signal;
if (Call(10, 0) != "37")
{
    throw new InvalidOperationException("The queued hook failed to signal the suspended task.");
}

Call(0, 0);
session.Reload(backend, package);
Signal(41);
if (Call(10, 0) != "empty")
{
    throw new InvalidOperationException("A suspended continuation crossed reload.");
}

Console.WriteLine("PASS CLR parity, cross-hook events, nested signaling, serialized hooks, faults, call depth and reload.");

void Reject(int operation, int value, params string[] messages)
{
    try { Call(operation, value); }
    catch (Exception error) when (messages.All(message => error.ToString().Contains(message, StringComparison.Ordinal))) { return; }
    throw new InvalidOperationException($"Operation {operation} did not fail as expected.");
}

object? GameApi(object? receiver, string operation, object?[] inputs)
{
    switch (operation)
    {
        case "signal": Signal(31); return null;
        case "hold": holdEntered.Set(); Wait(releaseHold); return null;
        default: throw new InvalidOperationException(operation);
    }
}

static void Wait(ManualResetEventSlim ready)
{
    if (!ready.Wait(TimeSpan.FromSeconds(2)))
    {
        throw new TimeoutException("The test hook did not reach its expected stage.");
    }
}

void Signal(int value)
{
    if (!ModDispatch.TryInvoke(prefix + "signal", null, [value], (_, _) => null, out _))
    {
        throw new InvalidOperationException("No active signal callback.");
    }
}

string Call(int operation, int value) => ModDispatch.TryInvoke(prefix + "test", null, [operation, value], (_, _) => null, out var result)
    && result is string text ? text : throw new InvalidOperationException("No active mod callback.");
