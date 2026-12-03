using System.Reflection;

namespace QuestPack;

public class Chapter<T>
{
    public class Boss;
    private class Secret;
}
internal class InternalChapter { public class SecretBoss; }
public class Interlude;

public static class Discovery
{
    private static int started;
    public interface IScoreRule;
    public class Coin : IScoreRule
    {
        static Coin() { started++; }
        public static int Award(int value) => value + 4;
    }
    private class Bonus : IScoreRule
    {
        static Bonus() { started++; }
        public static int Award(int value) => value * 3;
    }

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            default: TypeLoadCases.Run(args[0]); break;
            case nameof(PackageOrder): PackageOrder(); break;
            case nameof(FindRules): FindRules(); break;
            case nameof(CoreTypes): CoreTypes(); break;
            case nameof(LinqTypes): LinqTypes(); break;
            case nameof(ForwardedTypes): ForwardedTypes(); break;
            case nameof(ScopeAndIdentity): ScopeAndIdentity(); break;
        }
    }

    public static void PackageOrder()
    {
        var image = typeof(Discovery).Assembly;
        Dump("defined", image.DefinedTypes);
        Dump("public", image.ExportedTypes);
        Dump("get", image.GetTypes());
        Dump("module", image.ManifestModule.GetTypes());
        Dump("get-public", image.GetExportedTypes());
        Type[] first = image.GetTypes(), second = image.GetTypes();
        Console.WriteLine("identity=" + ReferenceEquals(first, second) + "/" + ReferenceEquals(first[2], second[2]));
        Console.WriteLine("interfaces=" + (image.DefinedTypes is IReadOnlyList<TypeInfo>) + "/" +
            (image.DefinedTypes is Type[]) + "/" + (image.ExportedTypes is TypeInfo[]));
        foreach (var type in first) Console.WriteLine(type.MetadataToken + "/" + type.FullName);
        first[0] = typeof(string);
        Console.WriteLine("mutated=" + (image.GetTypes()[0] == typeof(string)));
    }

    public static void FindRules()
    {
        var awards = new List<MethodInfo>();
        foreach (var rule in typeof(Discovery).Assembly.DefinedTypes)
            if (!rule.IsInterface && typeof(IScoreRule).IsAssignableFrom(rule.AsType()))
                awards.Add(rule.GetMethod("Award")!);
        Console.WriteLine("discovered=" + awards.Count + "/" + started);
        int score = 5;
        foreach (var rule in awards) score = (int)rule.Invoke(null, [score])!;
        Console.WriteLine("score=" + score + "/" + started);
    }

    public static void CoreTypes() => CompareFramework(typeof(object));
    public static void LinqTypes() => CompareFramework(typeof(Enumerable));
    public static void ForwardedTypes()
    {
        var facade = Assembly.Load("System.Collections");
        Dump("facade-defined", facade.DefinedTypes);
        Dump("forwarded", facade.GetForwardedTypes());
    }

    public static void ScopeAndIdentity()
    {
        var guest = typeof(Discovery).Assembly;
        var core = typeof(object).Assembly;
        var left = typeof(Enumerable).Assembly.GetType("System.SR", true)!;
        var right = Assembly.Load("System.Collections").GetType("System.SR", true)!;
        Console.WriteLine("same-name=" + (left == right) + "/" + (left.TypeHandle.Equals(right.TypeHandle)) +
            "/" + (left.MakeArrayType() == right.MakeArrayType()) + "/" + left.Assembly.GetName().Name + "/" + right.Assembly.GetName().Name);
        Console.WriteLine("names=" + left.AssemblyQualifiedName + "/" + right.AssemblyQualifiedName);
        Console.WriteLine("name-roundtrip=" + ReferenceEquals(Type.GetType(left.AssemblyQualifiedName!), left) + "/" +
            ReferenceEquals(Type.GetType(right.AssemblyQualifiedName!), right));
        Console.WriteLine("qualified=" + (guest.GetType(typeof(Chapter<string>).FullName!, true) == typeof(Chapter<string>)) +
            "/" + (core.GetType(typeof(Dictionary<int, string>[]).FullName!, true) == typeof(Dictionary<int, string>[])));
        Console.WriteLine("nested=" + (guest.ManifestModule.GetType("questpack.chapter`1+boss", true) == typeof(Chapter<>.Boss)) +
            "/" + (Assembly.Load("System.Collections").GetType("System.Collections.Generic.Dictionary`2+Enumerator") == typeof(Dictionary<,>.Enumerator)));
        Console.WriteLine("scope=" + (core.GetType(typeof(Enumerable).FullName!) == null) +
            "/" + (guest.GetType("System.String") == null) + "/" + (core.GetType(typeof(string).AssemblyQualifiedName!) == null));
        try { guest.GetType("", true); }
        catch (ArgumentException ex) { Console.WriteLine("empty=" + ex.ParamName); }
        try { guest.ManifestModule.GetType(null!); }
        catch (ArgumentNullException ex) { Console.WriteLine("null=" + ex.ParamName); }
        try { Assembly.Load("System.Collections, Version=99.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a"); }
        catch (FileNotFoundException) { Console.WriteLine("future=missing"); }
    }

    private static void CompareFramework(Type anchor)
    {
        var image = anchor.Assembly;
        Console.WriteLine(image.GetName().Name);
        Dump("all", image.DefinedTypes);
        Dump("public", image.ExportedTypes);
        Dump("module", image.ManifestModule.GetTypes());
        Console.WriteLine("anchor=" + ReferenceEquals(anchor, image.GetType(anchor.FullName!, true)));
    }

    private static void Dump(string name, IEnumerable<Type> types)
    {
        long digest = 0;
        int count = 0;
        string? first = null, last = null;
        foreach (var type in types)
        {
            count++;
            first ??= type.FullName;
            last = type.FullName;
            digest = unchecked(digest * 31 + type.MetadataToken);
            Console.WriteLine(type.MetadataToken + " " + type.FullName);
        }
        Console.WriteLine(name + "=" + types.GetType().FullName + "/" + count + "/" + digest + "/" + first + "/" + last);
    }
}
