using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("benchmark.header", "System.Void", [])]
[assembly: ModHookExport("benchmark.original", "System.Void", ["System.String"])]
[assembly: ModHookExport("benchmark.scaled", "System.Void", ["System.String", "System.Int32", "System.Int32"])]
[assembly: ModHookExport("benchmark.main", "System.Void", [])]
[assembly: ModHookExport("builder.scalars", "System.String", [])]
[assembly: ModHookExport("builder.quota", "System.Int32", [])]

var pe = File.ReadAllBytes(args[0]);
var full = args.Contains("--full");
var desktop = new AssemblyLoadContext("original benchmark", isCollectible: true);
var assembly = desktop.LoadFromStream(new MemoryStream(pe));
string prefix = "ManagedNet10.Benchmarks.";
var kernels = assembly.GetType(prefix + "BenchmarkKernels", true)!;
var program = assembly.GetType(prefix + "Program", true)!;
var textMethod = program.GetMethod("RunAllText")!;
var catalog = ParseText((string)textMethod.Invoke(null, [Array.Empty<string>()])!);
var adapter = typeof(BenchmarkEntry).Assembly;
var adapterName = Path.GetFileName(adapter.Location);
var files = new ModPackage(adapterName, new Dictionary<string, byte[]>
{
    [adapterName] = File.ReadAllBytes(adapter.Location),
    ["ManagedNet10.Benchmarks.dll"] = pe
});
var host = typeof(Program).Assembly;
string native = prefix + "BenchHostNative";
DotNetModImport Bind(string member, Type result, params Type[] parameters) =>
    DotNetModImport.InternalCall(assembly.FullName!, native, member, member, result, parameters);
var limits = new DotNetModLimits(150_000_000, TimeSpan.FromSeconds(60));

var output = new BenchmarkOutput();
using var session = new ModSession(host) { GameApi = output.Call };
using var console = new StringWriter(CultureInfo.InvariantCulture);
const string selected = "ParseAndFormatNumbers";
var backend = new DotNetModBackend(limits,
    Bind("GetTimestamp", typeof(long)), Bind("WriteHeader", typeof(void)),
    Bind("WriteBenchmark", typeof(void), typeof(string), typeof(int), typeof(long), typeof(long)))
    .WithCommandLine("ManagedNet10.Benchmarks.dll", selected).WithConsole(console, TextWriter.Null);
session.Reload(backend, files);
Fire("benchmark.header");
if (output.Headers != 1 || output.PendingTicks != 0 || output.Rows.Count != 0)
{
    throw new InvalidDataException("Unexpected header sequence.");
}

var reports = new List<Comparison>();
var failures = new List<string>();
for (int i = 0; i < catalog.Count; i++)
{
    var pair = catalog[i];
    int iterations = pair.Name == "ArrayTraversal" ? 17 : 257;
    var method = kernels.GetMethod(pair.Name, [typeof(int)]) ?? throw new MissingMethodException(pair.Name);
    long expected = (long)method.Invoke(null, [iterations])!;
    Observe("RunOne", new(pair.Name, iterations, expected), () => GuestRow(() => Fire("benchmark.scaled", pair.Name, iterations, i)));
}

foreach (var pair in catalog.Where(c => full || c.Name == selected))
{
    Observe("Run" + pair.Name, pair, () => GuestRow(() => Fire("benchmark.original", pair.Name)));
}

var sample = catalog.Single(c => c.Name == selected);
Observe("Program.Main", sample, () =>
{
    Fire("benchmark.main");
    return ParseText(console.ToString()).Single();
});
if (output.Headers != 1 || output.PendingTicks != 0)
{
    throw new InvalidDataException("Unbalanced host calls.");
}

