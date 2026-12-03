using System.Security.Cryptography;
using WindEngine.Mod.DotNet;

internal static class ContractReplay
{
    internal static void Verify(string manifest, Action? dispatch = null)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(manifest))!;
        int passed = 0;
        var failures = new List<string>();
        foreach (var line in File.ReadLines(manifest))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            if (line.Split('\t') is not [var name, var guest, var adapter, var mode, var expected, .. var extraFiles] ||
                mode is not ("default" or "gc"))
            {
                throw new InvalidDataException($"Expected a case name, guest, adapter, default or gc, CLR stdout, and optional package-path=fixture-path columns in {manifest}.");
            }

            try
            {
                string guestPath = Path.GetFullPath(guest, directory);
                byte[] assembly = File.ReadAllBytes(guestPath);
                byte[] harness = File.ReadAllBytes(Path.GetFullPath(adapter, directory));
                string reference = File.ReadAllText(Path.GetFullPath(expected, directory)).ReplaceLineEndings("\n");
                using var output = new StringWriter();
                using var errors = new StringWriter();
                var backend = new DotNetModBackend().WithConsole(output, errors);
                if (mode == "gc")
                {
                    backend = backend.WithExplicitGarbageCollection();
                }

                var files = new Dictionary<string, byte[]>
                {
                    [Path.GetFileName(guestPath)] = assembly,
                    ["Adapter.dll"] = harness
                };
                foreach (string file in extraFiles)
                {
                    int separator = file.IndexOf('=');
                    if (separator <= 0 || separator == file.Length - 1)
                    {
                        throw new InvalidDataException($"Expected a package-path=fixture-path column, got '{file}'.");
                    }
                    string path = file[..separator];
                    files.Add(path, File.ReadAllBytes(Path.GetFullPath(file[(separator + 1)..], directory)));
                }
                ConformanceProbe.Run(files, backend, dispatch);

                string observed = output.ToString().ReplaceLineEndings("\n");
                if (observed != reference || errors.GetStringBuilder().Length != 0)
                {
                    throw new InvalidOperationException($"CLR stdout: {reference}\nPlayer stdout: {observed}\nPlayer stderr: {errors}");
                }
                Console.WriteLine($"PASS {name} mode={mode} guest={Digest(assembly)} adapter={Digest(harness)}");
                passed++;
            }
            catch (Exception error)
            {
                failures.Add(name);
                Console.Error.WriteLine($"{name}: {error}");
            }
        }
        if (passed == 0 || failures.Count != 0)
        {
            throw new InvalidOperationException($"Contract replay passed {passed} cases. Failed cases: {string.Join(", ", failures)}.");
        }
        Console.WriteLine($"PASS {passed} staged cases matched desktop CLR stdout.");
    }

    private static string Digest(byte[] image) => Convert.ToHexString(SHA256.HashData(image));
}
