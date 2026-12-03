using System.Globalization;
using System.Text.Json;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("dependency-dispatch", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("task.combinators", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("task.completion", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("collection.readonly", "System.String", ["System.Int32"])]

internal static class Replay
{
    internal static void Verify(string directory, Action<string>? report = null)
    {
        report ??= Console.WriteLine;
        directory = Path.GetFullPath(directory);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "clr.json")));
        var host = typeof(Replay).Assembly;
        var backend = new DotNetModBackend(new DotNetModLimits(1_000_000, TimeSpan.FromSeconds(6)));
        foreach (var fixture in manifest.RootElement.EnumerateArray())
        {
            string name = fixture.GetProperty("Name").GetString()!;
            string modDirectory = Path.Combine(directory, name);
            var files = fixture.GetProperty("Files").EnumerateArray().Select(file => file.GetString()!)
                .ToDictionary(file => file, file => File.ReadAllBytes(Path.Combine(modDirectory, file)));
            string hook = host.GetName().Name + ":" + fixture.GetProperty("Hook").GetString();
            using var session = new ModSession(host);
            session.Reload(backend, new ModPackage(fixture.GetProperty("Entry").GetString()!, files));

            int count = 0;
            foreach (var test in fixture.GetProperty("Results").EnumerateObject())
            {
                int mode = int.Parse(test.Name, CultureInfo.InvariantCulture);
                object expected = test.Value.ValueKind == JsonValueKind.Number ? test.Value.GetInt32() : test.Value.GetString()!;
                if (!ModDispatch.TryInvoke(hook, null, [mode], (_, _) => throw new InvalidOperationException("Missing callback."), out var actual) ||
                    !Equals(actual, expected))
                {
                    throw new InvalidOperationException($"{name} mode {mode}: CLR {expected}, VM {actual}.");
                }

                count++;
            }

            report($"PASS {name}: {count} cases matched the CLR.");
        }
    }
}
