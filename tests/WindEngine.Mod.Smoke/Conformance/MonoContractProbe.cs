using WindEngine.Mod.DotNet;

internal static class MonoContractProbe
{
    internal static int RunSuite(string suite, string manifest, byte[] tests, byte[] common)
    {
        int expected = suite switch { "CoreTests" => 4, "CorlibTests" => 20, "GcTests" => 11, _ => throw new ArgumentException(suite) };
        var backend = new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15)))
            .WithExplicitGarbageCollection().WithConsoleWindow(100, 40).WithMonoCompatibility();
        var files = new Dictionary<string, byte[]> { [suite + ".dll"] = tests, ["Common.dll"] = common };
        var names = new HashSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();
        using var source = new StringReader(manifest);
        while (source.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length != 3)
            {
                throw new InvalidDataException("Invalid Mono contract case manifest.");
            }

            if (parts[0] != suite)
            {
                continue;
            }

            if (!names.Add(parts[1]))
            {
                throw new InvalidDataException("Duplicate Mono contract: " + parts[1]);
            }

            files["Adapter.dll"] = Convert.FromBase64String(parts[2]);
            try { ConformanceProbe.Run(files, backend); }
            catch (Exception error) { failures.Add(parts[1] + ": " + error.GetBaseException().Message); }
        }
        if (names.Count != expected)
        {
            throw new InvalidDataException($"Expected {expected} distinct {suite} methods, found {names.Count}.");
        }

        if (failures.Count != 0)
        {
            throw new InvalidOperationException($"{suite} {names.Count - failures.Count}/{names.Count} passed.\n" +
                    string.Join("\n", failures));
        }

        return names.Count;
    }

    internal static void RunDirectory(string directory)
    {
        var manifest = File.ReadAllText(Path.Combine(directory, "cases.tsv"));
        var common = File.ReadAllBytes(Path.Combine(directory, "Common.dll"));
        foreach (var suite in new[] { "CoreTests", "CorlibTests", "GcTests" })
        {
            int passed = RunSuite(suite, manifest, File.ReadAllBytes(Path.Combine(directory, suite + ".dll")), common);
            Console.WriteLine($"External Mono {suite}: {passed}/{passed} passed.");
        }
    }
}
