using System.Collections;
using System.Numerics;
using System.Reflection;

public static class FrameworkMapCases
{
    private static void Main(string[] args)
    {
        if (args.Length == 0)
        {
            Run();
            return;
        }

        typeof(FrameworkMapCases).GetMethod(args[0], BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
    }

    public static void Run()
    {
        Console.WriteLine(nameof(GuestInheritedDisposable));
        GuestInheritedDisposable();
        Console.WriteLine(nameof(GuestExplicitDisposable));
        GuestExplicitDisposable();
        Console.WriteLine(nameof(GuestComparer));
        GuestComparer();
        Console.WriteLine(nameof(GuestContravariantComparer));
        GuestContravariantComparer();
        Console.WriteLine(nameof(GuestEnumerable));
        GuestEnumerable();
        Console.WriteLine(nameof(GuestCovariantEnumerable));
        GuestCovariantEnumerable();
        Console.WriteLine(nameof(GuestStructComparable));
        GuestStructComparable();
        Console.WriteLine(nameof(GuestStaticParse));
        GuestStaticParse();
        Console.WriteLine(nameof(GuestStaticTryParse));
        GuestStaticTryParse();
        Console.WriteLine(nameof(GuestDefaultCheckedOperator));
        GuestDefaultCheckedOperator();
        Console.WriteLine(nameof(GuestDefaultCheckedMultiply));
        GuestDefaultCheckedMultiply();
        Console.WriteLine(nameof(GuestOverriddenCheckedMultiply));
        GuestOverriddenCheckedMultiply();
        Console.WriteLine(nameof(FrameworkString));
        FrameworkString();
        Console.WriteLine(nameof(FrameworkList));
        FrameworkList();
        Console.WriteLine(nameof(FrameworkListOfGuestValues));
        FrameworkListOfGuestValues();
        Console.WriteLine(nameof(FrameworkArray));
        FrameworkArray();
        Console.WriteLine(nameof(FrameworkArrayOperationsReplay));
        FrameworkArrayOperationsReplay();
        Console.WriteLine(nameof(FrameworkGenericArrayRejection));
        FrameworkGenericArrayRejection();
        Console.WriteLine(nameof(FrameworkVariantArrayRejection));
        FrameworkVariantArrayRejection();
        Console.WriteLine(nameof(FrameworkMissingArrayInterface));
        FrameworkMissingArrayInterface();
    }

    public static void GuestInheritedDisposable()
    {
        var receiver = new DisposableDerived();
        Observe(typeof(DisposableDerived), typeof(IDisposable), "Dispose", method =>
        {
            method.Invoke(receiver, null);
            return receiver.Count.ToString();
        }, method =>
        {
            ((Action)method.CreateDelegate(typeof(Action), receiver))();
            return receiver.Count.ToString();
        });
    }

    public static void GuestExplicitDisposable()
    {
        var receiver = new ExplicitDisposableDerived();
        Observe(typeof(ExplicitDisposableDerived), typeof(IDisposable), "Dispose", method =>
        {
            method.Invoke(receiver, null);
            return receiver.Count.ToString();
        }, method =>
        {
            ((Action)method.CreateDelegate(typeof(Action), receiver))();
            return receiver.Count.ToString();
        });
    }

    public static void GuestComparer()
    {
        var receiver = new NumberComparer();
        Observe(typeof(NumberComparer), typeof(IComparer<Number>), "Compare",
            method => Value(method.Invoke(receiver, [new Number(7), new Number(2)])),
            method => ((Func<Number, Number, int>)method.CreateDelegate(typeof(Func<Number, Number, int>), receiver))(
                new Number(9), new Number(2)).ToString());
    }

    public static void GuestContravariantComparer()
    {
        var receiver = new ObjectComparer();
        Observe(typeof(ObjectComparer), typeof(IComparer<string>), "Compare",
            method => Value(method.Invoke(receiver, ["abcd", "e"])),
            method => ((Func<string, string, int>)method.CreateDelegate(typeof(Func<string, string, int>), receiver))(
                "abcde", "f").ToString());
    }

    public static void GuestEnumerable() => ProbeEnumerable(typeof(IEnumerable<string>));

    public static void GuestCovariantEnumerable() => ProbeEnumerable(typeof(IEnumerable<object>));

    public static void GuestStructComparable()
    {
        object receiver = new Number(11);
        Observe(typeof(Number), typeof(IComparable), "CompareTo",
            method => Value(method.Invoke(receiver, [new Number(4)])),
            method => ((Func<object, int>)method.CreateDelegate(typeof(Func<object, int>), receiver))(new Number(3)).ToString());
    }

    public static void GuestStaticParse() => Observe(typeof(Number), typeof(IParsable<Number>), "Parse",
        method => ((Number)method.Invoke(null, ["abc", null])!).Value.ToString(),
        method => ((Func<string, IFormatProvider?, Number>)method.CreateDelegate(typeof(Func<string, IFormatProvider?, Number>)))(
            "abcde", null).Value.ToString());

    public static void GuestStaticTryParse() => Observe(typeof(Number), typeof(IParsable<Number>), "TryParse", method =>
    {
        object?[] args = ["abcd", null, null];
        object? result = method.Invoke(null, args);
        return Value(result) + "/" + ((Number)args[2]!).Value;
    });

    public static void GuestDefaultCheckedOperator()
    {
        Observe(typeof(Number), typeof(IAdditionOperators<Number, Number, Number>),
            "op_CheckedAddition", method => ((Number)method.Invoke(null, [new Number(4), new Number(5)])!).Value.ToString());
        Write("constrained", () => CheckedAdd(new Number(4), new Number(5)).Value.ToString());
    }

    public static void GuestDefaultCheckedMultiply()
    {
        Observe(typeof(Number), typeof(IMultiplyOperators<Number, Number, Number>),
            "op_CheckedMultiply", method => ((Number)method.Invoke(null, [new Number(4), new Number(5)])!).Value.ToString());
        Write("constrained", () => CheckedMultiply(new Number(4), new Number(5)).Value.ToString());
    }

    public static void GuestOverriddenCheckedMultiply()
    {
        Observe(typeof(CheckedProduct), typeof(IMultiplyOperators<CheckedProduct, CheckedProduct, CheckedProduct>),
            "op_CheckedMultiply", method => ((CheckedProduct)method.Invoke(null, [new CheckedProduct(4), new CheckedProduct(5)])!).Value.ToString());
        Write("constrained", () => CheckedMultiply(new CheckedProduct(4), new CheckedProduct(5)).Value.ToString());
    }

    public static void FrameworkString()
    {
        const string receiver = "same";
        Observe(typeof(string), typeof(IComparable<string>), "CompareTo",
            method => Value(method.Invoke(receiver, ["same"])),
            method => ((Func<string, int>)method.CreateDelegate(typeof(Func<string, int>), receiver))("same").ToString());
    }

    public static void FrameworkList()
    {
        var receiver = new List<int> { 17, 29 };
        Observe(typeof(List<int>), typeof(IList<int>), "get_Item", method => Value(method.Invoke(receiver, [0])),
            method => ((Func<int, int>)method.CreateDelegate(typeof(Func<int, int>), receiver))(1).ToString());
    }

    public static void FrameworkListOfGuestValues()
    {
        var receiver = new List<Number> { new Number(21), new Number(34) };
        Observe(typeof(List<Number>), typeof(IReadOnlyList<Number>), "get_Item",
            method => ((Number)method.Invoke(receiver, [0])!).Value.ToString(),
            method => ((Func<int, Number>)method.CreateDelegate(typeof(Func<int, Number>), receiver))(1).Value.ToString());
    }

    public static void FrameworkArray()
    {
        string[] receiver = ["wind", "map"];
        Observe(typeof(string[]), typeof(IList), "get_Item", method => Value(method.Invoke(receiver, [0])),
            method => Value(((Func<int, object>)method.CreateDelegate(typeof(Func<int, object>), receiver))(1)));
    }

    public static void FrameworkArrayOperationsReplay() => FrameworkArrayOperations.Run();

    public static void FrameworkGenericArrayRejection() => Observe(typeof(string[]), typeof(IList<string>));

    public static void FrameworkVariantArrayRejection() => Observe(typeof(string[]), typeof(IList<object>));

    public static void FrameworkMissingArrayInterface() => Observe(typeof(string[]), typeof(IList<int>));

    private static void ProbeEnumerable(Type contract)
    {
        var receiver = new Words();
        Observe(typeof(Words), contract, "GetEnumerator", method => Read((IEnumerator)method.Invoke(receiver, null)!),
            method => Read(((Func<IEnumerator<object>>)method.CreateDelegate(typeof(Func<IEnumerator<object>>), receiver))()));
    }

    private static string Read(IEnumerator enumerator) => enumerator.MoveNext() ? Value(enumerator.Current) : "empty";

    private static T CheckedAdd<T>(T left, T right) where T : IAdditionOperators<T, T, T> => checked(left + right);

    private static T CheckedMultiply<T>(T left, T right) where T : IMultiplyOperators<T, T, T> => checked(left * right);

    private static void Observe(Type target, Type contract, string? calledSlot = null,
        Func<MethodInfo, string>? invoke = null, Func<MethodInfo, string>? bind = null)
    {
        InterfaceMapping map;
        try
        {
            map = target.GetInterfaceMap(contract);
        }
        catch (Exception error)
        {
            Console.WriteLine("map=!" + Error(error) + "/" + error.Message);
            return;
        }

        Console.WriteLine("map=" + map.TargetType + "/" + map.InterfaceType + "/" + map.InterfaceMethods.Length +
            "/" + map.TargetMethods.Length + "/" + (map.TargetType == target) + "/" + (map.InterfaceType == contract));
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
        {
            MethodInfo slot = map.InterfaceMethods[i];
            MethodInfo implementation = map.TargetMethods[i];
            Write("slot." + i + ".interface", () => Describe(slot));
            Write("slot." + i + ".target", () => Describe(implementation));
            Write("lookup." + i + ".interface", () => CompareWithLookup(slot));
            Write("lookup." + i + ".target", () => CompareWithLookup(implementation));

            if (slot.Name == calledSlot && invoke != null)
            {
                Write("invoke.interface", () => invoke(slot));
                Write("invoke.target", () => invoke(implementation));
                if (bind != null)
                {
                    Write("delegate.interface", () => bind(slot));
                    Write("delegate.target", () => bind(implementation));
                }
            }
        }
    }

    private static string Describe(MethodInfo method)
    {
        string signature = method.DeclaringType + "/" + method.ReflectedType + "/" + method.Name + "/" +
            (int)method.Attributes + "/" + method.ReturnType;
        foreach (ParameterInfo parameter in method.GetParameters())
        {
            signature += "/" + parameter.Position + "=" + parameter.ParameterType + "/" + (int)parameter.Attributes;
        }
        return signature;
    }

    private static string CompareWithLookup(MethodInfo method)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        ParameterInfo[] parameters = method.GetParameters();
        var types = new Type[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            types[i] = parameters[i].ParameterType;
        }

        MethodInfo? declared = method.DeclaringType!.GetMethod(method.Name, flags | BindingFlags.DeclaredOnly, null, types, null);
        MethodInfo? reflected = method.ReflectedType!.GetMethod(method.Name, flags | BindingFlags.FlattenHierarchy, null, types, null);
        return (declared != null && method.MetadataToken == declared.MetadataToken) + "/" + method.Equals(declared) + "/" +
            (reflected != null && method.MetadataToken == reflected.MetadataToken) + "/" + method.Equals(reflected);
    }

