using System;
using System.Reflection;

public static class ModuleNames
{
#if MODULE_NAMES_ORACLE
    public static void Main(string[] args)
    {
        string path = System.IO.Path.GetFullPath(args[0]);
        Observe(Assembly.LoadFile(path), args.Length == 2);
    }
#elif MODULE_NAMES_STREAM
    public static void Main() => Stream();

    public static void Stream()
    {
        using var image = new System.IO.MemoryStream(System.IO.File.ReadAllBytes("PackedRules.image"));
        Observe(System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromStream(image), false);
    }
#else
    public static void Package() => Observe(typeof(ModuleNames).Assembly, false);
    public static void LinkedPackage() => Observe(typeof(ModuleNames).Assembly, true);
#endif

    public static void Observe(Assembly assembly, bool linked)
    {
        var manifest = assembly.ManifestModule;
        Describe(manifest);
        Lookup(assembly, "Rules.dll");
        Lookup(assembly, "PackedRules.dll");
        Lookup(assembly, "Rules.Scope");
        Lookup(assembly, "RULES.SCOPE");
        Lookup(assembly, "<Unknown>");
        if (linked)
        {
            var child = assembly.GetModule("LinkedWidget.netmodule");
            Describe(child);
            Console.WriteLine(ReferenceEquals(child, assembly.GetType("Fixture.LinkedWidget", true).Module));
            Lookup(assembly, "LINKEDWIDGET.NETMODULE");
#if CHECK_ASSEMBLY_ACTIVATION
            var widget = assembly.CreateInstance("fixture.linkedwidget", true, BindingFlags.Public | BindingFlags.Instance,
                null, new object[] { 41 }, null, null);
            Console.WriteLine("factory-module=" + widget.GetType().Module.ScopeName);
            Console.WriteLine("factory-value=" + widget.GetType().GetMethod("Read").Invoke(widget, null));
#endif
        }
    }

    private static void Describe(Module module)
    {
        string path = module.FullyQualifiedName.Replace('\\', '/');
        Console.WriteLine("name=" + module.Name);
        Console.WriteLine("scope=" + module.ScopeName);
        Console.WriteLine("text=" + module.ToString());
        Console.WriteLine("file=" + path.Substring(path.LastIndexOf('/') + 1));
        ModuleTypeDiscovery.Observe(module);
    }

    private static void Lookup(Assembly assembly, string name)
    {
        var found = assembly.GetModule(name);
        Console.WriteLine(name + "=" + (found == null ? "(missing)" : found.ScopeName));
    }
}
