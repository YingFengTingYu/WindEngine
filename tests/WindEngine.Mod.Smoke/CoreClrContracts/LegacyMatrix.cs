using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using WindEngine.Mod.DotNet;

internal static class LegacyMatrix
{
    internal static void Run(string source, string output, Func<MethodDefinition, byte[]> adapter)
    {
        const string suite = "ManagedNet10.LegacyTests";
        string directory = Path.Combine(source, "out", "dotnet", suite, "Release", "net10.0");
        string project = Path.Combine(source, "src", "tests", "managed-net10", suite);
        var images = new[] { suite + ".dll", "ILTests.Native.dll" }
            .ToDictionary(file => file, file => File.ReadAllBytes(Path.Combine(directory, file)));
        var hashes = images.ToDictionary(item => item.Key, item => Convert.ToHexString(SHA256.HashData(item.Value)));

        // Use exactly the source selectors and diagnostic exclusions in upstream legacy-matrix.py.
        string[] selectors = Directory.GetFiles(project, "*.cs").SelectMany(file =>
            System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"public static void (Run\w+)\(\)")
                .Select(match => match.Groups[1].Value))
            .Except(["RunAll", "RunAllPrefixThenRuntimeType", "RunAllPrefixThenRuntimeTypeMethod", "RunGcFinalizerMethodThenRuntimeType"])
            .Order(StringComparer.Ordinal).ToArray();
        using var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(images[suite + ".dll"]));
        var methods = metadata.MainModule.GetType(suite + ".Program").Methods.Where(m => m.IsPublic && m.IsStatic &&
            !m.HasParameters && m.ReturnType.MetadataType == MetadataType.Void).ToDictionary(m => m.Name);
        Directory.CreateDirectory(output);
        using var report = File.CreateText(Path.Combine(output, "wind.jsonl"));
        var backend = new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(10)))
            .WithExplicitGarbageCollection().WithSystemInformation(includeUserAndMachineNames: true)
            .WithConsole(TextWriter.Null, TextWriter.Null).WithConsoleWindow(100, 40).WithPackageFileSystem()
            .WithOptionalPInvokes().WithCommandLine(suite + ".dll");
        int passed = 0;
        foreach (var selector in selectors)
        {
            images["Adapter.dll"] = adapter(methods[selector]);
            string? failure = null;
            string? test = null;
            try { ConformanceProbe.Run(images, backend); passed++; }
            catch (Exception ex)
            {
                var cause = ex.GetBaseException();
                failure = cause.GetType().FullName + ": " + cause.Message;
                for (Exception? link = ex; link != null; link = link.InnerException)
                {
                    if (link.Message.StartsWith("Legacy test failed:", StringComparison.Ordinal))
                    {
                        test = link.Message;
                    }
                }
            }
            report.WriteLine(JsonSerializer.Serialize(new { method = selector, failure, test }));
            report.Flush();
        }
        File.WriteAllText(Path.Combine(output, "wind-summary.json"), JsonSerializer.Serialize(new
        {
            suite,
            groups = selectors.Length,
            passed,
            failed = selectors.Length - passed,
            hashes,
            runtime = Environment.Version.ToString(),
            architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString()
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Wind passed {passed}/{selectors.Length} upstream historical .NET 10 groups.");
    }
}
