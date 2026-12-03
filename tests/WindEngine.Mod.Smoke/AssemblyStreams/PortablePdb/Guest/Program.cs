using System.Reflection;
using System.Runtime.Loader;

public static class SymbolGuest
{
    public static void Matching() => Read("Fixture.pdb");
    public static void Missing() => Read(null);
    public static void Damaged() => Read("damaged.pdb");
    public static void Mismatched() => Read("Other.pdb");
    public static void DuplicateKeeps() => Read("Fixture.pdb", duplicate: true);
    public static void DuplicateAdds() => Read(null, duplicate: true);

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Matching): Matching(); break;
            case nameof(Missing): Missing(); break;
            case nameof(Damaged): Damaged(); break;
            case nameof(Mismatched): Mismatched(); break;
            case nameof(DuplicateKeeps): DuplicateKeeps(); break;
            case nameof(DuplicateAdds): DuplicateAdds(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    private static void Read(string? symbols, bool duplicate = false)
    {
        static Assembly AssemblyFrom(string? name)
        {
            using var image = File.OpenRead("Fixture.dll");
            if (name == null)
            {
                return AssemblyLoadContext.Default.LoadFromStream(image);
            }

            using var pdb = File.OpenRead(name);
            return AssemblyLoadContext.Default.LoadFromStream(image, pdb);
        }
        var loaded = AssemblyFrom(symbols);
        if (duplicate && !ReferenceEquals(loaded, AssemblyFrom(symbols == null ? "Fixture.pdb" : null)))
        {
            throw new Exception("Assembly identity changed on the second load.");
        }

        Console.WriteLine(loaded.GetType("SymbolCases")!.GetMethod("Observe")!.Invoke(null, null));
    }
}
