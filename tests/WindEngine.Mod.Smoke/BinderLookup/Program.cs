using System;
using System.Globalization;
using System.Reflection;

public static class Cases
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case "Methods": Methods(); break;
            case "Constructors": Constructors(); break;
            case "Properties": Properties(); break;
            case "Modules": Modules(); break;
            case "Framework": Framework(); break;
            case "Exceptions": Exceptions(); break;
            case "DefaultLookup": DefaultLookup(); break;
            case "Restricted": Restricted(); break;
        }
    }

    private static Selector Prepare(Type[]? types, Type? returnType = null, int count = 1) => new Selector
    {
        Types = types,
        ReturnType = returnType,
        Modifiers = new ParameterModifier[count],
    };

    public static void Methods()
    {
        var type = typeof(Target);
        var binder = Prepare(new[] { typeof(Guid) });
        binder.Show(type.GetMethod("Pick", Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("pick", Public | BindingFlags.IgnoreCase | BindingFlags.ExactBinding,
            binder, CallingConventions.HasThis, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("Pick", 1, Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("Pick", Public | BindingFlags.DeclaredOnly, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("Pick", Public, binder, CallingConventions.VarArgs, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("missing", Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("Private", BindingFlags.NonPublic | BindingFlags.Static, binder,
            CallingConventions.Standard, binder.Types!, binder.Modifiers));
        binder = Prepare(Type.EmptyTypes);
        binder.Show(type.GetMethod("Zero", Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("HiddenZero", Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetMethod("Zero", Public, binder, CallingConventions.ExplicitThis, binder.Types!, binder.Modifiers));
        binder.Types = new[] { typeof(Guid), typeof(Guid) };
        binder.Show(type.GetMethod("Optional", Public | BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding,
            binder, binder.Types, binder.Modifiers));
        binder.Types = Type.EmptyTypes;
        binder.Show(type.GetMethod("Optional", Public | BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding,
            binder, binder.Types, binder.Modifiers));
        binder.Override = type.GetMethod("Zero");
        binder.Types = new[] { typeof(Guid) };
        binder.Show(type.GetMethod("Pick", Public, binder, binder.Types, binder.Modifiers));
        binder.Override = null;
        binder.ReturnNull = true;
        binder.Show(type.GetMethod("Pick", Public, binder, binder.Types, binder.Modifiers));
    }

    public static void Constructors()
    {
        var type = typeof(Target);
        var binder = Prepare(new[] { typeof(Guid) });
        binder.Show(type.GetConstructor(Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetConstructor(Public | BindingFlags.ExactBinding, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetConstructor(Public, binder, CallingConventions.VarArgs, binder.Types!, binder.Modifiers));
        binder.Types = new[] { typeof(string) };
        binder.Show(type.GetConstructor(Public | BindingFlags.ExactBinding, binder, binder.Types!, binder.Modifiers));
        binder.Types = Type.EmptyTypes;
        binder.Show(type.GetConstructor(Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(type.GetConstructor(BindingFlags.NonPublic | BindingFlags.Static, binder, binder.Types!, binder.Modifiers));
        binder.Override = type.GetMethod("Zero");
        binder.Types = new[] { typeof(Guid) };
        binder.Show(type.GetConstructor(Public, binder, binder.Types!, binder.Modifiers));
    }

    public static void Properties()
    {
        var type = typeof(Target);
        var binder = Prepare(new[] { typeof(Guid) }, typeof(bool));
        binder.Show(type.GetProperty("Item", Public, binder, binder.ReturnType, binder.Types!, binder.Modifiers));
        binder.Show(type.GetProperty("Item", Public | BindingFlags.ExactBinding, binder, binder.ReturnType, binder.Types!, binder.Modifiers));
        binder.ReturnType = typeof(int);
        binder.Types = new[] { typeof(string) };
        binder.Show(type.GetProperty("Item", Public | BindingFlags.ExactBinding, binder, binder.ReturnType, binder.Types, binder.Modifiers));
        binder.Types = Type.EmptyTypes;
        binder.Show(type.GetProperty("Label", Public, binder, binder.ReturnType, binder.Types, binder.Modifiers));
        binder.ReturnType = typeof(string);
        binder.Show(type.GetProperty("Label", Public, binder, binder.ReturnType, binder.Types, binder.Modifiers));
        binder.ReturnType = typeof(object);
        binder.Show(type.GetProperty("Mixed", Public, binder, binder.ReturnType, binder.Types, binder.Modifiers));
        binder.Override = type.GetProperty("Label");
        binder.Show(type.GetProperty("Mixed", Public, binder, binder.ReturnType, binder.Types, binder.Modifiers));
        binder.Override = null;
        binder.ReturnType = null;
        try { type.GetProperty("Mixed", Public, binder, null, binder.Types, binder.Modifiers); }
        catch (AmbiguousMatchException) { Console.WriteLine("ambiguous"); }
        binder.Show(type.GetProperty("Missing", Public, binder, null, binder.Types, binder.Modifiers));
        try { type.GetProperty("Label", Public, binder, null, null!, binder.Modifiers); }
        catch (ArgumentNullException) { Console.WriteLine("null-types"); }
    }

    public static void Modules()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        var binder = Prepare(Type.EmptyTypes);
        binder.Show(typeof(Target).Module.GetMethod("Missing", flags, binder,
            CallingConventions.Any, binder.Types!, binder.Modifiers));
        var module = typeof(GlobalsMarker).Module;
        binder.Show(module.GetMethod("Hidden", BindingFlags.NonPublic | BindingFlags.Static, binder,
            CallingConventions.Any, binder.Types!, binder.Modifiers));
        binder.Types = new[] { typeof(Guid) };
        binder.Show(module.GetMethod("Pick", flags, binder, CallingConventions.Any, binder.Types, binder.Modifiers));
        binder.Show(module.GetMethod("pick", flags | BindingFlags.IgnoreCase | BindingFlags.ExactBinding,
            binder, CallingConventions.Any, binder.Types, binder.Modifiers));
        binder.Types = new[] { typeof(string) };
        binder.Show(module.GetMethod("pick", flags | BindingFlags.IgnoreCase | BindingFlags.ExactBinding,
            binder, CallingConventions.Any, binder.Types, binder.Modifiers));
    }

    public static void Framework()
    {
        var binder = Prepare(new[] { typeof(Guid) });
        binder.Show(typeof(string).GetMethod("Substring", Public, binder, binder.Types!, binder.Modifiers));
        binder.Show(typeof(string).GetProperty("Chars", Public, binder, null, binder.Types!, binder.Modifiers));
        binder.Show(typeof(int[,]).GetMethod("Get", Public, binder, new[] { typeof(Guid), typeof(Guid) }, null));
        binder.Types = new[] { typeof(Guid), typeof(Guid) };
        binder.Show(typeof(int[,]).GetConstructor(Public, binder, binder.Types, binder.Modifiers));
        binder.Types = Type.EmptyTypes;
        binder.Show(typeof(object).GetConstructor(Public, binder, binder.Types, binder.Modifiers));
    }

    public static void Exceptions()
    {
        var binder = Prepare(new[] { typeof(int) });
        binder.Failure = new InvalidOperationException("selector");
        try { typeof(Target).GetMethod("Pick", Public, binder, binder.Types!, binder.Modifiers); }
        catch (InvalidOperationException exception) { Console.WriteLine(ReferenceEquals(exception, binder.Failure)); }
        try { typeof(Target).GetProperty("Item", Public, binder, null, new Type[] { null! }, null); }
        catch (ArgumentNullException) { Console.WriteLine("null-entry"); }
        catch (InvalidOperationException exception) { Console.WriteLine(exception.Message); }
        try { typeof(Target).GetMethod("Pick", -1, Public, binder, binder.Types!, null); }
        catch (ArgumentOutOfRangeException) { Console.WriteLine("negative-arity"); }
        try { typeof(Target).GetMethod("Pick", Public, binder, null!, null); }
        catch (ArgumentNullException) { Console.WriteLine("null-types"); }
    }

    public static void Restricted()
    {
        var binder = Prepare(new[] { typeof(string) });
        var method = typeof(Environment).GetMethod("ExpandEnvironmentVariables", BindingFlags.Public | BindingFlags.Static,
            binder, binder.Types!, binder.Modifiers);
        binder.Show(method);
        method!.Invoke(null, new object[] { "WindEngine.BinderLookup.Probe" });
        Console.WriteLine("invoked");
    }

    public static void DefaultLookup()
    {
        var type = typeof(DefaultTarget);
        var supplied = new[] { typeof(short) };
        var two = new[] { typeof(short), typeof(short) };
        var binder = Type.DefaultBinder;

        ShowParameter(type.GetMethod("Wide", supplied));
        ShowParameter(type.GetMethod("Wide", Public, null, supplied, null));
        ShowParameter(type.GetMethod("Wide", Public, binder, supplied, null));
        Console.WriteLine(type.GetMethod("Wide", supplied)?.DeclaringType?.Name);
        ShowParameter(type.GetMethod("Wide", Public | BindingFlags.ExactBinding, binder, supplied, null));
        ExpectAmbiguity(() => type.GetMethod("Ambiguous", two));
        ExpectAmbiguity(() => type.GetMethod("Ambiguous", Public, binder, two, null));

        ShowParameter(type.GetConstructor(supplied));
        ShowParameter(type.GetConstructor(Public, null, supplied, null));
        ShowParameter(type.GetConstructor(Public, binder, supplied, null));
        ShowParameter(type.GetConstructor(Public | BindingFlags.ExactBinding, binder, supplied, null));
        ExpectAmbiguity(() => type.GetConstructor(two));
        ExpectAmbiguity(() => type.GetConstructor(Public, binder, two, null));

        ShowIndexer(type.GetProperty("Item", typeof(int), supplied));
        ShowIndexer(type.GetProperty("Item", Public, null, typeof(int), supplied, null));
        ShowIndexer(type.GetProperty("Item", Public, binder, typeof(int), supplied, null));
        ShowIndexer(type.GetProperty("Item", Public | BindingFlags.ExactBinding, binder, typeof(int), supplied, null));
        ExpectAmbiguity(() => type.GetProperty("Item", typeof(int), two));
        ExpectAmbiguity(() => type.GetProperty("Item", Public, binder, typeof(int), two, null));

        const BindingFlags globals = BindingFlags.Public | BindingFlags.Static;
        var module = typeof(GlobalsMarker).Module;
        ShowParameter(module.GetMethod("Wide", supplied));
        ShowParameter(module.GetMethod("Wide", globals, null, CallingConventions.Any, supplied, null));
        ShowParameter(module.GetMethod("Wide", globals, binder, CallingConventions.Any, supplied, null));
        ShowParameter(module.GetMethod("Wide", globals | BindingFlags.ExactBinding, binder, CallingConventions.Any, supplied, null));
        ExpectAmbiguity(() => module.GetMethod("Ambiguous", two));
        ExpectAmbiguity(() => module.GetMethod("Ambiguous", globals, binder, CallingConventions.Any, two, null));

        ShowParameter(typeof(string).GetMethod("Substring", supplied));
        ShowIndexer(typeof(string).GetProperty("Chars", typeof(char), supplied));
        ShowParameter(typeof(int[,]).GetMethod("Get", two));
        ShowParameter(typeof(int[,]).GetConstructor(two));
        Console.WriteLine(typeof(object).GetConstructor(Type.EmptyTypes)?.Name);
    }

    private static void ShowParameter(MethodBase? member) =>
        Console.WriteLine(member?.GetParameters()[0].ParameterType.Name ?? "null");

    private static void ShowIndexer(PropertyInfo? member) =>
        Console.WriteLine(member?.GetIndexParameters()[0].ParameterType.Name ?? "null");

    private static void ExpectAmbiguity(Action call)
    {
        try { call(); Console.WriteLine("unique"); }
        catch (AmbiguousMatchException) { Console.WriteLine("ambiguous"); }
    }

    private sealed class Selector : Binder
    {
        public Type[]? Types;
        public Type? ReturnType;
        public ParameterModifier[]? Modifiers;
        public MemberInfo? Last;
        public MemberInfo? Override;
        public bool ReturnNull;
        public Exception? Failure;

        public void Show(MemberInfo? member)
        {
            Console.WriteLine(member?.Name ?? "null");
            Console.WriteLine(Last != null && ReferenceEquals(member, Last));
            Last = null;
        }

        public override MethodBase? SelectMethod(BindingFlags bindingAttr, MethodBase[] match, Type[] types,
            ParameterModifier[]? modifiers)
        {
            Console.WriteLine((int)bindingAttr);
            Console.WriteLine(ReferenceEquals(types, Types));
            ShowCandidates(match, modifiers);
            foreach (var method in match)
            {
                var parameters = method.GetParameters();
                Console.WriteLine(parameters.Length == 0 ? "-" : parameters[0].ParameterType.Name);
                Console.WriteLine(method.DeclaringType?.Name ?? "-");
            }
            if (Failure != null) throw Failure;
            return (MethodBase?) (Last = ReturnNull ? null : Override ?? match[match.Length - 1]);
        }

        public override PropertyInfo? SelectProperty(BindingFlags bindingAttr, PropertyInfo[] match, Type? returnType,
            Type[]? indexes, ParameterModifier[]? modifiers)
        {
            Console.WriteLine((int)bindingAttr);
            Console.WriteLine(ReferenceEquals(indexes, Types));
            Console.WriteLine(ReferenceEquals(returnType, ReturnType));
            ShowCandidates(match, modifiers);
            foreach (var property in match)
            {
                var parameters = property.GetIndexParameters();
                Console.WriteLine(parameters.Length == 0 ? "-" : parameters[0].ParameterType.Name);
                Console.WriteLine(property.PropertyType.Name);
            }
            if (Failure != null) throw Failure;
            return (PropertyInfo?) (Last = ReturnNull ? null : Override ?? match[match.Length - 1]);
        }

        private void ShowCandidates(MemberInfo[] match, ParameterModifier[]? modifiers)
        {
            Console.WriteLine(match.GetType().GetElementType()?.Name);
            Console.WriteLine(match.Length);
            Console.WriteLine(ReferenceEquals(modifiers, Modifiers));
        }

        public override MethodBase BindToMethod(BindingFlags bindingAttr, MethodBase[] match, ref object?[] args,
            ParameterModifier[]? modifiers, CultureInfo? culture, string[]? names, out object? state) => throw new NotSupportedException();
        public override FieldInfo BindToField(BindingFlags bindingAttr, FieldInfo[] match, object value, CultureInfo? culture) =>
            throw new NotSupportedException();
        public override object ChangeType(object value, Type type, CultureInfo? culture) => throw new NotSupportedException();
        public override void ReorderArgumentArray(ref object?[] args, object state) => throw new NotSupportedException();
    }

    public class Base
    {
        public void Pick(int value) { }
        public void Pick(decimal value) { }
        public void HiddenZero() { }
        public int Mixed => 1;
    }

    public class Target : Base
    {
        public Target() { }
        public Target(int value) { }
        public Target(string value) { }
        static Target() { }
        public new void Pick(int value) { }
        public void Pick(string value) { }
        public void Pick<T>(Guid value) { }
        public void Pick(Guid first, Guid second) { }
        private static void Private(Guid value) { }
        public void Zero() { }
        public new void HiddenZero() { }
        public void Optional(int value = 0, string label = "") { }
        public string Label => "";
        public new string Mixed => "";
        public int this[int value] => 0;
        public int this[string value] => 0;
        public int this[object first, object second] => 0;
    }

    public class DefaultBase
    {
        public void Wide(int value) { }
    }

    public class DefaultTarget : DefaultBase
    {
        public DefaultTarget(int value) { }
        public DefaultTarget(long value) { }
        public DefaultTarget(object value) { }
        public DefaultTarget(int first, long second) { }
        public DefaultTarget(long first, int second) { }
        public new void Wide(int value) { }
        public void Wide(long value) { }
        public void Wide(object value) { }
        public void Ambiguous(int first, long second) { }
        public void Ambiguous(long first, int second) { }
        public int this[int value] => 0;
        public int this[long value] => 0;
        public int this[object value] => 0;
        public int this[int first, long second] => 0;
        public int this[long first, int second] => 0;
    }
}