bool builderChecked = false;
if (failures.Count == 0)
{
    var original = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        if ((string?)Fire("builder.scalars") != BenchmarkEntry.Scalars())
        {
            throw new InvalidDataException("Culture-sensitive scalar append mismatch.");
        }

        session.Reload(backend.WithInvariantGlobalization(), files);
        var invariant = (string?)Fire("builder.scalars");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (invariant != BenchmarkEntry.Scalars() || (int)Fire("builder.quota")! != 1_000_000)
        {
            throw new InvalidDataException("Invariant-profile scalar append or guest text limit mismatch.");
        }

        builderChecked = true;
    }
    finally { CultureInfo.CurrentCulture = original; }
}
File.WriteAllText(args[1], JsonSerializer.Serialize(new
{
    upstream = "9a8ce810b75da72cc0c0e55c2c21480f9287c64c",
    assembly = assembly.FullName,
    sha256 = Convert.ToHexString(SHA256.HashData(pe)),
    desktop = Environment.Version.ToString(),
    backend = args[2],
    full,
    builderChecked,
    headers = output.Headers,
    timestampCalls = output.TimestampCalls,
    results = reports
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{reports.Count - failures.Count}/{reports.Count} checksums matched across {catalog.Count} kernels and the original entry points.");
desktop.Unload();
if (failures.Count != 0)
{
    throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
}

object? Fire(string key, params object?[] values) => ModDispatch.TryInvoke(host.GetName().Name + ":" + key, null, values,
    (_, _) => throw new InvalidOperationException("No guest callback for " + key), out var result)
    ? result : throw new InvalidOperationException("No guest callback for " + key);

Checksum GuestRow(Action action)
{
    int before = output.Rows.Count;
    action();
    if (output.Rows.Count != before + 1)
    {
        throw new InvalidDataException("Expected one row from WriteBenchmark.");
    }

    return output.Rows[^1];
}

void Observe(string entry, Checksum expected, Func<Checksum> run)
{
    Checksum? actual = null;
    string? failure = null;
    try
    {
        actual = run();
        if (actual != expected)
        {
            throw new InvalidDataException($"Expected {expected}, observed {actual}.");
        }
    }
    catch (Exception error)
    {
        var cause = error.GetBaseException();
        failure = cause.GetType().FullName + ": " + cause.Message;
        failures.Add(entry + "/" + expected.Name + ": " + failure);
        output.EndFailedCase();
    }
    reports.Add(new(entry, expected, actual, failure));
}

static List<Checksum> ParseText(string text)
{
    var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    if (lines.Length < 2 || lines[0] != "BENCHMARK|ManagedNet10.Benchmarks|1")
    {
        throw new InvalidDataException("Missing protocol header.");
    }

    var cases = new List<Checksum>();
    var names = new HashSet<string>(StringComparer.Ordinal);
    foreach (var line in lines.Skip(1))
    {
        var fields = line.Split('|');
        if (fields.Length != 5 || fields[0] != "BENCH" || !names.Add(fields[1]) ||
            !decimal.TryParse(fields[4], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var elapsed) || elapsed < 0)
        {
            throw new InvalidDataException("Invalid managed benchmark record: " + line);
        }

        cases.Add(new(fields[1], int.Parse(fields[2], CultureInfo.InvariantCulture), long.Parse(fields[3], CultureInfo.InvariantCulture)));
    }
    return cases;
}

sealed record Checksum(string Name, int Iterations, long Value);
sealed record Comparison(string Entry, Checksum Clr, Checksum? Vm, string? Failure);

sealed class BenchmarkOutput
{
    private const long Step = 3_000_000_001;
    public List<Checksum> Rows { get; } = [];
    public int Headers { get; private set; }
    public int PendingTicks { get; private set; }
    public int TimestampCalls { get; private set; }
    public void EndFailedCase() => PendingTicks = 0;

    public object? Call(object? receiver, string name, object?[] arguments)
    {
        if (receiver != null)
        {
            throw new InvalidDataException("The upstream internal calls are static.");
        }

        switch (name, arguments)
        {
            case ("WriteHeader", []) when Headers == 0 && Rows.Count == 0 && PendingTicks == 0:
                Headers++; return null;
            case ("GetTimestamp", []) when Headers == 1 && PendingTicks < 2:
                PendingTicks++; return (1L << 48) + ++TimestampCalls * Step;
            case ("WriteBenchmark", [string benchmark, int iterations, long checksum, long elapsed]) when PendingTicks == 2 && elapsed == Step:
                Rows.Add(new(benchmark, iterations, checksum)); PendingTicks = 0; return null;
            default: throw new InvalidDataException($"Unexpected benchmark host call or arguments: {name}.");
        }
    }
}
