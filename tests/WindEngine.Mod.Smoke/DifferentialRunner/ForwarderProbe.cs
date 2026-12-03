using System.Runtime.Loader;
using Hello.Mod;
using Mono.Cecil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class ForwarderProbe
{
    // Compile against the original contract, then move its types without recompiling the consumer.
    public static void Run(string directory)
    {
        var files = new Dictionary<string, byte[]>();
        const string entry = "ForwarderGuest.dll";
        files[entry] = File.ReadAllBytes(Path.Combine(directory, entry));
        using var original = AssemblyDefinition.ReadAssembly(Path.Combine(directory, "ForwarderContract.dll"));
        var version = original.Name.Version;
        original.Name.Name = "RulesImplementation";
        files["RulesImplementation.dll"] = Bytes(original);
        files["RulesBridge.dll"] = Facade("RulesBridge", "RulesImplementation");
        files["ForwarderContract.dll"] = Facade("ForwarderContract", "RulesBridge");
        var context = new AssemblyLoadContext("forwarder reference", isCollectible: true);
        try
        {
            context.Resolving += (loader, id) => files.TryGetValue(id.Name + ".dll", out var dll)
                ? loader.LoadFromStream(new MemoryStream(dll)) : null;
            var evaluate = context.LoadFromStream(new MemoryStream(files[entry])).GetType("ForwarderGuest.Awards", true)!
                .GetMethod("Award")!.CreateDelegate<Func<int, int>>();
            using var session = new ModSession(typeof(ScoreRules).Assembly);
            var backend = new DotNetModBackend();
            var rules = new ScoreRules(0);
            session.Reload(backend, new ModPackage(entry, files));
            foreach (var input in new[] { 27, 50 })
            {
                int expected = evaluate(input);
                int actual = rules.Award(input);
                if (expected <= input || actual != expected)
                {
                    throw new InvalidOperationException($"Forwarder CLR={expected}, VM={actual}.");
                }
            }
            files["RulesBridge.dll"] = Facade("RulesBridge", "ForwarderContract");
            try { session.Reload(backend, new ModPackage(entry, files)); }
            catch (Exception error) when (error.Message.Contains("Cyclic type forwarder", StringComparison.Ordinal))
            {
                if (rules.Award(10) != evaluate(10))
                {
                    throw new InvalidOperationException("Failed forwarder reload lost state.");
                }

                Console.WriteLine("Two-hop generic and nested type forwarders matched CLR, including static storage.");
                return;
            }
            throw new InvalidOperationException("Expected cyclic type forwarding to fail.");
        }
        finally { context.Unload(); }

        byte[] Facade(string name, string target)
        {
            using var facade = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, version), name + ".dll", ModuleKind.Dll);
            var module = facade.MainModule;
            var reference = new AssemblyNameReference(target, version);
            module.AssemblyReferences.Add(reference);
            foreach (var type in original.MainModule.Types.Where(t => t.IsPublic))
            {
                var outer = new ExportedType(type.Namespace, type.Name, module, reference)
                {
                    Attributes = TypeAttributes.Forwarder
                };
                module.ExportedTypes.Add(outer);
                foreach (var child in type.NestedTypes.Where(t => t.IsNestedPublic))
                {
                    module.ExportedTypes.Add(new ExportedType(child.Namespace, child.Name, module, reference)
                    {
                        Attributes = TypeAttributes.NestedPublic,
                        DeclaringType = outer
                    });
                }
            }
            return Bytes(facade);
        }
    }

    private static byte[] Bytes(AssemblyDefinition assembly)
    {
        using var stream = new MemoryStream();
        assembly.Write(stream);
        return stream.ToArray();
    }
}
