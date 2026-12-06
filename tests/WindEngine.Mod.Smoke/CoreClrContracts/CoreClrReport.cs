using System.Globalization;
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

    // Frozen receipts use the original namespace for the same two interpreter diagnostics.
    private static Observation NormalizeVmNames(Observation row)
    {
        static string? Normalize(string? text) => text?
            .Replace("ManagedILInterpreter.VmLimitException:", "ManagedIL.VmLimitException:", StringComparison.Ordinal)
            .Replace("ManagedILInterpreter.VmFaultException:", "ManagedIL.VmFaultException:", StringComparison.Ordinal)
            .Replace("WindEngine.Mod.DotNet.VmLimitException:", "ManagedIL.VmLimitException:", StringComparison.Ordinal)
            .Replace("WindEngine.Mod.DotNet.VmFaultException:", "ManagedIL.VmFaultException:", StringComparison.Ordinal);
        return row with { Vm = Normalize(row.Vm), DefaultVm = Normalize(row.DefaultVm) };
    }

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
        const string workloadPrefix = "ManagedNet10.NkgSmoke.Program::";
        string[] budgetLimitedWorkloads = [workloadPrefix + "RunDiagnosticsWebDebugSmoke",
            workloadPrefix + "RunCoreWorkloadSurfaceSmoke", workloadPrefix + "RunFullWorkloadSurfaceSmoke"];
        if (args.Contains("--extended-workload-budget"))
        {
            foreach (var id in budgetLimitedWorkloads)
            {
                if (expected.TryGetValue(id, out var row))
                {
                    // The two combined workloads assert that their runtime cannot generate code.
                    expected[id] = row with { Vm = null, Outcome = id == budgetLimitedWorkloads[0] ? "both-pass" : "reference-diff" };
                }
            }
        }
        const string budgetError = "ManagedIL.VmLimitException: Managed mod 'Adapter.dll' exceeded its execution budget of ";
        string instructionLimit = $"{budgetError}{limits.MaximumInstructions} instructions.";
        string deadlinePrefix = $"{budgetError}{limits.MaximumDuration} at ";
        var differences = new List<string>();
        foreach (var row in actual)
        {
            var checkedRow = NormalizeVmNames(row);
            const string instructionSuffix = " instructions.";
            if (budgetLimitedWorkloads.Contains(row.Id, StringComparer.Ordinal) && checkedRow.Vm is { } diagnostic &&
                diagnostic.Length > deadlinePrefix.Length + instructionSuffix.Length &&
                diagnostic.StartsWith(deadlinePrefix, StringComparison.Ordinal) && diagnostic.EndsWith(instructionSuffix, StringComparison.Ordinal) &&
                long.TryParse(diagnostic.AsSpan(deadlinePrefix.Length, diagnostic.Length - deadlinePrefix.Length - instructionSuffix.Length),
                    NumberStyles.None, CultureInfo.InvariantCulture, out long instructions) &&
                instructions > 0 && instructions <= limits.MaximumInstructions)
            {
                // Machine speed determines which budget stops these workloads first. Keep the original receipt.
                checkedRow = checkedRow with { Vm = instructionLimit };
            }
            if (!expected.Remove(row.Id, out var previous) || checkedRow != NormalizeVmNames(previous))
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
