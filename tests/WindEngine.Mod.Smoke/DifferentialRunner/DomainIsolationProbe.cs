using Hello.Mod;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class DomainIsolationProbe
{
    public static void Run(string guestDll)
    {
        using var guest = AssemblyDefinition.ReadAssembly(guestDll);
        var module = guest.MainModule;
        var sample = module.GetType("VmSemantics.GuestDomainCases").Methods.Single(m => m.Name == "Isolation");
        var entry = module.GetType("VmSemantics.DifferentialCases").Methods.Single(m => m.Name == "Evaluate");
        entry.Body = new MethodBody(entry);
        var il = entry.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, sample);
        il.Emit(OpCodes.Ret);
        var entryBytes = Bytes(guest);
        var records = new List<(string Side, object? Previous)>();
        var backend = new DotNetModBackend();
        var rules = new ScoreRules(0);
        using var first = Slot("First");
        using var second = Slot("Second");
        var firstPackage = Package("First");
        first.Reload(backend, firstPackage);
        rules.Award(4);
        second.Reload(backend, Package("Second"));
        rules.Award(8);
        first.Reload(backend, firstPackage);
        rules.Award(12);
        (string, object?)[] expected = [("First", null), ("Second", null), ("First", 4), ("Second", 8), ("First", null)];
        if (!records.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Mod AppDomain data crossed a session or reload boundary.");
        }

        Console.WriteLine("Mod AppDomain assembly resolution and data slots are isolated across sessions and reload.");

        ModSession Slot(string side) => new(typeof(ScoreRules).Assembly)
        {
            GameApi = (_, id, args) =>
            {
                if (id == "domain.id")
                {
                    return side;
                }

                if (id != "domain.record")
                {
                    throw new InvalidOperationException(id);
                }

                records.Add((side, args[0]));
                return null;
            }
        };

        ModPackage Package(string side) => new("VmSemantics.dll", new Dictionary<string, byte[]>
        {
            ["VmSemantics.dll"] = entryBytes,
            ["DomainPrivate.dll"] = Marker("DomainPrivate", side),
            ["Peer" + side + ".dll"] = Marker("Peer" + side, "Marker")
        });
    }

    private static byte[] Marker(string name, string symbol)
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new(name, new Version(1, 0)), name + ".dll", ModuleKind.Dll);
        var module = assembly.MainModule;
        module.Types.Add(new TypeDefinition("DomainFixtures", symbol, TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object));
        if (name == "DomainPrivate")
        {
            module.Types.Add(new TypeDefinition("System", "Int32", TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object));
            module.Types.Add(new TypeDefinition("System", "Guid", TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object));
        }
        return Bytes(assembly);
    }

    private static byte[] Bytes(AssemblyDefinition assembly)
    {
        using var image = new MemoryStream();
        assembly.Write(image);
        return image.ToArray();
    }
}
