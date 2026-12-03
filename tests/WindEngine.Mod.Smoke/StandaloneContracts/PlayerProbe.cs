#nullable enable
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class StandalonePlayerProbe
{
    internal static readonly string[] Images = ["ReflectionMetadataTests.dll", "StructMarshalTests.dll",
        "AssemblyStreamTests.dll", "StreamFixture.dll"];
    internal static readonly (string Suite, string Method, string Profile)[] Cases =
    [
        ("ReflectionMetadataTests", "ClosedGenericNames", "default"), ("ReflectionMetadataTests", "AttributeMetadata", "default"),
        ("StructMarshalTests", "ScalarConversions", "default"), ("StructMarshalTests", "StringArrays", "gc"),
        ("StructMarshalTests", "FailureCleanup", "extended"),
        ("AssemblyStreamTests", "Symbols", "streams"), ("AssemblyStreamTests", "ShortReads", "streams"),
        ("AssemblyStreamTests", "FileStream", "streams-file")
    ];

    internal static string RunDirectory(string directory)
    {
        var files = Images.ToDictionary(name => name, name => File.ReadAllBytes(Path.Combine(directory, name)));
        return Run(File.ReadAllText(Path.Combine(directory, "cases.tsv")), files);
    }

    internal static string Run(string manifest, Dictionary<string, byte[]> files)
    {
        using var reader = new StringReader(manifest);
        foreach (string image in Images)
        {
            var row = reader.ReadLine()?.Split('\t');
            if (row is not ["image", var name, var hash] || name != image || !files.TryGetValue(name, out var bytes) ||
                !OperatingSystem.IsBrowser() && Convert.ToHexString(SHA256.HashData(bytes)) != hash)
            {
                throw new InvalidDataException($"Invalid image or digest for {image}.");
            }
        }
        var completed = new List<string>();
        foreach (var (suite, method, profile) in Cases)
        {
            var row = reader.ReadLine()?.Split('\t');
            if (row is not ["case", var s, var m, var p, var adapter] || (s, m, p) != (suite, method, profile))
            {
                throw new InvalidDataException($"Invalid standalone contract {suite}.{method}.");
            }

            var backend = profile == "extended"
                            ? new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15))) : new DotNetModBackend();
            if (profile == "gc")
            {
                backend = backend.WithExplicitGarbageCollection();
            }

            if (profile is "streams" or "streams-file")
            {
                backend = backend.WithAssemblyStreams();
            }

            if (profile == "streams-file")
            {
                const string resource = "out/assembly-stream/fixture/StreamFixture.dll";
                backend = backend.WithPackageFileSystem(new ModPackage(resource, new Dictionary<string, byte[]> { [resource] = files["StreamFixture.dll"] }));
            }
            string dll = suite + ".dll";
            try { ConformanceProbe.Run(new() { [dll] = files[dll], ["Adapter.dll"] = Convert.FromBase64String(adapter) }, backend); }
            catch (Exception ex) { throw new InvalidOperationException($"{suite}.{method} [{profile}]: {ex.GetBaseException().Message}", ex); }
            completed.Add($"{suite}.{method} [{profile}] passed.");
        }
        if (reader.ReadLine() != null)
        {
            throw new InvalidDataException("Unexpected extra standalone contract.");
        }

        completed.Add($"External standalone contracts: {Cases.Length}/{Cases.Length} passed.");
        return string.Join("\n", completed);
    }
}
