using System.Collections;
using System.Numerics;
using System.Reflection;
using WindEngine.Mod;

public static class InterfaceMapCases
{
    [ModCallback("reflection.quest-text")]
    public static string QuestText(int mode)
    {
        var read = typeof(File).GetMethod(nameof(File.ReadAllText), [typeof(string)])!;
        const string path = "/package/quest.txt";
        return mode switch
        {
            0 => read.Name,
            1 => (string)read.Invoke(null, [path])!,
            _ => read.CreateDelegate<Func<string, string>>()(path)
        };
    }

    [ModCallback("reflection.interface-map")]
    public static string Run(int mode) => mode switch
    {
        0 => Describe(typeof(Derived), typeof(IHandler)),
        1 => InvokeMappedMethods(),
        2 => Describe(typeof(ExplicitDerived), typeof(IExplicit)),
        3 => Describe(typeof(DefaultClass), typeof(IDefaultRoot)),
        4 => Describe(typeof(DefaultClass), typeof(IDefaultDerived)),
        5 => Describe(typeof(SealedDefaultClass), typeof(ISealedDefault)),
        6 => InvokeOverloads(),
        7 => InvokeGeneric(),
        8 => Describe(typeof(VariantDerived), typeof(IProducer<object>)),
        9 => DescribeOpen(),
        10 => Describe(typeof(InheritedOpen<,>), typeof(InheritedOpen<,>).GetInterfaces()[0]),
        11 => Describe(typeof(HandlerStruct), typeof(IExplicit)) + "=" + InvokeStruct(),
        12 => Describe(typeof(HandlerStruct), typeof(IStaticHandlers<HandlerStruct>)),
        13 => Describe(typeof(AbstractHandler), typeof(IExplicit)),
        14 => Describe(typeof(Derived), typeof(IMarker)),
        15 => CopyMap(),
        16 => MapError(typeof(IDefaultDerived), typeof(IDefaultRoot)),
        17 => MapError(typeof(IDefaultDerived), null),
        18 => MapError(typeof(Derived), typeof(Base)),
        19 => MapError(typeof(Derived), typeof(IExplicit)),
        20 => MapError(typeof(Closed), typeof(IProducer<>)),
        21 => MapError(typeof(Open<>), typeof(IProducer<>)),
        22 => MapError(typeof(Open<>), typeof(Unrelated<>).GetInterfaces()[0]),
        23 => MapError(typeof(Open<>).GetGenericArguments()[0], null),
        24 => MapError(typeof(string[]), typeof(IList<string>)),
        25 => MapError(typeof(int), typeof(IExplicit)),
        26 => Describe(typeof(MissingAbstractHandler), typeof(IExplicit)),
        27 => Describe(typeof(ConflictingDefaultHandler), typeof(IDefaultRoot)),
        28 => Describe(typeof(ReabstractedDefaultHandler), typeof(IDefaultRoot)),
        29 => MapError(typeof(IDefaultDerived), typeof(Base)),
        30 => Describe(typeof(string[,]), typeof(ICollection)),
        31 => MapError(typeof(string[]), typeof(IList<object>)),
        32 => MapError(typeof(int[]), typeof(IList<uint>)),
        33 => MapError(typeof(char[]), typeof(IList<ushort>)),
        34 => MapError(typeof(FileStream[][]), typeof(IList<Stream[]>)),
        35 => MapError(typeof(DayOfWeek[]), typeof(IList<int>)),
        36 => Describe(typeof(int), typeof(INumberBase<int>)),
        37 => Describe(typeof(DayOfWeek), typeof(IComparable)),
        38 => Describe(typeof(Dictionary<string, int>.KeyCollection.Enumerator), typeof(IEnumerator<string>)),
        39 => DescribeOpenFrameworkList(),
        40 => Describe(typeof(FrameworkComparerOverride), typeof(IComparer<string>)),
        41 => FrameworkDelegateIdentity(),
        _ => "unknown case"
    };

    private static string FrameworkDelegateIdentity()
    {
        const string text = "coin";
        var comparable = typeof(string).GetInterfaceMap(typeof(IComparable<string>));
        var compare = comparable.InterfaceMethods[0].CreateDelegate<Func<string, int>>(text);
        var compareTarget = comparable.TargetMethods[0].CreateDelegate<Func<string, int>>(text);
        Func<string, int> classGroup = text.CompareTo;
        Func<string, int> interfaceGroup = ((IComparable<string>)text).CompareTo;

        var values = new List<int> { 42 };
        var enumerable = typeof(List<int>).GetInterfaceMap(typeof(IEnumerable<int>));
        var enumerate = enumerable.InterfaceMethods[0].CreateDelegate<Func<IEnumerator<int>>>(values);
        var enumerateTarget = enumerable.TargetMethods[0].CreateDelegate<Func<IEnumerator<int>>>(values);
        Func<IEnumerator<int>> explicitGroup = ((IEnumerable<int>)values).GetEnumerator;
        var cursor = enumerate();
        return $"{compare.Method == comparable.TargetMethods[0]}:{compare == compareTarget}:{compare == classGroup}:" +
            $"{compare == interfaceGroup}:{compare.GetHashCode() == classGroup.GetHashCode()}:{compare("coin")}:" +
            $"{enumerate.Method == enumerable.TargetMethods[0]}:{enumerate == enumerateTarget}:{enumerate == explicitGroup}:" +
            $"{enumerate.GetHashCode() == explicitGroup.GetHashCode()}:{cursor.MoveNext()}:{cursor.Current}";
    }

