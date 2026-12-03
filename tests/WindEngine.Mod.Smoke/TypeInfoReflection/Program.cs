using System.Reflection;

switch (args[0])
{
    case nameof(Cases.Identity): Cases.Identity(); break;
    case nameof(Cases.DeclaredMembers): Cases.DeclaredMembers(); break;
    case nameof(Cases.Names): Cases.Names(); break;
    case nameof(Cases.Interfaces): Cases.Interfaces(); break;
    case nameof(Cases.Shapes): Cases.Shapes(); break;
    case nameof(Cases.UnboundProperty): Cases.UnboundProperty(); break;
    default: throw new ArgumentException(args[0]);
}

public static class Cases
{
    public static void Identity()
    {
        Type type = typeof(Example<string>);
        TypeInfo info = type.GetTypeInfo();
        object boxed = type;
        Console.WriteLine($"{ReferenceEquals(info, type)}/{ReferenceEquals(info.AsType(), type)}/{ReferenceEquals(info, (TypeInfo)boxed)}");
        Console.WriteLine($"{boxed is IReflectableType}/{ReferenceEquals(info, ((IReflectableType)boxed).GetTypeInfo())}/{info.GetType().FullName}");
        Console.WriteLine($"{typeof(TypeInfo).IsAssignableFrom(info.GetType())}/{typeof(IReflectableType).IsInstanceOfType(type)}/{info.Name}");
        var open = typeof(Example<>).GetTypeInfo();
        var parameter = open.GenericTypeParameters[0];
        Console.WriteLine($"{info.GenericTypeParameters.Length}/{open.GenericTypeParameters.Length}/{parameter.Name}/{parameter.IsGenericTypeParameter}");
        Console.WriteLine($"{ReferenceEquals(parameter, open.GetGenericArguments()[0])}/{typeof(object).GetTypeInfo().IsAssignableFrom(info)}/{info.IsAssignableFrom((TypeInfo?)null)}");
        Console.WriteLine($"{ReferenceEquals(info.GenericTypeParameters, Type.EmptyTypes)}/{ReferenceEquals(open.GenericTypeParameters, open.GenericTypeParameters)}");
        Console.WriteLine(typeof(List<>).GetTypeInfo().GenericTypeParameters[0].Name);
    }

    public static void DeclaredMembers()
    {
        var info = typeof(Example<string>).GetTypeInfo();
        PrintMembers(info.DeclaredConstructors);
        PrintMembers(info.DeclaredFields);
        PrintMembers(info.DeclaredEvents);
        PrintMembers(info.DeclaredProperties);
        PrintMembers(info.DeclaredMethods);
        PrintMembers(info.DeclaredMembers);
        PrintMembers(info.DeclaredNestedTypes);
        foreach (var nested in info.DeclaredNestedTypes)
        {
            Console.WriteLine($"{nested.Name}/{nested.IsGenericTypeDefinition}/{nested.GenericTypeParameters.Length}");
        }
        var overloads = info.GetDeclaredMethods("Run");
        PrintMembers(overloads);
        PrintMembers(overloads);
        foreach (var method in overloads)
        {
            Console.WriteLine($"{method.IsPrivate}/{method.GetParameters()[0].ParameterType.Name}/{ReferenceEquals(method.ReflectedType, info)}");
        }
    }

    public static void Names()
    {
        var info = typeof(Example<int>).GetTypeInfo();
        Console.WriteLine($"{info.GetDeclaredField("Field")!.FieldType.Name}/{info.GetDeclaredField("Secret")!.IsPrivate}/{info.GetDeclaredField("InheritedField") == null}");
        Console.WriteLine($"{info.GetDeclaredProperty("Label")!.PropertyType.Name}/{info.GetDeclaredProperty("InheritedProperty") == null}");
        Console.WriteLine($"{info.GetDeclaredEvent("Changed")!.GetAddMethod(true)!.IsPrivate}/{info.GetDeclaredMethod("InheritedMethod") == null}");
        var nested = info.GetDeclaredNestedType("Hidden`1")!;
        Console.WriteLine($"{nested.IsNestedPrivate}/{nested.IsGenericTypeDefinition}/{ReferenceEquals(nested.DeclaringType, typeof(Example<>))}/{info.GetDeclaredNestedType("InheritedNested") == null}");
        var namespaced = typeof(TypeInfoSamples.Namespaced<>).GetTypeInfo();
        Console.WriteLine($"{ReferenceEquals(namespaced.GetDeclaredNestedType("Hidden"), namespaced.GetDeclaredNestedType("TypeInfoSamples.Hidden"))}/{namespaced.GetDeclaredNestedType("typeinfosamples.Hidden") == null}");
        Console.WriteLine($"{info.GetDeclaredMethod("run") == null}/{info.GetDeclaredMethod("Ru*") == null}/{info.GetDeclaredField("field") == null}");
        try { info.GetDeclaredMethod("Run"); }
        catch (AmbiguousMatchException) { Console.WriteLine("ambiguous"); }
        try { ((Type)null!).GetTypeInfo(); }
        catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { info.GetDeclaredField(null!); }
        catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { info.GetDeclaredNestedType(null!); }
        catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        PrintMembers(info.GetDeclaredMethods(null!));
    }

