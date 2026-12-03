using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using WindEngine.Mod;

if (args is not [var directory])
{
    throw new ArgumentException("Pass the directory where the guest packages and CLR results should be staged.");
}

var destination = Directory.CreateDirectory(directory).FullName;
var fixtures = new[]
{
    Stage("dispatch", "DependencyDispatchGuest.dll", "DependencyDispatchGuest.Awards", Enumerable.Range(0, 19), "PrivateRules.dll"),
    Stage("combinators", "CombinatorGuest.dll", "CombinatorCases", [0, 1, 2, 3, 4, 5, 6, 7, 10, 11, 12, 13, 14, 16]),
    Stage("completion", "Guest.dll", "CompletionCases", Enumerable.Range(0, 11)),
    Stage("read-only", "Guest.dll", "ReadOnlyCases", Enumerable.Range(0, 8))
};
File.WriteAllText(Path.Combine(destination, "clr.json"), JsonSerializer.Serialize(fixtures));
Console.WriteLine($"Staged {fixtures.Sum(fixture => fixture.Results.Count)} CLR results across {fixtures.Length} packages in {destination}.");

Fixture Stage(string name, string entry, string type, IEnumerable<int> modes, params string[] dependencies)
{
    string source = Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    string package = Directory.CreateDirectory(Path.Combine(destination, name)).FullName;
    string[] files = [entry, .. dependencies];
    foreach (string file in files)
    {
        File.Copy(Path.Combine(source, file), Path.Combine(package, file), overwrite: true);
    }

    // The completion and collection guests both have the assembly name Guest.
    var context = new AssemblyLoadContext(name, isCollectible: true);
    try
    {
        context.Resolving += (_, reference) => dependencies.Contains(reference.Name + ".dll", StringComparer.OrdinalIgnoreCase)
            ? context.LoadFromAssemblyPath(Path.Combine(package, reference.Name + ".dll")) : null;
        var assembly = context.LoadFromAssemblyPath(Path.Combine(package, entry));
        var callback = assembly.GetType(type, throwOnError: true)!.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.IsDefined(typeof(ModCallbackAttribute)));
        var hook = callback.GetCustomAttribute<ModCallbackAttribute>()!.Id;
        var results = modes.ToDictionary(mode => mode, mode => callback.Invoke(null, [mode]) switch
        {
            int number => (object)number,
            string text => text,
            _ => throw new InvalidOperationException($"Unsupported replay result for {name} mode {mode}.")
        });
        return new Fixture(name, entry, files, hook, results);
    }
    finally
    {
        context.Unload();
    }
}

internal sealed record Fixture(string Name, string Entry, string[] Files, string Hook, Dictionary<int, object> Results);