    private static string Describe(Type target, Type contract)
    {
        var map = target.GetInterfaceMap(contract);
        string description = map.TargetType + " / " + map.InterfaceType;
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
        {
            description += " | " + Method(map.InterfaceMethods[i]) + " -> " + Method(map.TargetMethods[i]);
        }
        return description;
    }

    private static string Method(MethodInfo method)
    {
        if (method == null)
        {
            return "null";
        }

        string description = method.DeclaringType + ":" + method.ReflectedType + ":" + method.Name + "(";
        foreach (var parameter in method.GetParameters())
        {
            description += parameter.ParameterType + ",";
        }

        return description + ")=" + method.ReturnType + ":" + method.GetGenericArguments().Length +
            ":" + method.IsAbstract + ":" + method.IsStatic;
    }

    private static string InvokeMappedMethods()
    {
        var receiver = new Derived();
        var map = typeof(Derived).GetInterfaceMap(typeof(IHandler));
        return map.InterfaceMethods[0].Invoke(receiver, [2]) + "," +
            map.TargetMethods[0].Invoke(receiver, [2]) + "," +
            map.TargetMethods[1].Invoke(receiver, ["abc"]) + "," +
            map.TargetMethods[2].Invoke(receiver, [3]);
    }

    private static string InvokeOverloads()
    {
        var receiver = new Overloads<int>();
        var map = typeof(Overloads<int>).GetInterfaceMap(typeof(IOverloads<int>));
        return map.InterfaceMethods[0].MetadataToken + ":" + map.InterfaceMethods[1].MetadataToken + ":" +
            map.TargetMethods[0].Invoke(receiver, [1]) + ":" + map.TargetMethods[1].Invoke(receiver, [2]);
    }

    private static string InvokeGeneric()
    {
        var map = typeof(GenericHandler).GetInterfaceMap(typeof(IGenericHandler));
        var open = map.TargetMethods[0];
        var closed = open.MakeGenericMethod(typeof(string));
        return Method(map.InterfaceMethods[0]) + ":" + Method(open) + ":" + open.IsGenericMethodDefinition + ":" +
            closed.Invoke(new GenericHandler(), ["reward"]);
    }

    private static string DescribeOpen()
    {
        var target = typeof(Open<>);
        var contract = target.GetInterfaces()[0];
        var map = target.GetInterfaceMap(contract);
        return Describe(target, contract) + " | " + (map.TargetType == target) + ":" +
            (map.TargetMethods[0].DeclaringType == target) + ":" + map.TargetMethods[0].ReflectedType.IsGenericTypeDefinition +
            ":" + map.InterfaceType.ContainsGenericParameters;
    }

    private static string DescribeOpenFrameworkList()
    {
        var target = typeof(List<>);
        foreach (var contract in target.GetInterfaces())
        {
            if (contract.Name == "IList`1")
            {
                var map = target.GetInterfaceMap(contract);
                var element = target.GetGenericArguments()[0];
                var getter = map.TargetMethods[0];
                return map.TargetMethods.Length + ":" + getter.Name + ":" + (getter.ReturnType == element) + ":" +
                    (map.TargetType == target) + ":" + (getter.DeclaringType == target) + ":" + (getter.ReflectedType == target) + ":" +
                    (map.InterfaceType.GetGenericArguments()[0] == element) + ":" + map.InterfaceType.ContainsGenericParameters;
            }
        }

        return "missing IList<T>";
    }

    private static object InvokeStruct()
    {
        var map = typeof(HandlerStruct).GetInterfaceMap(typeof(IExplicit));
        return map.TargetMethods[0].Invoke(new HandlerStruct(), []);
    }

