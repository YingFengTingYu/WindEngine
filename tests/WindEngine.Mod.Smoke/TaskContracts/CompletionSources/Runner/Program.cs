using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("task.completion", "System.Int32", ["System.Int32"])]

var modes = args.Length == 0 ? Enumerable.Range(0, 11) : args.Select(int.Parse);
var cases = modes.Select(mode => (Mode: mode, Expected: CompletionCases.Run(mode))).ToArray();
Console.WriteLine($"CLR observations: {string.Join(", ", cases)}");
var path = typeof(CompletionCases).Assembly.Location;
var name = Path.GetFileName(path);
var package = new ModPackage(name, new Dictionary<string, byte[]> { [name] = File.ReadAllBytes(path) });
using var session = new ModSession(typeof(Program).Assembly);
session.Reload(new DotNetModBackend(new DotNetModLimits(100_000, TimeSpan.FromSeconds(3))), package);
foreach (var (mode, expected) in cases)
{
    if (!ModDispatch.TryInvoke("Runner:task.completion", null, [mode], (_, _) => null, out var actual) ||
        actual is not int result || result != expected)
    {
        throw new Exception($"Completion source case {mode} differed: CLR {expected}, VM {actual}.");
    }
}
Console.WriteLine($"All {cases.Length} completion source cases matched the CLR.");

if (args.Length == 0)
{
    Reject(11, "no runnable producer");
    Reject(12, "execution budget");
    Console.WriteLine("The VM rejected a pending source with no producer and bounded exception enumeration.");
}

void Reject(int mode, string reason)
{
    try
    {
        ModDispatch.TryInvoke("Runner:task.completion", null, [mode], (_, _) => null, out _);
    }
    catch (Exception error) when (error.ToString().Contains(reason, StringComparison.Ordinal))
    {
        return;
    }
    throw new Exception($"Expected case {mode} to fail with {reason}.");
}