    private static void Write(string name, Func<string> observe)
    {
        try { Console.WriteLine(name + "=" + observe()); }
        catch (Exception error) { Console.WriteLine(name + "=!" + Error(error)); }
    }

    private static string Value(object? value) => value?.ToString() ?? "null";

    private static string Error(Exception error) => error.GetType().FullName +
        (error is ArgumentException argument ? "/" + (argument.ParamName ?? "null") : "") +
        (error.InnerException is { } inner ? "/" + inner.GetType().FullName : "");

    private class DisposableBase : IDisposable
    {
        public int Count;
        public void Dispose() => Count += 3;
    }

    private sealed class DisposableDerived : DisposableBase;

    private class ExplicitDisposableBase : IDisposable
    {
        public int Count;
        void IDisposable.Dispose() => Count += 5;
    }

    private sealed class ExplicitDisposableDerived : ExplicitDisposableBase;

    private sealed class NumberComparer : IComparer<Number>
    {
        public int Compare(Number left, Number right) => left.Value - right.Value;
    }

    private sealed class ObjectComparer : IComparer<object>
    {
        int IComparer<object>.Compare(object? left, object? right) => ((string)left!).Length - ((string)right!).Length;
    }

    private sealed class Words : IEnumerable<string>
    {
        IEnumerator<string> IEnumerable<string>.GetEnumerator() => new WordEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => new WordEnumerator();
    }