    private static string CopyMap()
    {
        InterfaceMapping empty = default;
        var original = typeof(Derived).GetInterfaceMap(typeof(IHandler));
        var copy = original;
        var fresh = typeof(Derived).GetInterfaceMap(typeof(IHandler));
        object boxed = original;
        copy.TargetType = null;
        SetInterface(ref copy.InterfaceType);
        copy.InterfaceMethods[0] = null;
        copy.TargetMethods = null;
        var values = new InterfaceMapping[2];
        values[1] = original;
        values[1].TargetMethods = null;
        var unboxed = (InterfaceMapping)boxed;
        return (empty.TargetType == null && empty.InterfaceType == null && empty.TargetMethods == null && empty.InterfaceMethods == null &&
            copy.TargetType == null && copy.TargetMethods == null && copy.InterfaceType == typeof(IExplicit) &&
            original.TargetType == typeof(Derived) && original.InterfaceType == typeof(IHandler) && original.TargetMethods.Length == 3 &&
            original.InterfaceMethods[0] == null && original.InterfaceMethods == copy.InterfaceMethods && fresh.InterfaceMethods[0] != null &&
            values[0].TargetType == null && values[1].TargetMethods == null && unboxed.TargetMethods == original.TargetMethods &&
            boxed.GetType() == typeof(InterfaceMapping)).ToString();
    }

    private static void SetInterface(ref Type target) => target = typeof(IExplicit);

    private static string MapError(Type target, Type contract)
    {
        try
        {
            target.GetInterfaceMap(contract);
            return "unexpected map";
        }
        catch (ArgumentException error)
        {
            return error.GetType().Name + ":" + error.ParamName + ":" + error.Message;
        }
        catch (InvalidOperationException error)
        {
            return error.GetType().Name + ":" + error.Message;
        }
    }

    private interface IMarker;
    private interface IHandler
    {
        int Handle(int value);
        int Handle(string value);
        int Explicit(int value);
    }

    private class Base : IHandler
    {
        public virtual int Handle(int value) => value + 10;
        public int Handle(string value) => value.Length + 20;
        int IHandler.Explicit(int value) => value + 30;
    }

    private sealed class Derived : Base, IMarker
    {
        public override int Handle(int value) => value + 100;
        public new int Handle(string value) => -1;
    }

    private interface IExplicit { int Call(); }
    private class ExplicitBase : IExplicit { int IExplicit.Call() => 5; }
    private sealed class ExplicitDerived : ExplicitBase;
    private abstract class AbstractHandler : IExplicit { public abstract int Call(); }
    public abstract class MissingAbstractHandler : IExplicit { public abstract int Call(); }
    private interface IDefaultRoot { int Run() => 8; }
    private interface IDefaultDerived : IDefaultRoot
    {
        int Own();
        int IDefaultRoot.Run() => 12;
        private int Private() => 0;
    }
    private sealed class DefaultClass : IDefaultDerived { public int Own() => 13; }
    private interface IDefaultLeft : IDefaultRoot { int IDefaultRoot.Run() => 14; }
    private interface IDefaultRight : IDefaultRoot { int IDefaultRoot.Run() => 15; }
    private interface IDefaultReabstract : IDefaultRoot { abstract int IDefaultRoot.Run(); }
    private abstract class ConflictingDefaultHandler : IDefaultLeft, IDefaultRight { public abstract int Run(); }
    private abstract class ReabstractedDefaultHandler : IDefaultReabstract { public abstract int Run(); }
    private interface ISealedDefault { sealed int Hide() => 0; int Visible() => 7; }
    private sealed class SealedDefaultClass : ISealedDefault;
    private interface IOverloads<T> { int Select(T value); int Select(int value); }
    private sealed class Overloads<T> : IOverloads<T>
    {
        public int Select(T value) => 10;
        public int Select(int value) => 20;
    }

    private interface IGenericHandler { T Get<T>(T value); }
    private sealed class GenericHandler : IGenericHandler { T IGenericHandler.Get<T>(T value) => value; }
    private interface IProducer<out T> { T Get(); }
    private class VariantBase : IProducer<object> { object IProducer<object>.Get() => "base"; }
    private sealed class VariantDerived : VariantBase, IProducer<string> { string IProducer<string>.Get() => "derived"; }
    private sealed class Closed : IProducer<string> { public string Get() => "closed"; }
    private class Open<T> : IProducer<T> { public T Get() => default; }
    private sealed class InheritedOpen<A, B> : Open<B>;
    private sealed class Unrelated<T> : IProducer<T> { public T Get() => default; }
    private sealed class FrameworkComparerOverride : Comparer<object>
    {
        public override int Compare(object x, object y) => 0;
    }

    private interface IStaticHandlers<T> where T : IStaticHandlers<T>
    {
        static abstract int StaticHandler();
        int Call();
        static virtual int FallbackHandler() => 6;
        static int Helper() => 9;
    }

    private struct HandlerStruct : IExplicit, IStaticHandlers<HandlerStruct>
    {
        public int Call() => 4;
        static int IStaticHandlers<HandlerStruct>.StaticHandler() => 5;
    }
}
