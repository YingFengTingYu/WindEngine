using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("collection.readonly", "System.String", ["System.Int32"])]

var cases = new[] { "List view", "Array view", "Read-only interfaces", "Guest list", "Empty views", "Invalid copy destinations", "Derived view", "Collection expression" };
var expected = Enumerable.Range(0, cases.Length).Select(ReadOnlyCases.Run).ToArray();
for (int mode = 0; mode < cases.Length; mode++)
{
    Console.WriteLine($"{cases[mode]} (CLR): {expected[mode]}");
}
if (args is ["--clr-only"])
{
    return 0;
}

var path = typeof(ReadOnlyCases).Assembly.Location;
var name = Path.GetFileName(path);
var package = new ModPackage(name, new Dictionary<string, byte[]> { [name] = File.ReadAllBytes(path) });
using var session = new ModSession(typeof(Program).Assembly);
session.Reload(new DotNetModBackend(new DotNetModLimits(100_000, TimeSpan.FromSeconds(3))), package);
int failures = 0;
for (int mode = 0; mode < cases.Length; mode++)
{
    try
    {
        if (!ModDispatch.TryInvoke("Runner:collection.readonly", null, [mode], (_, _) => null, out var actual) ||
            actual is not string result || result != expected[mode])
        {
            throw new Exception($"CLR {expected[mode]}, VM {actual}");
        }
        Console.WriteLine($"{cases[mode]} matched the CLR.");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"{cases[mode]}: {error}");
    }
}
return failures == 0 ? 0 : 1;
