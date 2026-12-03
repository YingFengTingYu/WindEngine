using System.Runtime.InteropServices;
using StructMarshalTests;

public static class Observation
{
    public static void Main(string[] args)
    {
        if (args is ["nulls"])
        {
            RunNullArguments();
        }
        else
        {
            Run();
        }
    }

    public static void Run()
    {
        Describe(typeof(Plain), "A", "B", "C", "P");
        Describe(typeof(Packed), "A", "B", "C");
        Describe(typeof(Union), "I", "F", "L");
        Describe(typeof(Converted), "Tag", "Flag", "Ch", "Tiny", "Variant", "Enum", "Nested");
        Describe(typeof(Text), "Tag", "Inline", "Wide", "Ansi", "Utf8", "Bstr");
        Describe(typeof(Arrays), "Tag", "Numbers", "Flags");
        Describe(typeof(AnsiInline), "Value", "Ch");
        Describe(typeof(NestedText), "Value", "Tail");
        Describe(typeof(Formatted), "Number", "Value");
        Describe(typeof(FormattedChild), "Number", "Value", "Tail");
        Describe(typeof(FailAfterString), "Value", "Values");
        Describe(typeof(Fixed), "Data");
        Describe(typeof(StringArray), "Values");
        Console.WriteLine("generic accessor=" + Marshal.OffsetOf<Packed>("B").ToInt64());
        try { Console.WriteLine("generic closed field=" + Marshal.OffsetOf<Holder<int>>("Value").ToInt64()); }
        catch (ArgumentException) { Console.WriteLine("generic closed field threw ArgumentException"); }
        Console.WriteLine("public constructors called=" + Formatted.Calls);
        Invalid("missing", typeof(Plain), "missing");
        Invalid("static", typeof(Formatted), "Calls");
        Invalid("auto", typeof(Invalid), "Value");
    }

    public static void RunNullArguments()
    {
        Invalid("null name", typeof(Plain), null);
        Invalid("null type", null, "x");
        Invalid("open generic", typeof(Holder<>), "Value");
        Invalid("inherited private", typeof(Child), "hidden");
        Invalid("declared private", typeof(Parent), "hidden");
        Invalid("shadow field", typeof(Child), "Shared");
    }

    private static void Describe(Type type, params string[] fields)
    {
        string line = type.Name + " size=" + Marshal.SizeOf(type);
        foreach (string field in fields)
        {
            line += ", " + field + "=" + Marshal.OffsetOf(type, field).ToInt64();
        }

        Console.WriteLine(line);
    }

    private static void Invalid(string label, Type type, string field)
    {
        try { Console.WriteLine(label + " returned " + Marshal.OffsetOf(type, field).ToInt64()); }
        catch (Exception error) { Console.WriteLine(label + " threw " + error.GetType().Name); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Holder<T> { public byte Tag; public T Value; }

    [StructLayout(LayoutKind.Sequential)]
    private class Parent { private int hidden; public int Shared; }
    [StructLayout(LayoutKind.Sequential)]
    private sealed class Child : Parent { public new long Shared; }
}
