using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DependencyDispatch;

public static class RuleNames
{
    private class Container<T> { private class Live { } }
    private class Names { public class Stage { } public class STAGE { } }
    private class Settings { public volatile int Coins = 7; }
    private sealed class RenamedAssembly : Assembly
    {
        public override Type? GetType(string name, bool throwOnError, bool ignoreCase)
        {
            Console.WriteLine("override " + name + " " + throwOnError + " " + ignoreCase);
            return name == "OldRule" ? typeof(Rules<>) : null;
        }
    }

    public static void Main(string[] args) => typeof(RuleNames).GetMethod(args[0])!.Invoke(null, null);

    private static Assembly? Load(AssemblyName name)
    {
        Console.WriteLine("assembly " + name.Name);
        return name.Name switch
        {
            "Pack" => typeof(Rules<>).Assembly,
            "Game" => typeof(RuleNames).Assembly,
            "Core" => typeof(int).Assembly,
            _ => null
        };
    }

    private static Type? Find(Assembly? assembly, string name, bool ignoreCase)
    {
        string source = assembly == null ? "none" : assembly == typeof(Rules<>).Assembly ? "pack" :
            assembly == typeof(RuleNames).Assembly ? "game" : assembly == typeof(int).Assembly ? "core" : "unknown";
        Console.WriteLine("type " + source + " " + name + " " + ignoreCase);
        return name switch
        {
            "Counter" => typeof(int),
            "Coins" => typeof(long),
            "Policy" => typeof(Rules<>),
            "Shelf" => typeof(Container<>),
            "Names" => typeof(Names),
            "List" => typeof(List<>),
            @"Coin\+Name" => typeof(short),
            _ => assembly?.GetType(name, false, ignoreCase)
        };
    }

    public static void Compose()
    {
        Type rule = Type.GetType("Policy[[Counter, Core]], Pack", Load, Find, true)!;
        Console.WriteLine(rule == typeof(Rules<int>));
        var gameRule = (Rules<int>)Activator.CreateInstance(rule)!;
        Console.WriteLine(((Rules<long>)Activator.CreateInstance(Type.GetType("Policy[Coins], Pack", Load, Find, true)!)!).Score(5));
        Console.WriteLine(gameRule.GetType() == rule);
        Console.WriteLine(Type.GetType("List[Policy[Coins][]][]", Load, Find) == typeof(List<Rules<long>[]>[]));
    }

    public static void NamesAndShapes()
    {
        Console.WriteLine(Type.GetType("Shelf+live[Counter][,]&", Load, Find, true, true) ==
            typeof(Container<>).GetNestedType("Live", BindingFlags.NonPublic)!.MakeGenericType(typeof(int)).MakeArrayType(2).MakeByRefType());
        Console.WriteLine(Type.GetType(@"Coin\+Name[*]*", null, Find, true) == typeof(short).MakeArrayType(1).MakePointerType());
        Console.WriteLine(Type.GetType("Counter[]", null, Find) == typeof(int[]));
        Console.WriteLine(Type.GetType("Names+Stage", null, Find) == typeof(Names.Stage));
        Observe(() => Type.GetType("Names+stage", null, Find, false, true));
    }

    public static void DefaultResolution()
    {
        Console.WriteLine(Type.GetType("RuleNames", Load, null) == typeof(RuleNames));
        Console.WriteLine(Type.GetType("System.Int32", null, null) == typeof(int));
        Console.WriteLine(Type.GetType("DependencyDispatch.Rules`1, Pack", Load, null) == typeof(Rules<>));
        Console.WriteLine(Type.GetType("anything, PrivateRules", null, (a, _, _) => a == typeof(Rules<>).Assembly ? typeof(byte) : null) == typeof(byte));
        Console.WriteLine(Type.GetType("Counter, System.Private.CoreLib", null, Find) == typeof(int));
        Console.WriteLine(Type.GetType("RuleNames", null, (_, _, _) => null) == null);
        Console.WriteLine(Type.GetType("System.Int32, System.Private.CoreLib", _ => null, null) == null);
    }

    public static void Missing()
    {
        Observe(() => Type.GetType("Missing", Load, Find, false));
        Observe(() => Type.GetType("Missing", Load, Find, true));
        Observe(() => Type.GetType("Counter, Unknown", Load, Find, false));
        Observe(() => Type.GetType("Counter, Unknown", Load, Find, true));
        Observe(() => Type.GetType("Shelf+Absent", null, Find, true));
        Observe(() => Type.GetType("Policy[Missing,Counter]", null, Find, false));
        Observe(() => Type.GetType("Bad[", Load, Find, false));
        Observe(() => Type.GetType("Bad[", Load, Find, true));
        Observe(() => Type.GetType("", Load, Find, true));
        Observe(() => Type.GetType(null!, Load, Find, false));
    }

