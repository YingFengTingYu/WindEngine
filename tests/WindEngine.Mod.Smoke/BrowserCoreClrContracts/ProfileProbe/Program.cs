using System.Security.Cryptography;
using System.Text.Json;
using WindEngine.Mod.DotNet;

var root = Path.GetFullPath(args.Single());
var productSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(DotNetModBackend).Assembly.Location)));
using var writer = File.CreateText(Path.Combine(root, "managed-profile-differences.jsonl"));
int checkedRows = 0;
foreach (var line in File.ReadLines(Path.Combine(root, "cases.jsonl")))
{
    using var json = JsonDocument.Parse(line);
    var row = json.RootElement;
    if (row.GetProperty("status").GetString() != "browser-failed")
    {
        continue;
    }

    string name = row.GetProperty("name").GetString()!;
    string suite = row.GetProperty("suite").GetString()!;
    string? profile = row.GetProperty("referenceProfileDifference").GetString();
    var directory = Path.Combine(root, suite);
    using var adapters = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "adapters.json")));
    var package = new Dictionary<string, byte[]>
    {
        ["Adapter.dll"] = adapters.RootElement.GetProperty(name).GetBytesFromBase64(),
        ["CoreTests.dll"] = File.ReadAllBytes(Path.Combine(directory, "CoreTests.dll")),
        ["Common.dll"] = File.ReadAllBytes(Path.Combine(directory, "Common.dll"))
    };
    var baseline = new DotNetModBackend();
    var configured = profile switch
    {
        "Explicit GC" => baseline.WithExplicitGarbageCollection(),
        "Layout pseudo-attribute projection" => baseline.WithLayoutPseudoAttributes(),
        "Optional P/Invoke" => baseline.WithOptionalPInvokes(),
        "Guest entry file in argv[0]" => baseline.WithCommandLine("ManagedNet10." + suite + ".dll"),
        _ => throw new InvalidDataException("No profile comparison for " + name)
    };
    string? baselineError = Observe(baseline), configuredError = Observe(configured);
    writer.WriteLine(JsonSerializer.Serialize(new { name, productSha, profile, baselineError, configuredError }));
    writer.Flush();
    if (baselineError == null || configuredError != null)
    {
        throw new InvalidOperationException($"Profile comparison differs for {name}: {baselineError} / {configuredError}");
    }

    checkedRows++;
    string? Observe(DotNetModBackend backend)
    {
        try { ConformanceProbe.Run(package, backend); return null; }
        catch (Exception exception)
        {
            var e = exception.GetBaseException();
            return $"{e.GetType().FullName}: {e.Message}";
        }
    }
}
Console.WriteLine($"{checkedRows} browser differences compared on the managed host; product SHA-256 {productSha}.");
