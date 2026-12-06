using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using CecilMethod = Mono.Cecil.MethodAttributes;
using CecilType = Mono.Cecil.TypeAttributes;

namespace Conformance
{
    internal static class Program
    {
        private sealed record CaseResult(string Name, string Source, string Category, string Status, string? Clr, string? Vm);

        private static int Main(string[] args)
        {
            if (args[0] == "--oracle")
            {
                return ClrOracle.Run(args[1]);
            }

            bool grantedProfile = args.Contains("--granted-profile");
            bool monoCompatibility = args.Contains("--mono-compatibility");
            bool extendedBudget = grantedProfile || args.Contains("--extended-budget");
            var backend = extendedBudget ? new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(5))) : new DotNetModBackend();
            if (monoCompatibility)
            {
                backend = backend.WithMonoCompatibility();
            }

            bool explicitGc = grantedProfile || args.Contains("--explicit-gc");
            if (explicitGc)
            {
                backend = backend.WithExplicitGarbageCollection();
            }

            bool systemInformation = grantedProfile || args.Contains("--system-information");
            if (systemInformation)
            {
                backend = backend.WithSystemInformation(includeUserAndMachineNames: true);
            }

            if (grantedProfile)
            {
                backend = backend.WithPackageFileSystem().WithConsole(TextWriter.Null, TextWriter.Null).WithConsoleWindow(100, 40);
            }

            var assemblyPath = Path.GetFullPath(args[0]);
            var output = Path.GetFullPath(args[1]);
            var filterIndex = Array.IndexOf(args, "--filter");
            var filter = filterIndex >= 0 ? args[filterIndex + 1] : "";
            var webIndex = Array.IndexOf(args, "--web");
            var webCases = webIndex >= 0 ? File.ReadAllLines(args[webIndex + 2]).ToHashSet(StringComparer.Ordinal) : null;
            var adapters = new Dictionary<string, byte[]>();
            var files = Directory.GetFiles(Path.GetDirectoryName(assemblyPath)!, "*.dll")
                .ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
            var upstreamSha256 = files.ToDictionary(f => f.Key, f => Convert.ToHexString(SHA256.HashData(f.Value)));
            var referenceIndex = Array.IndexOf(args, "--reference");
            string? reference = referenceIndex >= 0 ? Path.GetFullPath(args[referenceIndex + 1]) : null;
            var cachedClr = reference == null ? null : ReadClrReference(reference, upstreamSha256);
            using var upstream = AssemblyDefinition.ReadAssembly(assemblyPath,
                new ReaderParameters { ReadSymbols = true });
            var cases = upstream.MainModule.GetTypes().SelectMany(type => type.Methods)
                .Where(m => HasAttribute(m, "UnitTestAttribute") && m.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && (webCases == null || webCases.Contains(m.DeclaringType.FullName + "::" + m.Name)))
                .OrderBy(m => m.FullName, StringComparer.Ordinal).ToArray();
            if (cases.Length == 0)
            {
                throw new ArgumentException($"No matching [UnitTest] methods for '{filter}'.");
            }