    private sealed class WordEnumerator : IEnumerator<string>
    {
        private bool started;
        public string Current => "coin";
        object IEnumerator.Current => Current;
        public bool MoveNext()
        {
            bool first = !started;
            started = true;
            return first;
        }
        public void Reset() => started = false;
        public void Dispose() { }
    }

    private readonly struct Number(int value) : IComparable, IParsable<Number>, IAdditionOperators<Number, Number, Number>,
        IMultiplyOperators<Number, Number, Number>
    {
        public readonly int Value = value;

        int IComparable.CompareTo(object? other) => Value - ((Number)other!).Value;

        static Number IParsable<Number>.Parse(string text, IFormatProvider? provider) => new(text.Length);

        static bool IParsable<Number>.TryParse(string? text, IFormatProvider? provider, out Number result)
        {
            result = new(text?.Length ?? 0);
            return text != null;
        }

        static Number IAdditionOperators<Number, Number, Number>.operator +(Number left, Number right) =>
            new(left.Value + right.Value);

        static Number IMultiplyOperators<Number, Number, Number>.operator *(Number left, Number right) =>
            new(left.Value * right.Value);
    }

    private readonly struct CheckedProduct(int value) : IMultiplyOperators<CheckedProduct, CheckedProduct, CheckedProduct>
    {
        public readonly int Value = value;

        static CheckedProduct IMultiplyOperators<CheckedProduct, CheckedProduct, CheckedProduct>.operator *(CheckedProduct left,
            CheckedProduct right) => new(left.Value * right.Value);

        static CheckedProduct IMultiplyOperators<CheckedProduct, CheckedProduct, CheckedProduct>.operator checked *(CheckedProduct left,
            CheckedProduct right) => new(left.Value * right.Value + 1);
    }
}
