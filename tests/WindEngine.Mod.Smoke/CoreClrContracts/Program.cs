using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

var root = Path.GetFullPath(args[0]);
int legacy = Array.IndexOf(args, "--legacy-matrix");
if (legacy >= 0)
{
    LegacyMatrix.Run(root, Path.GetFullPath(args[legacy + 1]), method => Adapter(method, false));
    return;
}
int stage = Array.IndexOf(args, "--stage-native");
if (stage >= 0)
{
    var destination = Directory.CreateDirectory(args[stage + 1]).FullName;
    using (var hashes = File.CreateText(Path.Combine(destination, "odin.sha256")))
    {
        foreach (var dll in CoreClrContractProbe.OdinLibraries)
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, "NkgDependencies", dll));
            File.WriteAllBytes(Path.Combine(destination, dll), bytes);
            hashes.WriteLine($"{Convert.ToHexString(SHA256.HashData(bytes))} {dll}");
        }
    }
    using (var manifest = File.CreateText(Path.Combine(destination, "cases.tsv")))
    {
        foreach (var (suite, names) in CoreClrContractProbe.Cases)
        {
            var assemblyName = "ManagedNet10." + suite;
            var dll = assemblyName + ".dll";
            var file = Path.Combine(root, suite, dll);
            File.Copy(file, Path.Combine(destination, dll), true);
            using var metadata = AssemblyDefinition.ReadAssembly(file);
            foreach (var name in names)
            {
                int split = name.LastIndexOf('.');
                var type = metadata.MainModule.GetType(assemblyName + "." + name[..split]);
                var test = type.Methods.Single(m => m.Name == name[(split + 1)..] && m.IsStatic && !m.HasParameters &&
                    !m.HasGenericParameters && m.ReturnType.MetadataType == MetadataType.Void);
                manifest.WriteLine($"{suite}\t{name}\t{Convert.ToBase64String(Adapter(test, false))}");
            }
        }
    }
    if (args.Contains("--verify-managed"))
    {
        CoreClrContractProbe.RunDirectory(destination);
    }

    return;
}
var filterIndex = Array.IndexOf(args, "--filter");
string filter = filterIndex < 0 ? "" : args[filterIndex + 1];
int outputIndex = Array.IndexOf(args, "--output");
var output = Directory.CreateDirectory(outputIndex < 0 ? root : args[outputIndex + 1]).FullName;
int instructionsOption = Array.IndexOf(args, "--instructions"), secondsOption = Array.IndexOf(args, "--seconds");
bool extendedBudget = args.Contains("--extended-workload-budget");
var standardLimits = extendedBudget ? new DotNetModLimits(50_000_000, TimeSpan.FromSeconds(60)) : new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(5));
var limits = new DotNetModLimits(instructionsOption < 0 ? standardLimits.MaximumInstructions : long.Parse(args[instructionsOption + 1], System.Globalization.CultureInfo.InvariantCulture),
    secondsOption < 0 ? standardLimits.MaximumDuration : TimeSpan.FromSeconds(int.Parse(args[secondsOption + 1], System.Globalization.CultureInfo.InvariantCulture)));
if (extendedBudget || instructionsOption >= 0 || secondsOption >= 0)
{
    Console.WriteLine($"Diagnostic VM budget: {limits.MaximumInstructions} instructions, {limits.MaximumDuration.TotalSeconds} seconds.");
}

var backend = new DotNetModBackend(limits)
    .WithExplicitGarbageCollection().WithConsole(TextWriter.Null, TextWriter.Null)
    .WithSystemInformation().WithEnvironmentVariables(new Dictionary<string, string>());
