using System.Collections;

internal static class InterfaceContracts
{
    private interface IRoot<T> { }
    private interface ILeft<T> : IRoot<T> { }
    private interface IRight<T> : IRoot<T> { }
    private interface IDiamond<T> : ILeft<T>, IRight<T> { }
    private class Base<T> : ILeft<T> { }
    private sealed class Closed : Base<int>, IDiamond<int>, IRoot<string> { }
    private struct Value : IRight<int> { }
    private sealed class Constraint<T> where T : Base<int>, IRight<int> { }

    private static bool Contains(Type[] types, Type expected)
    {
        foreach (var entry in types)
        {
            if (entry == expected)
            {
                return true;
            }
        }

        return false;
    }

    private static void Check(Type subject, params Type[] expected)
    {
        var types = subject.GetInterfaces();
        if (types.Length != expected.Length)
        {
            throw new Exception("Wrong interface count: " + subject);
        }

        foreach (var type in expected)
        {
            if (!Contains(types, type))
            {
                throw new Exception("Missing interface " + type);
            }
        }

        foreach (var type in types)
        {
            if (!type.IsInterface)
            {
                throw new Exception("Unexpected class: " + type);
            }
        }

        if (types.Length != 0)
        {
            types[0] = typeof(object);
            if (subject.GetInterfaces()[0] == typeof(object))
            {
                throw new Exception("Interface result shared");
            }
        }
    }

    public static int Validate()
    {
        Check(typeof(Closed), typeof(ILeft<int>), typeof(IRight<int>), typeof(IDiamond<int>), typeof(IRoot<int>), typeof(IRoot<string>));
        Check(typeof(IDiamond<int>), typeof(ILeft<int>), typeof(IRight<int>), typeof(IRoot<int>));
        Check(typeof(IRoot<int>));
        Check(typeof(Value), typeof(IRight<int>), typeof(IRoot<int>));
        Check(typeof(Constraint<>).GetGenericArguments()[0], typeof(ILeft<int>), typeof(IRight<int>), typeof(IRoot<int>));
        Check(typeof(Value).MakeByRefType());
        Check(typeof(Value).MakePointerType());
        Check(typeof(Value[,]), typeof(ICloneable), typeof(IList), typeof(ICollection), typeof(IEnumerable),
            typeof(IStructuralComparable), typeof(IStructuralEquatable));
        Check(typeof(Value[]), typeof(ICloneable), typeof(IList), typeof(ICollection), typeof(IEnumerable),
            typeof(IStructuralComparable), typeof(IStructuralEquatable), typeof(IList<Value>), typeof(ICollection<Value>),
            typeof(IEnumerable<Value>), typeof(IReadOnlyList<Value>), typeof(IReadOnlyCollection<Value>));
        var scalar = typeof(int).GetInterfaces();
        if (!Contains(scalar, typeof(IEquatable<int>)) || !Contains(scalar, typeof(System.Numerics.IBinaryInteger<int>)))
        {
            throw new Exception("Numeric interfaces");
        }

        return 12;
    }
}
