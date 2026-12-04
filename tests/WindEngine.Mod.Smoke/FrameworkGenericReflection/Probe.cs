using System;
using System.Collections.Generic;
#if !LEGACY_MONO
using System.Numerics;
#endif

public static class Probe
{
    public class Item { }
    public struct Score { public int Value; }
    public class Open<T> { }
    public class Value<T> where T : struct { }
    public class Reference<T> where T : class { }
    public class Factory<T> where T : new() { }
    public class Dependent<T, U> where U : T { }

    public static void ClosedTypes()
    {
        var list = typeof(List<>).MakeGenericType(typeof(Item));
        var map = typeof(Dictionary<,>).MakeGenericType(typeof(string), typeof(Score));
        var tuple = typeof(ValueTuple<,>).MakeGenericType(typeof(int), typeof(string));
        var nullable = typeof(Nullable<>).MakeGenericType(typeof(Score));
        Check(ReferenceEquals(list, typeof(List<Item>)) && ReferenceEquals(map, typeof(Dictionary<string, Score>)), "collection identity");
        Check(ReferenceEquals(tuple, typeof(ValueTuple<int, string>)) && tuple.IsValueType, "tuple identity");
        Check(ReferenceEquals(nullable, typeof(Score?)) && Nullable.GetUnderlyingType(nullable) == typeof(Score), "nullable identity");
        Check(map.AssemblyQualifiedName == typeof(Dictionary<string, Score>).AssemblyQualifiedName &&
            map.GetGenericTypeDefinition() == typeof(Dictionary<,>) && map.GetGenericArguments()[1] == typeof(Score), "name and arguments");
        Console.WriteLine("closed types verified");
    }

    public static void OpenTypes()
    {
        var own = typeof(List<>).GetGenericArguments()[0];
        var parameter = typeof(Open<>).GetGenericArguments()[0];
        var partial = typeof(Dictionary<,>).MakeGenericType(typeof(int), parameter);
        var constrained = typeof(Value<>).GetGenericArguments()[0];
        var nullable = typeof(Nullable<>).MakeGenericType(constrained);
        var nested = typeof(Dictionary<,>.Enumerator).MakeGenericType(typeof(string), typeof(int));
        var isOwnDefinition = ReferenceEquals(typeof(List<>).MakeGenericType(own), typeof(List<>));
        Console.WriteLine("own-parameter definition=" + isOwnDefinition);
        Check(isOwnDefinition, "own-parameter definition");
        Check(partial.ContainsGenericParameters && !partial.IsGenericTypeDefinition && partial.FullName == null &&
            partial.GetGenericArguments()[1] == parameter && partial.GetGenericTypeDefinition() == typeof(Dictionary<,>), "open constructed type");
        Check(nullable.ContainsGenericParameters && nullable.GetGenericArguments()[0] == constrained, "constrained open argument");
        Check(nested == typeof(Dictionary<string, int>.Enumerator), "nested definition");
        Check(Reject(typeof(Nullable<>), parameter), "unconstrained open argument");
        Console.WriteLine("open types verified");
    }

    public static void Constraints()
    {
        var rejectsString = Reject(typeof(Nullable<>), typeof(string));
        var rejectsNullable = Reject(typeof(Nullable<>), typeof(int?));
        Console.WriteLine("nullable rejects string and nullable=" + rejectsString + "/" + rejectsNullable);
        Check(rejectsString && rejectsNullable, "nullable value constraint");
        Check(Reject(typeof(List<>), typeof(void)) && Reject(typeof(List<>), typeof(int).MakeByRefType()) &&
            Reject(typeof(List<>), typeof(int).MakePointerType()), "invalid type arguments");
        Check(Reject(typeof(List<>), new Type[0]) && Reject(typeof(List<>), new Type[] { null }) &&
            Reject(typeof(List<>), (Type[])null), "arity and null validation");
        Check(typeof(Factory<>).MakeGenericType(typeof(List<int>)) == typeof(Factory<List<int>>), "framework default constructor constraint");
        Check(Reject(typeof(Factory<>), typeof(string)), "framework missing default constructor");
        Check(Reject(typeof(Reference<>), typeof(int)), "framework value fails class constraint");
        Check(Reject(typeof(Dependent<,>), typeof(int?), typeof(int)), "nullable boxing fails a dependent type constraint");
#if !LEGACY_MONO
        Check(typeof(INumber<>).MakeGenericType(typeof(int)) == typeof(INumber<int>), "framework recursive interface constraint");
        Check(Reject(typeof(INumber<>), typeof(string)), "framework recursive interface rejection");
        Check(Reject(typeof(List<>), typeof(DefaultLike)), "byref-like argument");
        Check(Reject(typeof(List<>), typeof(System.Runtime.CompilerServices.DefaultInterpolatedStringHandler)), "framework byref-like argument");
        var openByRef = typeof(ByRefOpen<>).GetGenericArguments()[0];
        Check(typeof(List<>).MakeGenericType(openByRef).GetGenericArguments()[0] == openByRef, "open byref-like argument");
#endif
        Console.WriteLine("constraints verified");
    }

