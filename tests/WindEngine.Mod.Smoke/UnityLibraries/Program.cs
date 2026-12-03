using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("unity.compute", "System.Int32", new[] { "System.Int32" })]

internal static class Program
{
    private static readonly string[] Workloads = ["Ricochet", "RotatedBounds", "PackAbility"];

    private static void Main(string[] args)
    {
        var player = Path.GetFullPath(args[0]);
        var guest = Path.GetFullPath(args[1]);
        var inputs = args.Skip(4).Select(int.Parse).ToArray();
        if (inputs.Length == 0)
        {
            throw new ArgumentException("Provide at least one reference input.");
        }

        var rows = File.ReadLines(args[2]).Select(line => line.TrimStart('\uFEFF').Split('|')).ToArray();
        string? systemLibrary = null;
        var unity = Path.Combine(player, "Variations/il2cpp/Managed");
        string coreModule = Path.Combine(unity, "UnityEngine.CoreModule.dll");
        bool matchingModule = false;
        bool matchingGuest = false;
        foreach (var row in rows.Where(row => row[0] == "assembly"))
        {
            using var assembly = AssemblyDefinition.ReadAssembly(row[2]);
            if (assembly.MainModule.Mvid != Guid.Parse(row[1]))
            {
                throw new InvalidDataException("Oracle assembly changed.");
            }

            if (assembly.Name.Name == "System")
            {
                systemLibrary = row[2];
            }

            if (assembly.Name.Name == "UnityEngine.CoreModule")
            {
                matchingModule = assembly.MainModule.Mvid == ModuleId(coreModule) && FileHash(row[2]) == FileHash(coreModule);
            }
            if (assembly.Name.Name == "UnityWorkloads")
            {
                matchingGuest = FileHash(row[2]) == FileHash(guest);
            }

            Console.WriteLine($"Mono loaded {assembly.Name.FullName} | {assembly.MainModule.Mvid} | {FileHash(row[2])}");
        }
        if (!matchingGuest || !matchingModule || systemLibrary == null)
        {
            throw new InvalidDataException("Unity Mono did not load the selected guest and libraries.");
        }

        var modulePaths = UnityModules(coreModule);
        string monoLib = Path.Combine(player, "../../MonoBleedingEdge/lib/mono/4.5");
        var monoProfile = modulePaths.Concat([systemLibrary, Path.Combine(monoLib, "Mono.Security.dll")]);
        var backend = Backend(monoProfile);
        using var assemblyMethods = AssemblyDefinition.ReadAssembly(guest);
        var methods = assemblyMethods.MainModule.GetType("UnityWorkloads").Methods.ToDictionary(m => m.Name);
        foreach (string name in Workloads)
        {
            var records = rows.Where(row => row[0] == name).ToArray();
            if (!inputs.SequenceEqual(records.Select(row => int.Parse(row[1]))))
            {
                throw new InvalidDataException($"Incomplete reference for {name}.");
            }

            Check(backend, guest, methods[name], records);
        }
        var aotGuest = Path.GetFullPath(args[3]);
        string specialized = Path.Combine(player, "il2cpp/unityaot/x64/lib/System.Collections.Specialized.dll");
        var aot = Backend(modulePaths.Append(specialized));
        using var aotMethods = AssemblyDefinition.ReadAssembly(aotGuest);
        Console.WriteLine($"IL2CPP class library {ModuleId(specialized)} | {FileHash(specialized)}");
        foreach (var method in aotMethods.MainModule.GetType("UnityWorkloads").Methods.Where(m => Workloads.Contains(m.Name)))
        {
            Check(aot, aotGuest, method, rows.Where(r => r[0] == method.Name).ToArray());
        }

        try
        {
            using var native = Load(backend, guest, methods["ClosestPoint"]);
            Compute(1);
        }
        catch (Exception ex) when (ex.ToString().Contains("ClosestPoint", StringComparison.Ordinal) &&
            ex.ToString().Contains("Unregistered", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("UnityEngine.Bounds.ClosestPoint requires an unregistered native Unity call.");
            return;
        }
        throw new InvalidOperationException("Expected the engine-dependent ClosestPoint call to be rejected.");
    }

    private static Guid ModuleId(string path)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(path);
        return assembly.MainModule.Mvid;
    }

    private static string FileHash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static List<string> UnityModules(string root)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>([root]);
        while (pending.TryDequeue(out var path))
        {
            if (!seen.Add(Path.GetFileName(path)))
            {
                continue;
            }

            files.Add(path);
            using var assembly = AssemblyDefinition.ReadAssembly(path);
            foreach (var reference in assembly.MainModule.AssemblyReferences)
            {
                if (reference.Name.StartsWith("Unity.", StringComparison.Ordinal) ||
                    reference.Name.StartsWith("UnityEngine.", StringComparison.Ordinal))
                {
                    pending.Enqueue(Path.Combine(Path.GetDirectoryName(root)!, reference.Name + ".dll"));
                }
            }
        }
        return files;
    }

    private static DotNetModBackend Backend(IEnumerable<string> files)
    {
        var images = files.ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
        return new DotNetModBackend().WithLibraries(new ModPackage("UnityEngine.CoreModule.dll", images));
    }

    private static void Check(DotNetModBackend backend, string guest, MethodDefinition test, string[][] rows)
    {
        using var session = Load(backend, guest, test);
        foreach (var row in rows)
        {
            int actual = Compute(int.Parse(row[1]));
            if (actual != int.Parse(row[2]))
            {
                throw new InvalidOperationException($"{test.Name}({row[1]}): Unity Mono {row[2]}, mod VM {actual}.");
            }
        }
        Console.WriteLine($"{test.Name}: {rows.Length} matching Unity Mono and mod VM results ({string.Join(", ", rows.Select(r => r[2]))}).");
    }

    private static int Compute(int input) =>
        ModDispatch.TryInvoke("UnityLibraries:unity.compute", null, [input], (_, _) => throw new InvalidOperationException("Missing adapter."), out var value)
            ? (int)value! : throw new InvalidOperationException("Missing hook.");

    private static ModSession Load(DotNetModBackend backend, string guest, MethodDefinition test)
    {
        using var adapter = AssemblyDefinition.CreateAssembly(new("UnityEntry", new Version(1, 0)), "UnityEntry", ModuleKind.Dll);
        var module = adapter.MainModule;
        var owner = new TypeDefinition("", "Entry", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Abstract, module.TypeSystem.Object);
        module.Types.Add(owner);
        var run = new MethodDefinition("Run", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Int32);
        run.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
        owner.Methods.Add(run);
        var attribute = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "unity.compute"));
        run.CustomAttributes.Add(attribute);
        var il = run.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, module.ImportReference(test));
        il.Emit(OpCodes.Ret);
        using var data = new MemoryStream();
        adapter.Write(data);
        var mod = new ModSession(typeof(Program).Assembly);
        try
        {
            mod.Reload(backend, new ModPackage("UnityEntry.dll", new Dictionary<string, byte[]>
            {
                ["UnityEntry.dll"] = data.ToArray(),
                [Path.GetFileName(guest)] = File.ReadAllBytes(guest)
            }));
            return mod;
        }
        catch { mod.Dispose(); throw; }
    }
}