    public static void Interfaces()
    {
        PrintTypes(typeof(Example<string>).GetTypeInfo().ImplementedInterfaces);
        PrintTypes(typeof(IExample<int>).GetTypeInfo().ImplementedInterfaces);
        PrintTypes(typeof(Constraint<>).GetTypeInfo().GenericTypeParameters[0].GetTypeInfo().ImplementedInterfaces);
        PrintTypes(typeof(string[]).GetTypeInfo().ImplementedInterfaces);
    }

    public static void Shapes()
    {
        var array = typeof(int[,]).GetTypeInfo();
        PrintMembers(array.DeclaredConstructors);
        PrintMembers(array.DeclaredMembers);
        PrintMembers(array.GetDeclaredMethods("Set"));
        Console.WriteLine($"{array.GetDeclaredMethod("Get")!.ReturnType.Name}/{array.GetDeclaredMethod("GetLength") == null}");
        var byRef = typeof(int).MakeByRefType().GetTypeInfo();
        PrintMembers(byRef.DeclaredMembers);
        PrintMembers(byRef.DeclaredNestedTypes);
        Console.WriteLine($"{ReferenceEquals(byRef.ImplementedInterfaces, Type.EmptyTypes)}/{ReferenceEquals(byRef.DeclaredFields, Array.Empty<FieldInfo>())}");
        var parameter = typeof(Constraint<>).GetTypeInfo().GenericTypeParameters[0].GetTypeInfo();
        PrintMembers(parameter.DeclaredMethods);
        Console.WriteLine($"{parameter.GetDeclaredMethod("Dispose") == null}/{parameter.GenericTypeParameters.Length}");
        var frameworkInfo = typeof(string).GetTypeInfo();
        var property = frameworkInfo.GetDeclaredProperty(nameof(string.Length))!;
        Console.WriteLine($"{property.PropertyType.Name}/{property.GetValue("hello")}/{frameworkInfo.GetDeclaredField("_stringLength")!.IsPrivate}");
    }

    public static void UnboundProperty() => Console.WriteLine(typeof(Environment).GetTypeInfo()
        .GetDeclaredProperty(nameof(Environment.ProcessorCount))!.GetValue(null));

    private static void PrintMembers<T>(IEnumerable<T> members) where T : MemberInfo
    {
        Console.Write(members.GetType().Name);
        foreach (var member in members) Console.Write($"/{member.Name}");
        Console.WriteLine();
    }

    private static void PrintTypes(IEnumerable<Type> types)
    {
        Console.Write(types.GetType().Name);
        foreach (var type in types) Console.Write($"/{type}");
        Console.WriteLine();
    }

    private interface IAncestor;
    private interface IRoot<T>;
    private interface ISibling;
    private interface IExample<T> : IRoot<T>, ISibling;

    private class Base : IAncestor
    {
        public int InheritedField = 5;
        public int InheritedProperty => 1;
        public void InheritedMethod() { }
        public class InheritedNested;
    }

    private sealed class Constraint<T> where T : Base, IDisposable, IRoot<int>;

    private sealed class Example<T> : Base, IExample<T>
    {
        public T Field;
        private static int Secret;

        static Example() => Secret = 7;
        public Example(T field) => Field = field;
        private Example() : this(default!) { }

        private event Action Changed { add { } remove { } }
        public T Label => Field;
        private T Run(T input) => input;
        public int Run(long input) => Secret + (int)input;

        private class Hidden<TNested>;
        public struct Visible;
    }
}

namespace TypeInfoSamples
{
    internal class Namespaced<T>
    {
        private class Hidden;
    }
}