using var report = File.CreateText(Path.Combine(output, "cases.jsonl"));
var counts = new Dictionary<string, int>();
if (args.Contains("--metadata-fixture"))
{
    byte[] bytes = File.ReadAllBytes(typeof(DispatchAndActivationCases).Assembly.Location);
    using var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    foreach (var method in metadata.MainModule.GetType(nameof(DispatchAndActivationCases)).Methods.Where(m => m.IsPublic && m.IsStatic))
    {
        var clr = Observe(() => typeof(DispatchAndActivationCases).GetMethod(method.Name)!.Invoke(null, null));
        var vm = Observe(() => ConformanceProbe.Run(new() { ["InlineGuest.dll"] = bytes, ["Adapter.dll"] = Adapter(method, false) }, backend));
        report.WriteLine(JsonSerializer.Serialize(new { method = method.Name, clr, vm }));
        if (clr != null || vm != null)
        {
            throw new InvalidOperationException($"{method.Name}: {clr} / {vm}");
        }
    }
    return;
}
if (args.Contains("--runtime-fixture"))
{
    byte[] bytes = File.ReadAllBytes(typeof(RuntimeCapabilityCases).Assembly.Location);
    using var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    foreach (var method in metadata.MainModule.GetType(nameof(RuntimeCapabilityCases)).Methods.Where(m => m.IsPublic && m.IsStatic))
    {
        var package = new Dictionary<string, byte[]> { ["InlineGuest.dll"] = bytes, ["Adapter.dll"] = Adapter(method, false) };
        bool consoleCase = method.Name == nameof(RuntimeCapabilityCases.RedirectedControlC);
        if (consoleCase)
        {
            var denied = Observe(() => ConformanceProbe.Run(package, backend));
            if (denied?.Contains("unavailable framework call", StringComparison.Ordinal) != true)
            {
                throw new InvalidOperationException("Virtual console input was accessible without a window grant.");
            }
        }
        var failure = Observe(() => ConformanceProbe.Run(package, consoleCase ? backend.WithConsoleWindow(80, 24) : backend));
        report.WriteLine(JsonSerializer.Serialize(new { method = method.Name, failure }));
        if (failure != null)
        {
            throw new InvalidOperationException(method.Name + ": " + failure);
        }
    }
    return;
}
if (args.Contains("--inline-fixture"))
{
    byte[] bytes = File.ReadAllBytes(typeof(InlineCases).Assembly.Location);
    using var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    foreach (var method in metadata.MainModule.GetType("InlineCases").Methods.Where(m => m.IsPublic))
    {
        string? expected = method.Name switch
        {
            "RejectUnrelatedType" => "declared element type",
            "RejectReferenceStructAsBytes" => "matching transferable value layouts",
            "RejectForeignArrayElementAddress" => "ArrayTypeMismatchException",
            "RejectUntrackedSource" => "bounded inline array",
            "RejectEscapingSpan" => "ArgumentOutOfRangeException",
            "RejectEscapingAdd" => "IndexOutOfRangeException",
            "RejectRawReferenceBytes" => "managed references",
            "RejectReadOnlyWrite" => "read-only",
            "RejectLiteralStringWrite" or "RejectForeignStringWrite" => "read-only",
            "RejectInternedStringWrite" => "published guest string",
            "RejectStringTerminatorWrite" => "terminator",
            "RejectFrameworkInlineBounds" => "IndexOutOfRangeException",
            "RejectFrameworkInlineBytes" or "RejectSpoofedFrameworkInline" => "matching transferable value layouts",
            "RejectOversize" => "element budget",
            _ => null
        };
        if (expected == null)
        {
            typeof(InlineCases).GetMethod(method.Name)!.Invoke(null, null);
        }

        var image = bytes;
        if (method.Name == nameof(InlineCases.RejectSpoofedFrameworkInline))
        {
            using var imitation = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
            var type = imitation.MainModule.GetType("InlineGuestImitation.LocalBuffer`1");
            type.Namespace = "System.Runtime.CompilerServices";
            type.Name = "InlineArray5`1";
            using var modified = new MemoryStream();
            imitation.Write(modified);
            image = modified.ToArray();
        }
        var observation = Observe(() => ConformanceProbe.Run(new()
        {
            ["InlineGuest.dll"] = image,
            ["Adapter.dll"] = Adapter(method, false)
        }, backend));
        report.WriteLine(JsonSerializer.Serialize(new { method = method.Name, expected, observation }));
        if (expected == null ? observation != null : observation?.Contains(expected, StringComparison.Ordinal) != true)
        {
            throw new Exception($"Unexpected result for {method.Name}: {observation ?? "(success)"}");
        }

        Console.WriteLine(method.Name);
    }
    return;
}
string[] nkgFiles = ["NKGGameFramework", "NKGGameFramework.Sampler", "NKGGameFramework.Hosting", "NKGGameFramework.Diagnostics",
    "NKGGameFramework.Adapter.Godot", "NKGGameFramework.GodotPlaneSample", "OdinSerializer", "UniTask"];