            Directory.CreateDirectory(output);
            using var journal = new StreamWriter(Path.Combine(output, "cases.jsonl")) { AutoFlush = true };
            using var oracle = new ClrOracle(assemblyPath);
            var results = new List<CaseResult>();
            foreach (var method in cases)
            {
                string status;
                string? clr = null, vm = null;
                if (HasAttribute(method, "IgnoreTestAttribute") || HasAttribute(method.DeclaringType, "IgnoreTestAttribute"))
                {
                    status = "upstream-ignore";
                }
                else if (method.HasParameters || method.HasGenericParameters || method.ReturnType.MetadataType != MetadataType.Void)
                {
                    status = "upstream-signature";
                }
                else
                {
                    clr = cachedClr == null ? oracle.Evaluate(method.MetadataToken.ToInt32()) : cachedClr[method.FullName];
                    files["Adapter.dll"] = CreateAdapter(method);
                    vm = EvaluateVm(files, backend);
                    status = clr != null ? "reference-failed" : vm switch
                    {
                        null => "passed",
                        _ when vm.Contains(": unavailable framework call '", StringComparison.Ordinal) => "profile-denied",
                        _ when vm.Contains("ManagedILInterpreter.VmLimitException:", StringComparison.Ordinal) ||
                            vm.Contains("ManagedIL.VmLimitException:", StringComparison.Ordinal) ||
                            vm.Contains("WindEngine.Mod.DotNet.VmLimitException:", StringComparison.Ordinal) => "execution-limit",
                        _ => "vm-failed"
                    };
                    if (webCases != null && status == "passed")
                    {
                        adapters.Add(method.DeclaringType.FullName + "::" + method.Name, files["Adapter.dll"]);
                    }
                }
                var document = method.DebugInformation.SequencePoints.FirstOrDefault()?.Document.Url.Replace('\\', '/') ?? "";
                var relative = document.Split("/src/tests/managed/").Last();
                var category = relative.Contains('/') ? relative[..relative.LastIndexOf('/')] : method.DeclaringType.Namespace;
                var item = new CaseResult(method.FullName, relative, category, status, clr, vm);
                journal.WriteLine(JsonSerializer.Serialize(item));
                results.Add(item);
            }
            var summary = results.GroupBy(r => r.Status).ToDictionary(g => g.Key, g => g.Count());
            var categories = results.GroupBy(r => r.Category).ToDictionary(g => g.Key,
                g => g.GroupBy(r => r.Status).ToDictionary(s => s.Key, s => s.Count()));
            File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(
                new
                {
                    revision = "71e023be66f17e98f649c5316903b861a5f852bd",
                    runtime = Environment.Version.ToString(),
                    host = RuntimeInformation.RuntimeIdentifier,
                    suite = upstream.Name.Name,
                    upstreamSha256,
                    filter,
                    reference,
                    grantedProfile,
                    monoCompatibility,
                    extendedBudget,
                    explicitGc,
                    systemInformation,
                    total = results.Count,
                    summary,
                    categories
                }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"{results.Count} cases. {string.Join(", ", summary.Select(s => $"{s.Key}={s.Value}"))}. {output}");
            if (webCases != null)
            {
                if (!webCases.SetEquals(adapters.Keys))
                {
                    throw new InvalidOperationException("Web fixture failed its desktop reference check: " +
                    string.Join(", ", webCases.Except(adapters.Keys)));
                }

                var stage = args[webIndex + 1];
                Directory.CreateDirectory(stage);
                File.WriteAllText(Path.Combine(stage, "leanclr-cases.json"), JsonSerializer.Serialize(adapters));
                foreach (var name in new[] { "CoreTests.dll", "Common.dll" })
                {
                    File.WriteAllBytes(Path.Combine(stage, name), files[name]);
                }
            }
            return args.Contains("--strict") && summary.Keys.Any(k => k != "passed") ? 1 : 0;
        }

        private static bool HasAttribute(Mono.Cecil.ICustomAttributeProvider member, string name) =>
            member.CustomAttributes.Any(attr => attr.AttributeType.FullName == name);

        private static Dictionary<string, string?> ReadClrReference(string directory, Dictionary<string, string> hashes)
        {
            using var report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "summary.json")));
            var root = report.RootElement;
            var original = root.GetProperty("upstreamSha256").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
            if (root.GetProperty("host").GetString() != RuntimeInformation.RuntimeIdentifier ||
                root.GetProperty("runtime").GetString() != Environment.Version.ToString() ||
                original.Count != hashes.Count || hashes.Any(p => !original.TryGetValue(p.Key, out var value) || value != p.Value))
            {
                throw new InvalidDataException($"CLR reference host, runtime or upstream DLL hashes differ in {directory}.");
            }

            return File.ReadLines(Path.Combine(directory, "cases.jsonl")).Select(line => JsonSerializer.Deserialize<CaseResult>(line)!)
                        .Where(r => r.Status is not ("upstream-ignore" or "upstream-signature")).ToDictionary(r => r.Name, r => r.Clr);
        }

        private static byte[] CreateAdapter(MethodDefinition test)
        {
            // Only the adapter is generated. Both engines consume identical upstream DLLs.
            using var adapter = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Adapter", new Version(1, 0)),
                "Adapter", ModuleKind.Dll);
            var module = adapter.MainModule;
            var type = new TypeDefinition("", "Entry", CecilType.Public | CecilType.Abstract | CecilType.Sealed,
                module.TypeSystem.Object);
            module.Types.Add(type);
            var entry = new MethodDefinition("Run", CecilMethod.Public | CecilMethod.Static, module.TypeSystem.Void);
            type.Methods.Add(entry);
            var marker = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
            marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "leanclr.case"));
            entry.CustomAttributes.Add(marker);
            var il = entry.Body.GetILProcessor();
            if (!test.IsStatic)
            {
                var ctor = test.DeclaringType.Methods.Single(m => m.IsConstructor && !m.IsStatic && !m.HasParameters);
                il.Emit(OpCodes.Newobj, module.ImportReference(ctor));
            }
            il.Emit(OpCodes.Call, module.ImportReference(test));
            il.Emit(OpCodes.Ret);
            using var bytes = new MemoryStream();
            adapter.Write(bytes);
            return bytes.ToArray();
        }

        private static string? EvaluateVm(Dictionary<string, byte[]> files, DotNetModBackend backend)
        {
            try
            {
                ConformanceProbe.Run(files, backend);
                return null;
            }
            catch (Exception ex) { return Diagnostic(ex); }
        }

        internal static string Diagnostic(Exception error)
        {
            if (error is TargetInvocationException { InnerException: { } guest })
            {
                error = guest;
            }

            var causes = new List<string>();
            for (Exception? cause = error; cause != null; cause = cause.InnerException)
            {
                causes.Add($"{cause.GetType().FullName}: {cause.Message}");
            }

            return string.Join(" -> ", causes);
        }
    }

    // An upstream test can exercise native pointer or host-runtime behavior. A failed or stalled
    // oracle process records the reference failure and the next test starts a fresh process.
    internal sealed class ClrOracle(string assemblyPath) : IDisposable
    {
        private Process? worker;

        public string? Evaluate(int token)
        {
            try
            {
                if (worker == null)
                {
                    var start = new ProcessStartInfo("dotnet")
                    {
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    start.ArgumentList.Add(typeof(ClrOracle).Assembly.Location);
                    start.ArgumentList.Add("--oracle");
                    start.ArgumentList.Add(assemblyPath);
                    worker = Process.Start(start) ?? throw new InvalidOperationException("Could not start CLR oracle.");
                }
                worker.StandardInput.WriteLine(token);
                worker.StandardInput.Flush();
                var answer = worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
                if (answer == null)
                {
                    throw new EndOfStreamException($"CLR oracle exited with code {worker.ExitCode}.");
                }

                return JsonSerializer.Deserialize<string>(answer);
            }
            catch (Exception ex)
            {
                Dispose();
                return Program.Diagnostic(ex);
            }
        }

        public void Dispose()
        {
            if (worker == null)
            {
                return;
            }

            if (!worker.HasExited)
            {
                worker.Kill(entireProcessTree: true);
            }

            worker.Dispose();
            worker = null;
        }

        internal static int Run(string assemblyPath)
        {
            var replies = Console.Out;
            Console.SetOut(TextWriter.Null);
            var dependencies = Directory.GetFiles(Path.GetDirectoryName(assemblyPath)!, "*.dll").Except([assemblyPath]).ToArray();
            int count = 0;
            while (int.TryParse(Console.ReadLine(), out var token))
            {
                // Each case has the same initial static state as its freshly loaded guest VM.
                var context = new AssemblyLoadContext("upstream", isCollectible: true);
                string? error = null;
                try
                {
                    using var scope = context.EnterContextualReflection();
                    foreach (var dependency in dependencies)
                    {
                        context.LoadFromAssemblyPath(dependency);
                    }

                    var module = context.LoadFromAssemblyPath(assemblyPath).ManifestModule;
                    var method = (MethodInfo)module.ResolveMethod(token)!;
                    method.Invoke(method.IsStatic ? null : Activator.CreateInstance(method.DeclaringType!, nonPublic: true), null);
                }
                catch (Exception ex) { error = Program.Diagnostic(ex); }
                finally { context.Unload(); }
                replies.WriteLine(JsonSerializer.Serialize(error));
                replies.Flush();
                if (++count % 32 == 0)
                {
                    GC.Collect();
                }
            }
            return 0;
        }
    }
}
