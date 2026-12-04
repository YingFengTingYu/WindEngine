using System.Reflection;

public static class ActivatorArgumentCases
{
    public static void Main(string[] args) => typeof(ActivatorArgumentCases).GetMethod(args[0])!.Invoke(null, null);

    public static void GuestConstructors()
    {
        Show("numeric widening", Create<Choice>((short)8).Value);
        Show("specific reference", Create<Choice>("seed").Value);
        Show("null reference", Create<NullOnly>(new object?[] { null }).Value == null);
        Show("params expanded", Create<Params>("row", 10, 20).Value);
        Show("params explicit array", Create<Params>("row", new[] { 10, 20 }).Value);
        Show("params omitted", Create<Params>("row").Value);
        Show("closed guest type", Create<Closed<int>>(275).Value);

        object?[] args = [29];
        Show("byref initial", Create<Change>(args).Original);
        Show("byref copied back", args[0]);
    }

    public static void ValueTypes()
    {
        Show("null args", Create<Parameterless>(null).Value);
        Show("empty array", Create<Parameterless>([]).Value);
        Show("primitive default", Create<int>(null));
        Show("default struct", Create<Value>(null).Number);
        Show("struct constructor", Create<Value>(77).Number);
        Show("nullable default", Activator.CreateInstance(typeof(int?), (object?[]?)null) == null);
        Show("nullable value", Activator.CreateInstance(typeof(int?), new object?[] { 96 }));
    }

    public static void FrameworkConstructors()
    {
        var nodeType = typeof(LinkedListNode<>).MakeGenericType(typeof(int));
        var node = (LinkedListNode<int>)Activator.CreateInstance(nodeType, new object?[] { 19 })!;
        var list = Create<LinkedList<int>>(new[] { 4, 7 });
        list.AddLast(node);
        Show("same linked owner", ReferenceEquals(node.List, list));
        Show("linked aggregate", list.Count * 100 + list.First!.Value * 10 + list.Last!.Value);
        Show("stack capacity", Create<Stack<int>>(9).EnsureCapacity(0));
        Show("list from collection", Create<List<int>>(new[] { 2, 3 }).Count);
    }

    public static void Validation()
    {
        Show("public overload wins", Create<Access>(17).Value);
        Error("private constructor", () => Create<PrivateOnly>(17));
        Error("abstract constructor", () => Create<Abstract>(17));
        Error("no compatible constructor", () => Create<Value>("invalid"));
        Error("ambiguous constructor", () => Create<Ambiguous>(new object?[] { null }));
        Error("open generic", () => Activator.CreateInstance(typeof(Closed<>), new object?[] { 7 }));
        Error("null type", () => Activator.CreateInstance(null!, Array.Empty<object?>()));
        Error("void type", () => Activator.CreateInstance(typeof(void), Array.Empty<object?>()));
        Error("byref-like type", () => Activator.CreateInstance(typeof(Span<int>), new object?[] { new[] { 42 } }));
    }

    public static void ConstructorExceptions()
    {
        Error("parameterless wrapped", () => Create<Broken>([]));
        Error("argument constructor wrapped", () => Create<Broken>(17));
        Error("framework constructor wrapped", () => Create<LinkedList<int>>(new object?[] { null }));
    }

    public static void AssemblyConstructors()
    {
        var assembly = typeof(ActivatorArgumentCases).Assembly;
        string name = typeof(Parameterless).FullName!;
        Show("default constructor", ((Parameterless)assembly.CreateInstance(name)!).Value);
        Show("case sensitive", assembly.CreateInstance(name.ToUpperInvariant()) == null);
        Show("ignore case", ((Parameterless)assembly.CreateInstance(name.ToUpperInvariant(), true)!).Value);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
        object[] byref = [12];
        var changed = (Change)assembly.CreateInstance(typeof(Change).FullName!, false, flags, null, byref, null, [])!;
        Show("ref constructor", changed.Original);
        Show("ref copy-back", byref[0]);
        var access = (Access)assembly.CreateInstance(typeof(Access).FullName!, false,
            BindingFlags.Instance | BindingFlags.NonPublic, Type.DefaultBinder, [17], null, null)!;
        Show("private constructor", access.Value);
        Show("missing type before attributes", assembly.CreateInstance("Missing.Rule", false, flags, null, null, null, [1]) == null);
        Error("attributes", () => assembly.CreateInstance(name, false, flags, null, null, null, [1]));
        Error("direct activator attributes", () => Activator.CreateInstance(typeof(Parameterless), flags, null, null, null, [1]));
        Error("null name", () => assembly.CreateInstance(null!));
        Error("empty name", () => assembly.CreateInstance(""));
        Error("constructor threw", () => assembly.CreateInstance(typeof(Broken).FullName!));
    }