string[] missing = nkgFiles.Where(n => !File.Exists(Path.Combine(root, "NkgDependencies", n + ".dll"))).ToArray();
var nkg = nkgFiles.Except(missing).ToDictionary(n => n + ".dll", n => File.ReadAllBytes(Path.Combine(root, "NkgDependencies", n + ".dll")));
string[] suites = ["ApiContracts", "GcContracts", "Smoke", "GlobalizationContracts", "NkgSmoke", "EngineContracts", "LegacySpan"];
string? filteredSuite = filter.Contains("::", StringComparison.Ordinal) ? suites.FirstOrDefault(suite =>
    filter.StartsWith("ManagedNet10." + suite + ".", StringComparison.OrdinalIgnoreCase)) : null;
foreach (var suite in suites)
{
    if (filteredSuite != null && suite != filteredSuite)
    {
        continue;
    }
    string assemblyName = "ManagedNet10." + suite;
    var dll = assemblyName + ".dll";
    if (suite == "LegacySpan" && filter.Length > 0 && !"ManagedNet10.LegacyTests.Program::RunNet10SpanBinaryPrimitives".Contains(filter, StringComparison.OrdinalIgnoreCase))
    {
        continue;
    }

    var bytes = File.ReadAllBytes(Path.Combine(root, suite, dll));
    using var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    string hash = Convert.ToHexString(SHA256.HashData(bytes));
    var tests = metadata.MainModule.Types.SelectMany(t => t.Methods)
        .Where(m => m.IsStatic && !m.HasParameters && m.ReturnType.MetadataType == MetadataType.Void && !m.HasGenericParameters &&
            (m.DeclaringType.Name == "Program" && (m.Name.StartsWith("Test") ||
                suite == "GlobalizationContracts" && m.IsPublic || suite == "NkgSmoke" && m.Name.StartsWith("Run") ||
                suite == "LegacySpan" && m.Name == "RunNet10SpanBinaryPrimitives") ||
             suite == "Smoke" && m.IsPublic && m.Name == "Run" ||
             suite == "EngineContracts" && m.DeclaringType.Name == "Entry" && m.Name == "Initialize"))
        .ToArray();
    foreach (var method in tests)
    {
        if (!(method.DeclaringType.FullName + "::" + method.Name).Contains(filter, StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        bool workload = suite == "NkgSmoke" && method.Name is not ("RunRuntimeFeatureCompatibilitySmoke" or
                    "RunLinqGenericChainSmoke" or "RunValueTaskCompatibilitySmoke" or "RunExceptionCompatibilitySmoke" or
                    "RunReflectionConstructorEnumNullSmoke" or "RunLeanClrBclCompatibilitySmoke");
        string? excluded = workload && missing.Length > 0 ? "Missing pinned NKG workload DLLs: " + string.Join(", ", missing) : null;
        bool lifecycle = suite == "EngineContracts";
        string? clr = null, vm = null, defaultVm = null;
        bool vmOnly = method.Name == "TestVarargsRejected" || args.Contains("--vm-only");
        if (excluded == null)
        {
            // The varargs rejection contract explicitly forges a nonzero native cookie.
            // The mod VM validates its IL. Execution on the desktop CLR is intentionally omitted.
            if (!vmOnly)
            {
                clr = Observe(() =>
            {
                var loader = new AssemblyLoadContext("upstream-oracle", isCollectible: true);
                try
                {
                    if (workload)
                    {
                        loader.Resolving += (context, id) => nkg.TryGetValue(id.Name + ".dll", out var image)
                                                ? context.LoadFromStream(new MemoryStream(image)) : null;
                    }

                    using var contextual = loader.EnterContextualReflection();
                    var type = loader.LoadFromStream(new MemoryStream(bytes)).GetType(method.DeclaringType.FullName, true)!;
                    type.GetMethod(method.Name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
                    if (lifecycle)
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            type.GetMethod("Tick")!.Invoke(null, [0.25f]);
                        }

                        type.GetMethod("Shutdown")!.Invoke(null, null);
                    }
                }
                finally { loader.Unload(); }
            });
            }

            var package = workload ? new Dictionary<string, byte[]>(nkg) : [];
            package.Add(dll, bytes);
            package.Add("Adapter.dll", Adapter(method, lifecycle));
            var configured = backend.WithCommandLine(dll);
            if (workload)
            {
                configured = configured.WithPackageFileSystem();
            }

            if (suite == "GlobalizationContracts" && method.Name == "InvariantProfile")
            {
                configured = configured.WithInvariantGlobalization();
            }

            if (method.Name == "TestUnsupportedNativeEntry")
            {
                defaultVm = Observe(() => ConformanceProbe.Run(package, configured));
                configured = configured.WithOptionalPInvokes();
            }
            if (suite == "NkgSmoke" && method.Name == "RunHostingWebDebugStartSmoke")
            {
                defaultVm = Observe(() => ConformanceProbe.Run(package, configured));
                configured = configured.WithLoopbackTcpListeners(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 5067));
            }
            if (suite == "Smoke" && method.Name is "TestReflection" or "TestStructLayoutAttributeOnly")
            {
                defaultVm = Observe(() => ConformanceProbe.Run(package, configured));
                configured = configured.WithLayoutPseudoAttributes();
            }
            vm = Observe(() => ConformanceProbe.Run(package, configured));
        }
        string outcome = excluded != null ? "external-fixture" : vmOnly ? (vm == null ? "vm-only-pass" : "vm-only-rejected") :
            clr == null && vm == null ? "both-pass" : clr == null ? "vm-gap" : vm == null ? "reference-diff" : "both-fail";
        counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
        report.WriteLine(JsonSerializer.Serialize(new
        {
            suite,
            type = method.DeclaringType.FullName,
            method = method.Name,
            lifecycle,
            outcome,
            clr,
            vm,
            defaultVm,
            excluded,
            sha256 = hash,
            runtime = Environment.Version.ToString()
        }));
    }
    report.Flush();
}
Console.WriteLine(string.Join(", ", counts.Select(x => $"{x.Key}={x.Value}")));
if (counts.Count == 0)
{
    throw new ArgumentException("No matching upstream method: " + filter);
}

