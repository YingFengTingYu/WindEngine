using System.Diagnostics;
using System.Text.Json;

// Optional build-time optimization. Preserve both entry URLs so relative worklets, runtime files
// and import.meta.url still resolve under the host's nested Toy directory.
internal static class ModuleBundler
{
    public static void Bundle(string executable, string root, SortedDictionary<string, string> files,
        Dictionary<string, byte[]> replacements)
    {
        var temp = Directory.CreateTempSubdirectory("wind-toy-modules-");
        try
        {
            foreach (string entry in new[] { "runtime/index.mjs", "wind/wind-browser.mjs" })
            {
                var output = Path.Combine(temp.FullName, "module.js");
                var graph = Path.Combine(temp.FullName, "graph.json");
                var args = new ProcessStartInfo(executable)
                {
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    ArgumentList =
                    {
                        entry, "--bundle", "--format=esm", "--target=es2022", "--minify", "--keep-names",
                        "--log-level=warning", "--external:node:*", "--external:*/wind-toy.mjs",
                        "--external:*/wind-runtime-info.mjs", "--external:*/wind-transfer.mjs",
                        "--metafile=" + graph, "--outfile=" + output
                    }
                };
                using var process = Process.Start(args) ?? throw new IOException("Could not start esbuild.");
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidDataException("esbuild could not bundle " + entry);
                using var metadata = JsonDocument.Parse(File.ReadAllBytes(graph));
                int count = 0;
                foreach (var input in metadata.RootElement.GetProperty("inputs").EnumerateObject())
                {
                    string path = input.Name.Replace('\\', '/');
                    string name = Path.ChangeExtension(path, ".js");
                    // Enforce the same explicit publication inventory even with bundling enabled.
                    if (!files.TryGetValue(name, out var original) || Path.GetRelativePath(root, original).Replace('\\', '/') != path)
                        throw new InvalidDataException("Bundled module outside the Toy publication inventory: " + path);
                    if (path != entry) files.Remove(name);
                    count++;
                }
                replacements.Add(Path.ChangeExtension(entry, ".js"), File.ReadAllBytes(output));
                Console.WriteLine($"Bilibili Toy: bundled {count} modules into {entry}.");
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