    public static void AssemblyOverrides()
    {
        Assembly factory = new CustomFactory();
        Show("short overload", factory.CreateInstance("one"));
        Show("ignore case overload", factory.CreateInstance("two", true));
        Assembly aliases = new RuleAssembly();
        Show("alias", ((Parameterless)aliases.CreateInstance("bonus", true)!).Value);
        Show("missing alias", aliases.CreateInstance("missing") == null);
        Show("single-argument lookup", aliases.GetType("bonus") == typeof(Parameterless));
        Show("two-argument lookup", aliases.GetType("bonus", true) == typeof(Parameterless));
        Error("assembly without lookup", () => new EmptyAssembly().CreateInstance("rule"));
    }

    private sealed class CustomFactory : Assembly
    {
        public override object? CreateInstance(string typeName, bool ignoreCase, BindingFlags bindingAttr, Binder? binder,
            object?[]? args, System.Globalization.CultureInfo? culture, object?[]? activationAttributes)
        {
            Show("flags", (int)bindingAttr);
            Show("ignore case", ignoreCase);
            Show("default arguments", binder == null && args == null && culture == null && activationAttributes == null);
            return typeName;
        }
    }

    private sealed class RuleAssembly : Assembly
    {
        public override Type? GetType(string name, bool throwOnError, bool ignoreCase)
        {
            Show("lookup", name);
            Show("throw on error", throwOnError);
            Show("ignore case", ignoreCase);
            return name == "bonus" ? typeof(Parameterless) : null;
        }
    }

    private sealed class EmptyAssembly : Assembly;

    private sealed class Choice
    {
        public Choice(long amount) => Value = "long " + amount;
        public Choice(string? name) => Value = "string " + name;
        public Choice(object? value) => Value = "object";
        public string Value { get; }
    }

    private sealed class Params(string label, params int[] values)
    {
        public string Value => label + " " + values.Length;
    }

    private sealed class NullOnly(string? value)
    {
        public string? Value => value;
    }

    private sealed class Closed<T>(T value)
    {
        public T Value => value;
    }

    private sealed class Change
    {
        public Change(ref int input)
        {
            Original = input;
            input += 2;
        }
        public int Original { get; }
    }

    private struct Parameterless
    {
        public Parameterless() => Value = 15;
        public int Value { get; }
    }

    private readonly struct Value(int value)
    {
        public int Number => value;
    }

    private sealed class Access
    {
        private Access(int value) => Value = "private";
        public Access(object value) => Value = "public";
        public string Value { get; }
    }

    private sealed class PrivateOnly
    {
        private PrivateOnly(int value) { }
    }

    private abstract class Abstract
    {
        public Abstract(int value) { }
    }

    private sealed class Ambiguous
    {
        public Ambiguous(string? value) { }
        public Ambiguous(Uri? value) { }
    }

    private sealed class Broken
    {
        public Broken() => throw new InvalidOperationException("default failure");
        public Broken(int value) => throw new InvalidOperationException("argument failure");
    }

    private static T Create<T>(params object?[]? args) => (T)Activator.CreateInstance(typeof(T), args)!;

    private static void Show(string label, object? value)
    {
        Console.WriteLine(label);
        Console.WriteLine(value);
    }

    private static void Error(string label, Func<object?> operation)
    {
        try { Show(label, operation()); }
        catch (TargetInvocationException error)
        {
            Show(label, error.GetType().Name);
            Show("inner type", error.InnerException!.GetType().Name);
            if (error.InnerException is ArgumentException argument) Show("inner parameter", argument.ParamName);
            else Show("inner message", error.InnerException.Message);
        }
        catch (ArgumentException error)
        {
            Show(label, error.GetType().Name);
            if (error.ParamName != null) Show("parameter", error.ParamName);
        }
        catch (Exception error) { Show(label, error.GetType().Name); }
    }
}
