using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

internal static class CoreClrReport
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private sealed record Observation(string Id, string Outcome, string? Vm, string? DefaultVm);

    internal static void Finish(string directory, string filter, string[] args, Dictionary<string, byte[]> inputs, WindEngine.Mod.DotNet.DotNetModLimits limits)
    {
        List<Observation> actual = [];
        var suites = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
        var images = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(Path.Combine(directory, "cases.jsonl")))
        {
            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            string suite = row.GetProperty("suite").GetString()!;
            string id = row.GetProperty("type").GetString() + "::" + row.GetProperty("method").GetString();
            string outcome = row.GetProperty("outcome").GetString()!;
            string? vm = row.GetProperty("vm").GetString();
            string? strict = row.GetProperty("defaultVm").GetString();
            actual.Add(new(id, outcome, vm, strict));
            if (!suites.TryGetValue(suite, out var counts))
            {
                suites.Add(suite, counts = new(StringComparer.Ordinal));
            }

            counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
            images[suite] = row.GetProperty("sha256").GetString()!;
        }
        actual.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        var summary = new
        {
            leanClrRevision = "9a8ce810b75da72cc0c0e55c2c21480f9287c64c",
            nkgRevision = "45c5ee75fec8dbeddaf2c617f7fcdecd90aa0329",
            odinRevision = "3fcb31b9f75247404967c829c905dd8784d678db",
            runtime = Environment.Version.ToString(),
            os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            maximumInstructions = limits.MaximumInstructions,
            maximumSeconds = limits.MaximumDuration.TotalSeconds,
            cases = actual.Count,
            totals = actual.GroupBy(x => x.Outcome).OrderBy(x => x.Key).ToDictionary(x => x.Key, x => x.Count()),
            suites,
            guestSha256 = images,
            dependencySha256 = inputs.ToDictionary(x => x.Key, x => Convert.ToHexString(SHA256.HashData(x.Value)))
        };
        File.WriteAllText(Path.Combine(directory, "aggregate.json"), JsonSerializer.Serialize(summary, Json) + "\n");

        int snapshot = Array.IndexOf(args, "--snapshot");
        if (snapshot >= 0)
        {
            if (filter.Length > 0 || actual.Any(c => c.Outcome == "external-fixture"))
            {
                throw new InvalidOperationException("Recording a baseline requires the full corpus and its workload artifacts.");
            }

            File.WriteAllText(args[snapshot + 1], JsonSerializer.Serialize(actual, Json) + "\n");
        }
        int check = Array.IndexOf(args, "--check");
        if (check < 0)
        {
            return;
        }

        var expected = JsonSerializer.Deserialize<Observation[]>(File.ReadAllText(args[check + 1]))!
                    .Where(row => row.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToDictionary(row => row.Id);
        if (args.Contains("--extended-workload-budget"))
        {
            const string prefix = "ManagedNet10.NkgSmoke.Program::";
            foreach (var method in new[] { "RunDiagnosticsWebDebugSmoke", "RunCoreWorkloadSurfaceSmoke", "RunFullWorkloadSurfaceSmoke" })
            {
                if (expected.TryGetValue(prefix + method, out var row))
                {
                    // The two combined workloads assert that their runtime cannot generate code.
                    expected[row.Id] = row with { Vm = null, Outcome = method == "RunDiagnosticsWebDebugSmoke" ? "both-pass" : "reference-diff" };
                }
            }
        }
        var differences = new List<string>();
        foreach (var row in actual)
        {
            if (!expected.Remove(row.Id, out var previous) || row != previous)
            {
                differences.Add($"{row.Id}\n  expected {previous}\n  actual   {row}");
            }
        }
        differences.AddRange(expected.Keys.Select(id => "Missing case " + id));
        if (differences.Count != 0)
        {
            throw new InvalidOperationException(string.Join("\n", differences));
        }

        Console.WriteLine($"Matched {actual.Count} baseline entries.");
    }
}