    public static void Reentry()
    {
        Type? Again(Assembly? assembly, string name, bool ignoreCase)
        {
            Console.WriteLine("outer " + name);
            return Type.GetType("Coins", null, Find);
        }
        Console.WriteLine(Type.GetType("Outer, Pack", Load, Again) == typeof(long));
        Observe(() => Type.GetType("Counter, Pack", _ => throw new FormatException(), Find, false));
        Observe(() => Type.GetType("Counter", Load, (_, _, _) => throw new InvalidOperationException(), false));
        Type modified = typeof(Settings).GetField("Coins")!.GetModifiedFieldType();
        Console.WriteLine(ReferenceEquals(modified, Type.GetType("Saved", null, (_, _, _) => modified)));
    }

    public static void InvalidConstruction()
    {
        Observe(() => Type.GetType("Counter[Coins]", null, Find));
        Observe(() => Type.GetType("Policy[Coins,Coins]", null, Find, false));
        Observe(() => Type.GetType("System.Nullable`1[System.String]", false));
        Observe(() => Type.GetType("System.Nullable`1[System.String]", true));
        Observe(() => Type.GetType("System.Collections.Generic.List`1[System.Void]", false));
    }

    public static void ScopedArguments()
    {
        var pack = typeof(Rules<>).Assembly;
        var module = typeof(Rules<>).Module;
        const string unqualified = "DependencyDispatch.Rules`1[System.Int32]";
        const string qualified = "DependencyDispatch.Rules`1[[System.Int32, System.Private.CoreLib]]";
        Observe(() => pack.GetType(unqualified, true));
        Observe(() => pack.GetType(unqualified, false));
        Observe(() => module.GetType(unqualified, true, false));
        Console.WriteLine(pack.GetType(qualified, true) == typeof(Rules<int>));
        Console.WriteLine(module.GetType(qualified, true, false) == typeof(Rules<int>));
        Console.WriteLine(Type.GetType(unqualified + ", PrivateRules", true) == typeof(Rules<int>));
        Observe(() => Type.GetType("RuleNames+Names+stage", null, null, false, true));
        Observe(() => Type.GetType("RuleNames+Names+stage, Resolvers", null, null, false, true));
    }

    public static void CustomAssembly()
    {
        var assembly = new RenamedAssembly();
        Console.WriteLine(Type.GetType("OldRule[System.Int64], OldPack", _ => assembly, null, true, true) == typeof(Rules<long>));
        Console.WriteLine(Type.GetType("Other, OldPack", _ => assembly, (a, _, _) => ReferenceEquals(a, assembly) ? typeof(long) : null) == typeof(long));
        Observe(() => Type.GetType("Unknown, OldPack", _ => assembly, null, false));
    }

    public static void DelegateOrder()
    {
        Func<AssemblyName, Assembly?> load = id =>
        {
            Console.WriteLine(id.Name);
            Console.WriteLine(id.Version);
            return null;
        };
        load += Load;
        Func<Assembly?, string, bool, Type?> find = (_, name, _) =>
        {
            Console.WriteLine("prior " + name);
            return typeof(short);
        };
        find += Find;
        Console.WriteLine(Type.GetType("Counter, Game, Version=1.2.3.4", load, find) == typeof(int));
        Console.WriteLine(Type.GetType("Unknown, Game", load, find) == null);
    }

    public static void FailureNames()
    {
        Report(() => Type.GetType("Missing", null, Find, true));
        Report(() => Type.GetType("Shelf+Missing", null, Find, true));
        Report(() => Type.GetType("Absent+Nested", null, Find, true));
        Report(() => Type.GetType("List[Missing]", null, Find, true));
        Report(() => Type.GetType("Absent, Pack", Load, null, true));
        Report(() => Type.GetType("Absent, NoSuchPackage", Load, Find, true));
        Report(() => Type.GetType("Absent, WindMissingLookupFixture", true));
        Report(() => Type.GetType("Absent, WindMissingLookupFixture, Version=2.0.0.0, Culture=fr", null, Find, true));
        Report(() => Type.GetType("Absent+Nested", true));
        Report(() => Type.GetType("Unknown, OldPack", _ => new RenamedAssembly(), null, true));
        Report(() => typeof(Rules<>).Assembly.GetType("Absent.Inner", true));
        Report(() => Type.GetType("", null, Find, true));
        Console.WriteLine(new TypeLoadException("mod diagnostic").TypeName);
    }

    private static void Report(Func<Type?> query)
    {
        try { Console.WriteLine(query() == null ? "null" : "resolved"); }
        catch (TypeLoadException error) { Console.WriteLine("type=" + error.TypeName); }
        catch (FileNotFoundException error) { Console.WriteLine("file=" + (error.FileName ?? "<null>")); }
    }

    private static void Observe(Func<Type?> query)
    {
        try { Console.WriteLine(query() == null ? "null" : "resolved"); }
        catch (Exception error) { Console.WriteLine(error.GetType().Name); }
    }
}
