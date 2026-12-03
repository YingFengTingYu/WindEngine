using System;
using System.Reflection;

public static class LinkedExportsProbe
{
    public static void Inspect()
    {
        var assembly = Assembly.Load("LinkedExportsManifest");
        var manifest = assembly.ManifestModule;
        var linked = assembly.GetModule("LINKEDEXPORTS.NETMODULE");
        var unlisted = assembly.GetType("LinkedExports.Unlisted", true);

        Console.WriteLine("modules=" + assembly.GetLoadedModules().Length + "/" + assembly.GetModules().Length);
        Console.WriteLine("scope=" + (manifest.GetType(unlisted.FullName) == null) + "/" +
            ReferenceEquals(linked.GetType(unlisted.FullName, true, false), unlisted) + "/" +
            ReferenceEquals(linked, unlisted.Module) + "/" + ReferenceEquals(assembly, linked.Assembly));
        Console.WriteLine("token=" + ReferenceEquals(linked.ResolveType(unlisted.MetadataToken), unlisted) + "/" +
            (linked.ModuleHandle.Equals(manifest.ModuleHandle)));

        var exported = assembly.GetExportedTypes();
        if (exported.Length != 3 || exported[0].FullName != "LinkedExports.MainType" ||
            exported[1].FullName != "LinkedExports.Listed" || exported[2].FullName != "LinkedExports.Listed+ListedNested")
        {
            throw new InvalidOperationException("Exported types differ from the manifest declarations.");
        }

        Dump("exported", exported);
        Dump("assembly", assembly.GetTypes());
        Dump("module", linked.GetTypes());
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            Console.WriteLine("reference=" + reference.Name);
        }
    }

    private static void Dump(string label, Type[] types)
    {
        foreach (var type in types)
        {
            Console.WriteLine(label + "=" + type.FullName + " @" + type.Module.ScopeName);
        }
    }

    public static void Main()
    {
        Inspect();
    }
}
