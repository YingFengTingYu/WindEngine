#nullable enable
using WindEngine.Mod.DotNet;
using System.Security.Cryptography;

internal static class CoreClrContractProbe
{
    internal static readonly string[] OdinLibraries = ["NKGGameFramework.dll", "OdinSerializer.dll", "UniTask.dll",
        "NKGGameFramework.Sampler.dll", "NKGGameFramework.Hosting.dll", "NKGGameFramework.Diagnostics.dll"];
    private static readonly string[] OdinCases = ["Program.RunOdinSerializerPrimitiveProbe",
        "Program.RunOdinSerializationUtilityWeakPrimitiveProbe", "Program.RunOdinSerializerPrivateFormatJsonFieldSetProbe",
        "Program.RunOdinSerializationUtilityWeakSnapshotProbe"];
    // These methods are compiled unmodified from the pinned coreclr-minimal branch.
    // RuntimeFeature is an interpreter contract. A desktop JIT reports a different value.
    internal static readonly Dictionary<string, string[]> Cases = new(StringComparer.Ordinal)
    {
        ["GcContracts"] = ["Program.TestDeadEphemeronCycle", "Program.TestLiveEphemeronChain", "Program.TestInlineArrayReferences"],
        ["Smoke"] = ["HostBridgeWrapperSmoke.Run", "Program.TestInlineArrayValueAndReferenceLayouts",
            "Program.TestAsyncCompletedAwaitCreateOnly", "Program.TestAsyncCreateOnly", "Program.TestRuntimeTypeHandleViews",
            "Program.TestCustomAttributeDataOnly", "Program.TestStaticInterfaceDispatch", "Program.TestRuntimeHelpers"],
        ["NkgSmoke"] = ["Program.RunRuntimeFeatureCompatibilitySmoke", "Program.RunValueTaskCompatibilitySmoke",
            "Program.RunExceptionCompatibilitySmoke", "Program.RunReflectionConstructorEnumNullSmoke", "Program.RunLinqGenericChainSmoke", .. OdinCases]
    };

    internal static int RunSuite(string suite, string manifest, byte[] assembly, IReadOnlyDictionary<string, byte[]>? libraries = null)
    {
        if (!Cases.TryGetValue(suite, out var selected))
        {
            throw new ArgumentException(suite);
        }

        var pending = new HashSet<string>(selected, StringComparer.Ordinal);
        var failures = new List<string>();
        var dll = $"ManagedNet10.{suite}.dll";
        var backend = new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15))).WithExplicitGarbageCollection();
        using var reader = new StringReader(manifest);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            if (fields.Length != 3 || !Cases.ContainsKey(fields[0]))
            {
                throw new InvalidDataException("Invalid .NET 10 contract manifest.");
            }

            if (fields[0] != suite)
            {
                continue;
            }

            if (!pending.Remove(fields[1]))
            {
                throw new InvalidDataException("Unexpected or duplicate contract: " + fields[1]);
            }

            var files = new Dictionary<string, byte[]> { [dll] = assembly, ["Adapter.dll"] = Convert.FromBase64String(fields[2]) };
            if (suite == "NkgSmoke" && OdinCases.Contains(fields[1]))
            {
                foreach (var library in OdinLibraries)
                {
                    files.Add(library, libraries?[library] ?? throw new InvalidDataException("Missing external workload: " + library));
                }
            }

            try { ConformanceProbe.Run(files, backend); }
            catch (Exception ex) { failures.Add($"{fields[1]}: {ex.GetBaseException().Message}"); }
        }
        if (pending.Count != 0)
        {
            throw new InvalidDataException("Missing .NET 10 contracts: " + string.Join(", ", pending));
        }

        if (failures.Count != 0)
        {
            throw new InvalidOperationException($"{suite} {selected.Length - failures.Count}/{selected.Length} passed.\n" + string.Join("\n", failures));
        }

        return selected.Length;
    }

    internal static void RunDirectory(string directory)
    {
        var manifest = File.ReadAllText(Path.Combine(directory, "cases.tsv"));
        var libraries = new Dictionary<string, byte[]>();
        foreach (var line in File.ReadLines(Path.Combine(directory, "odin.sha256")))
        {
            var fields = line.Split(' ');
            if (fields.Length != 2 || !OdinLibraries.Contains(fields[1]))
            {
                throw new InvalidDataException("Invalid Odin DLL manifest.");
            }

            var bytes = File.ReadAllBytes(Path.Combine(directory, fields[1]));
            if (Convert.ToHexString(SHA256.HashData(bytes)) != fields[0])
            {
                throw new InvalidDataException("Odin workload hash mismatch: " + fields[1]);
            }

            libraries.Add(fields[1], bytes);
        }
        if (libraries.Count != OdinLibraries.Length)
        {
            throw new InvalidDataException("Incomplete external Odin workload.");
        }

        foreach (var suite in Cases.Keys)
        {
            int passed = RunSuite(suite, manifest, File.ReadAllBytes(Path.Combine(directory, $"ManagedNet10.{suite}.dll")), libraries);
            Console.WriteLine($"External .NET 10 {suite}: {passed}/{passed} passed.");
        }
    }
}
