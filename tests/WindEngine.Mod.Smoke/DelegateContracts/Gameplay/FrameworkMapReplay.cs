using WindEngine.Mod.DotNet;

internal static class FrameworkMapReplay
{
    internal static void Verify(byte[] adapter, byte[] guest, IReadOnlyList<string> expected, Action<string> report,
        IReadOnlyDictionary<string, byte[]>? dependencies = null, bool explicitGarbageCollection = false)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var observed = new List<string>();
        try
        {
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Adapter.dll"] = adapter,
                ["FrameworkMap.dll"] = guest
            };
            if (dependencies != null)
                foreach (var pair in dependencies) files.Add(pair.Key, pair.Value);
            var backend = new DotNetModBackend().WithConsole(output, errors);
            if (explicitGarbageCollection)
                backend = backend.WithExplicitGarbageCollection();
            ConformanceProbe.Run(files, backend);
        }
        finally
        {
            using var reader = new StringReader(output.ToString());
            while (reader.ReadLine() is { } line)
            {
                observed.Add(line);
                report(line);
            }
        }

        if (expected.Count == 0 || !observed.SequenceEqual(expected, StringComparer.Ordinal) ||
            errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException("The framework interface map observations differ from the desktop CLR reference." +
                Environment.NewLine + errors);
        }
        report($"PASS framework interface maps matched {expected.Count} lines from the desktop CLR.");
    }
}
