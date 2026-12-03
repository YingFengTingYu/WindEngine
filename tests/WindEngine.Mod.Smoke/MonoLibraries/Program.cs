using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("mono-library", "System.Int32", new string[0])]

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            throw new ArgumentException("Pass the Mono library directory and compiler-produced guest DLL.");
        }

        var libraries = new Dictionary<string, byte[]>();
        foreach (var name in new[] { "System.dll", "System.Core.dll", "System.Numerics.dll", "System.Xml.dll", "Mono.Security.dll" })
        {
            libraries.Add(name, File.ReadAllBytes(Path.Combine(args[0], name)));
            Console.WriteLine($"{name} {Convert.ToHexString(SHA256.HashData(libraries[name]))}");
        }
        byte[] guest = File.ReadAllBytes(args[1]);
        AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(libraries["Mono.Security.dll"]));
        var clr = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(guest)).GetType("Guest", throwOnError: true)!;
        var monoReference = new AssemblyLoadContext("Mono library implementations", isCollectible: true);
        var originalNumerics = monoReference.LoadFromStream(new MemoryStream(libraries["System.Numerics.dll"]));
        var originalXml = monoReference.LoadFromStream(new MemoryStream(libraries["System.Xml.dll"]));
        var monoGuest = monoReference.LoadFromStream(new MemoryStream(guest)).GetType("Guest", throwOnError: true)!;
        var descriptors = monoGuest.Assembly.GetType("MonoLibraryReference")!;
        var integerType = descriptors.GetMethod("IntegerType")!.CreateDelegate<Func<Type>>()();
        if (integerType.Assembly != originalNumerics)
        {
            throw new InvalidOperationException("The Mono comparison did not load the original numeric implementation.");
        }

        if (descriptors.GetMethod("ReaderType")!.CreateDelegate<Func<Type>>()().Assembly != originalXml)
        {
            throw new InvalidOperationException("The Mono comparison did not load the original XML implementation.");
        }

        var included = new ModPackage("System.dll", libraries);
        var profile = new DotNetModBackend().WithLibraries(included);
        var xmlProfile = new DotNetModBackend(new DotNetModLimits(10_000_000, TimeSpan.FromSeconds(15)))
            .WithLibraries(included).WithSystemInformation().WithPackageFileSystem();
        using var assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(guest));
        var bits = Adapter(assembly.MainModule.GetType("Guest").Methods.Single(m => m.Name == "Bits"), guest);
        var xmlCase = Adapter(assembly.MainModule.GetType("Guest").Methods.Single(m => m.Name == "XmlConfiguration"), guest);
        Reject(() => Invoke(profile, xmlCase), "System.Environment::get_TickCount()");
        Reject(() => Invoke(profile.WithSystemInformation(), xmlCase), "System.IO.Path::GetFullPath");
        var writerCheck = assembly.MainModule.GetType("MonoLibraryReference").Methods.Single(m => m.Name == "WriterRecursion");
        if (Invoke(profile, Adapter(writerCheck, guest)) != 1 || descriptors.GetMethod("WriterRecursion")!.CreateDelegate<Func<int>>()() != 1)
        {
            throw new InvalidOperationException("Writer lock recursion differs from the reference.");
        }

        var onlyDependency = new ModPackage("Mono.Security.dll", new Dictionary<string, byte[]> { ["Mono.Security.dll"] = libraries["Mono.Security.dll"] });
        Reject(() => Invoke(new DotNetModBackend().WithLibraries(onlyDependency), bits), "BitVector32");
        var playerFiles = bits.Paths.ToDictionary(n => n, n => bits.ReadBytes(n).ToArray());
        playerFiles["System.dll"] = libraries["System.dll"];
        Reject(() => Invoke(new DotNetModBackend(), new ModPackage("Adapter.dll", playerFiles)), "reserved assembly name 'System'");
        var core = new ModPackage("mscorlib.dll", new Dictionary<string, byte[]> { ["mscorlib.dll"] = File.ReadAllBytes(Path.Combine(args[0], "mscorlib.dll")) });
        Reject(() => Invoke(new DotNetModBackend().WithLibraries(core), bits), "reserved assembly name 'mscorlib'");
        var withoutNumeric = libraries.Where(p => p.Key != "System.Numerics.dll").ToDictionary(p => p.Key, p => p.Value);
        var otherLibraries = new DotNetModBackend().WithLibraries(new ModPackage("System.dll", withoutNumeric));
        foreach (var name in new[] { "BigIntegerArithmetic", "ComplexArithmetic" })
        {
            var numericCase = assembly.MainModule.GetType("Guest").Methods.Single(m => m.Name == name);
            Reject(() => Invoke(otherLibraries, Adapter(numericCase, guest)), "System.Numerics.");
        }
        int failed = 0;
        var comparisons = new List<object>();
        foreach (var method in assembly.MainModule.GetType("Guest").Methods.Where(m => m.IsPublic))
        {
            int expected = clr.GetMethod(method.Name)!.CreateDelegate<Func<int>>()();
            bool numeric = method.Name.StartsWith("BigInteger", StringComparison.Ordinal) || method.Name.StartsWith("Complex", StringComparison.Ordinal);
            bool tuple = method.Name.StartsWith("Tuple", StringComparison.Ordinal);
            int? original = numeric || method.Name == "XmlConfiguration" ? monoGuest.GetMethod(method.Name)!.CreateDelegate<Func<int>>()() : null;
            if (original != null && original != expected)
            {
                throw new InvalidOperationException($"{method.Name}: Mono reference returned {original}, desktop returned {expected}.");
            }

            var package = Adapter(method, guest);
            if (tuple)
            {
                // The combined fixture references Mono.Security. Ship it as an ordinary dependency
                // so this group can run with the default backend and no host capability grants.
                var tupleFiles = package.Paths.ToDictionary(path => path, path => package.ReadBytes(path).ToArray());
                tupleFiles.Add("Mono.Security.dll", libraries["Mono.Security.dll"]);
                package = new ModPackage(package.EntryPoint, tupleFiles);
            }
            int? actual = null;
            string? error = null;
            try
            {
                actual = Invoke(method.Name == "XmlConfiguration" ? xmlProfile : tuple ? new DotNetModBackend() : profile, package);
                if (actual != expected)
                {
                    throw new InvalidOperationException($"CLR returned {expected}, VM returned {actual}.");
                }

                Console.WriteLine($"{method.Name}: CLR and mod VM returned {actual}.");
            }
            catch (Exception e) { error = e.GetBaseException().Message; Console.WriteLine($"{method.Name}: {error}"); failed++; }
            comparisons.Add(new { method = method.Name, desktop = expected, originalMonoOnClr = original, comparedWithLeanrun = original != null || tuple, vm = actual, error });
        }
        monoReference.Unload();
        var sha = libraries.ToDictionary(p => p.Key, p => Convert.ToHexString(SHA256.HashData(p.Value)));
        sha["Guest.dll"] = Convert.ToHexString(SHA256.HashData(guest));
        sha["mscorlib.dll"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(args[0], "mscorlib.dll"))));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "results.json"),
            JsonSerializer.Serialize(new { revision = "71e023be66f17e98f649c5316903b861a5f852bd", desktop = Environment.Version.ToString(), sha, comparisons },
                new JsonSerializerOptions { WriteIndented = true }));
        return failed == 0 ? 0 : 1;
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (Exception error) when (error.ToString().Contains(reason, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"Expected rejection containing '{reason}'.");
    }

    private static int Invoke(DotNetModBackend backend, ModPackage package)
    {
        var host = typeof(Program).Assembly;
        using var session = new ModSession(host);
        session.Reload(backend, package);
        if (!ModDispatch.TryInvoke(host.GetName().Name + ":mono-library", null, [],
            (_, _) => throw new InvalidOperationException("No Mono test callback."), out var result))
        {
            throw new InvalidOperationException("The guest callback was not registered.");
        }

        return (int)result!;
    }

    private static ModPackage Adapter(MethodDefinition method, byte[] guest)
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new("Adapter", new Version(1, 0)), "Adapter", ModuleKind.Dll);
        var module = assembly.MainModule;
        var entry = new TypeDefinition("", "Entry", TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(entry);
        var run = new MethodDefinition("Run", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Int32);
        entry.Methods.Add(run);
        var marker = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
        marker.ConstructorArguments.Add(new(module.TypeSystem.String, "mono-library"));
        run.CustomAttributes.Add(marker);
        var il = run.Body.GetILProcessor();
        il.Emit(OpCodes.Call, module.ImportReference(method));
        il.Emit(OpCodes.Ret);
        using var stream = new MemoryStream();
        assembly.Write(stream);
        return new ModPackage("Adapter.dll", new Dictionary<string, byte[]> { ["Adapter.dll"] = stream.ToArray(), ["Guest.dll"] = guest });
    }
}