    public static void Collections()
    {
        var listType = typeof(List<>).MakeGenericType(typeof(int));
        var list = (List<int>)Activator.CreateInstance(listType);
        listType.GetMethod("Add", new[] { typeof(int) }).Invoke(list, new object[] { 23 });
        var ordinaryList = new List<int> { 23 };
        Check(listType.GetProperty("Count").GetValue(list).Equals(ordinaryList.Count) && list[0] == ordinaryList[0], "constructed list");

        var mapType = typeof(Dictionary<,>).MakeGenericType(typeof(string), typeof(int));
        var map = (Dictionary<string, int>)mapType.GetConstructor(new[] { typeof(int) }).Invoke(new object[] { 5 });
        mapType.GetMethod("Add", new[] { typeof(string), typeof(int) }).Invoke(map, new object[] { "score", 31 });
        var ordinaryMap = new Dictionary<string, int>(5) { { "score", 31 } };
        Check(mapType.GetProperty("Count").GetValue(map).Equals(ordinaryMap.Count) && map["score"] == ordinaryMap["score"], "constructed map");
        Check(Activator.CreateInstance(mapType) is Dictionary<string, int>, "activated map");
        Console.WriteLine("collection calls verified");
    }

    public static void Structs()
    {
        var tupleType = typeof(ValueTuple<,>).MakeGenericType(typeof(int), typeof(string));
        var tuple = tupleType.GetConstructor(new[] { typeof(int), typeof(string) }).Invoke(new object[] { 7, "coins" });
        var ordinaryTuple = new ValueTuple<int, string>(7, "coins");
        Check(tupleType.GetField("Item1").GetValue(tuple).Equals(ordinaryTuple.Item1) &&
            (string)tupleType.GetField("Item2").GetValue(tuple) == ordinaryTuple.Item2, "constructed tuple");
        Check((string)tupleType.GetMethod("ToString", new Type[0]).Invoke(tuple, null) == ordinaryTuple.ToString(), "tuple invocation");
        Check(((ValueTuple<int, string>)Activator.CreateInstance(tupleType)).Item1 == default(ValueTuple<int, string>).Item1, "activated tuple");

        var nullable = typeof(Nullable<>).MakeGenericType(typeof(int));
        var value = nullable.GetConstructor(new[] { typeof(int) }).Invoke(new object[] { 13 });
        Check(value.Equals((object)new Nullable<int>(13)) && Activator.CreateInstance(nullable) == null, "constructed and activated nullable");
        Check((int)nullable.GetMethod("GetValueOrDefault", new Type[0]).Invoke(value, null) == new Nullable<int>(13).GetValueOrDefault(),
            "nullable invocation");
        Console.WriteLine("struct calls verified");
    }

    private static bool Reject(Type definition, params Type[] arguments)
    {
        try
        {
            definition.MakeGenericType(arguments);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

#if !LEGACY_MONO
    public ref struct DefaultLike { public int Value; }
    public class ByRefOpen<T> where T : allows ref struct { }
#endif

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(ClosedTypes): ClosedTypes(); break;
            case nameof(OpenTypes): OpenTypes(); break;
            case nameof(Constraints): Constraints(); break;
            case nameof(Collections): Collections(); break;
            case nameof(Structs): Structs(); break;
            default: throw new ArgumentException(args[0]);
        }
    }
}