report.Dispose();
CoreClrReport.Finish(output, filter, args, nkg, limits);

static string? Observe(Action action)
{
    try { action(); return null; }
    catch (Exception e)
    {
        var cause = e.GetBaseException();
        return $"{cause.GetType().FullName}: {cause.Message}";
    }
}

static byte[] Adapter(MethodDefinition method, bool lifecycle)
{
    using var adapter = AssemblyDefinition.CreateAssembly(new("Adapter", new Version(1, 0)), "Adapter", ModuleKind.Dll);
    var module = adapter.MainModule;
    var host = new TypeDefinition("", "Entry", Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object);
    module.Types.Add(host);
    var run = new MethodDefinition("Run", Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.Public, module.TypeSystem.Void);
    host.Methods.Add(run);
    var attr = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
    attr.ConstructorArguments.Add(new(module.TypeSystem.String, "leanclr.case"));
    run.CustomAttributes.Add(attr);
    var il = run.Body.GetILProcessor();
    il.Emit(OpCodes.Call, module.ImportReference(method));
    if (lifecycle)
    {
        for (int i = 0; i < 2; i++)
        {
            il.Emit(OpCodes.Ldc_R4, 0.25f);
            il.Emit(OpCodes.Call, module.ImportReference(method.DeclaringType.Methods.Single(m => m.Name == "Tick")));
        }
        il.Emit(OpCodes.Call, module.ImportReference(method.DeclaringType.Methods.Single(m => m.Name == "Shutdown")));
    }
    il.Emit(OpCodes.Ret);
    using var output = new MemoryStream();
    adapter.Write(output);
    return output.ToArray();
}
