using System.Reflection;
using System.Runtime.InteropServices;

public static class Observation
{
    public static void Main() => Run();

    public static void Run()
    {
        var upstream = Assembly.Load("InvalidLayouts");
        foreach (var name in new[] { "NestedRef", "BadAlignedRef", "BadRefOverlap", "BadNestedOverlap" })
        {
            Inspect(upstream, name);
            Inspect(upstream, name);
        }
        var self = typeof(Observation).Assembly;
        Inspect(self, "DirectAlias");
        Inspect(self, "NestedAlias");
        Inspect(self, "ScalarUnion");
        Inspect(self, "InvalidContainer");
        var value = new DirectAlias { A = new object() };
        Console.WriteLine("reference alias=" + ReferenceEquals(value.A, value.B));
    }

    // Invoked only by the Wind metadata validator. The native desktop loader exhausted memory on this upstream type.
    public static void CheckOffsetInWind()
    {
        var upstream = Assembly.Load("InvalidLayouts");
        Inspect(upstream, "BadOffsetOverflow");
        Inspect(upstream, "BadOffsetOverflow");
    }

    private static void Inspect(Assembly assembly, string name)
    {
        try
        {
            var type = assembly.GetType(name, throwOnError: true);
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Console.WriteLine(name + " fields=" + fields.Length);
        }
        catch (TypeLoadException) { Console.WriteLine(name + " TypeLoadException"); }
    }
}

[StructLayout(LayoutKind.Explicit)]
public struct DirectAlias
{
    [FieldOffset(0)] public object A;
    [FieldOffset(0)] public object B;
}

[StructLayout(LayoutKind.Explicit)]
public struct NestedAlias
{
    [FieldOffset(0)] public NestedRef Embedded;
    [FieldOffset(0)] public object Alias;
    [FieldOffset(8)] public int Number;
}

[StructLayout(LayoutKind.Explicit)]
public struct ScalarUnion
{
    [FieldOffset(0)] public int I;
    [FieldOffset(0)] public float F;
}

public struct InvalidContainer { public BadNestedOverlap Nested; }
