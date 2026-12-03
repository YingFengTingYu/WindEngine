using System.Reflection;

public static class DefaultBinderCases
{
    public class Base
    {
        public long Value = 20;
        public string Same(int value) => "base";
    }

    public sealed class Target : Base
    {
        public new int Value = 30;
        public new string Same(int value) => "derived";
        public string Pick(int value) => "int";
        public string Pick(long value) => "long";
        public string Pick(object value) => "object";
        public string Pair(ref int first, ref int second)
        {
            first += 10;
            second += 100;
            return first + ":" + second;
        }
        public string Optional(int first, int bonus = 7) => first + ":" + bonus;
        public string Collect(params int[] values) => values.Length + ":" + values[0] + ":" + values[1];
        public string this[int value] => "int" + value;
        public string this[long value] => "long" + value;
    }

    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.Instance;
    private static readonly Type TargetType = typeof(Target);

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Identity): Identity(); break;
            case nameof(MethodChoices): MethodChoices(); break;
            case nameof(BindValues): BindValues(); break;
            case nameof(OptionalValues): OptionalValues(); break;
            case nameof(ParamArrayChoices): ParamArrayChoices(); break;
            case nameof(BindNamedValues): BindNamedValues(); break;
            case nameof(FieldChoices): FieldChoices(); break;
            case nameof(PropertyChoices): PropertyChoices(); break;
            default: throw new ArgumentException(nameof(args));
        }
    }

    public static void Identity()
    {
        var binder = Type.DefaultBinder;
        Console.WriteLine("identity=" + ReferenceEquals(binder, Type.DefaultBinder));
        Console.WriteLine("type=" + binder.GetType().FullName);
        Console.WriteLine("base=" + binder.GetType().BaseType!.FullName);
        Console.WriteLine("string=" + binder.ToString());
        Console.WriteLine("instance=" + typeof(Binder).IsInstanceOfType(binder));
        try { binder.ChangeType("5", typeof(int), null); }
        catch (NotSupportedException) { Console.WriteLine("change=NotSupportedException"); }
    }

    public static void MethodChoices()
    {
        var binder = Type.DefaultBinder;
        MethodBase[] picks =
        [
            TargetType.GetMethod(nameof(Target.Pick), [typeof(long)])!,
            TargetType.GetMethod(nameof(Target.Pick), [typeof(object)])!,
            TargetType.GetMethod(nameof(Target.Pick), [typeof(int)])!
        ];
        var selected = binder.SelectMethod(0, picks, [typeof(short)], null)!;
        Console.WriteLine("widen=" + selected.GetParameters()[0].ParameterType.Name);
        selected = binder.SelectMethod(BindingFlags.ExactBinding, picks, [typeof(short)], null)!;
        Console.WriteLine("direct-exact-flag=" + selected.GetParameters()[0].ParameterType.Name);
        selected = binder.SelectMethod(0, picks, [typeof(string)], null)!;
        Console.WriteLine("assignable=" + selected.GetParameters()[0].ParameterType.Name);
        Console.WriteLine("miss=" + (binder.SelectMethod(0, [picks[0]], [typeof(string)], null) == null));
        MethodBase[] same =
        [
            typeof(Base).GetMethod(nameof(Base.Same))!,
            TargetType.GetMethod(nameof(Target.Same), Instance | BindingFlags.DeclaredOnly)!
        ];
        Console.WriteLine("derived=" + binder.SelectMethod(0, same, [typeof(int)], null)!.DeclaringType!.Name);
        try { binder.SelectMethod(0, [picks[0], picks[0]], [typeof(int)], null); }
        catch (AmbiguousMatchException) { Console.WriteLine("ambiguous=AmbiguousMatchException"); }
        try { binder.SelectMethod(0, [], Type.EmptyTypes, null); }
        catch (ArgumentException error) { Console.WriteLine("empty=" + error.ParamName); }
    }

    public static void BindValues()
    {
        var binder = Type.DefaultBinder;
        var picks = new MethodBase[]
        {
            TargetType.GetMethod(nameof(Target.Pick), [typeof(long)])!,
            TargetType.GetMethod(nameof(Target.Pick), [typeof(int)])!
        };
        object?[] values = [(short)5];
        MethodBase selected = binder.BindToMethod(0, picks, ref values, null, null, null, out object? state);
        Console.WriteLine("widen=" + values[0]!.GetType().Name + ":" + selected.GetParameters()[0].ParameterType.Name + ":" + (state == null));
        values = ["no"];
        try { binder.BindToMethod(0, picks, ref values, null, null, null, out _); }
        catch (MissingMethodException) { Console.WriteLine("miss=MissingMethodException"); }
    }

    public static void OptionalValues()
    {
        var binder = Type.DefaultBinder;
        object?[] values = [3];
        var selected = binder.BindToMethod(0, [TargetType.GetMethod(nameof(Target.Optional))!],
            ref values, null, null, null, out _);
        Console.WriteLine("optional=" + values.Length + ":" + selected.Invoke(new Target(), values));
    }

    public static void ParamArrayChoices()
    {
        var binder = Type.DefaultBinder;
        var candidates = new MethodBase[] { TargetType.GetMethod(nameof(Target.Collect))! };
        object?[] values = [4, 6];
        var selected = binder.BindToMethod(0, candidates, ref values, null, null, null, out _);
        Console.WriteLine("params=" + values[0]!.GetType().FullName + ":" + selected.Invoke(new Target(), values));
        values = [(short)4, 6];
        try { binder.BindToMethod(0, candidates, ref values, null, null, null, out _); }
        catch (InvalidCastException) { Console.WriteLine("params-unbox=InvalidCastException"); }
    }

    public static void BindNamedValues()
    {
        var binder = Type.DefaultBinder;
        object?[] values = [2, 1];
        var same = values;
        var selected = binder.BindToMethod(0, [TargetType.GetMethod(nameof(Target.Pair))!],
            ref values, null, null, ["second", "first"], out object? state);
        Console.WriteLine("bound=" + values[0] + ":" + values[1] + ":" + ReferenceEquals(same, values));
        Console.WriteLine("invoked=" + selected.Invoke(new Target(), values));
        binder.ReorderArgumentArray(ref values, state!);
        Console.WriteLine("reordered=" + values[0] + ":" + values[1] + ":" + ReferenceEquals(same, values));
        try { binder.ReorderArgumentArray(ref values, new object()); }
        catch (InvalidCastException) { Console.WriteLine("invalid-state=InvalidCastException"); }
    }

    public static void FieldChoices()
    {
        var binder = Type.DefaultBinder;
        FieldInfo[] fields =
        [
            typeof(Base).GetField(nameof(Base.Value))!,
            TargetType.GetField(nameof(Target.Value), Instance | BindingFlags.DeclaredOnly)!
        ];
        Console.WriteLine("read=" + binder.BindToField(BindingFlags.GetField, fields, null!, null).FieldType.Name);
        Console.WriteLine("write=" + binder.BindToField(BindingFlags.SetField, fields, (byte)3, null).FieldType.Name);
        Console.WriteLine("wide=" + binder.BindToField(BindingFlags.SetField, fields, 3L, null).FieldType.Name);
        try { binder.BindToField(BindingFlags.SetField, fields, "bad", null); }
        catch (MissingFieldException) { Console.WriteLine("miss=MissingFieldException"); }
    }

    public static void PropertyChoices()
    {
        var binder = Type.DefaultBinder;
        PropertyInfo[] properties = TargetType.GetProperties(Instance | BindingFlags.DeclaredOnly);
        var picked = binder.SelectProperty(0, properties, typeof(string), [typeof(short)], null)!;
        Console.WriteLine("index=" + picked.GetIndexParameters()[0].ParameterType.Name);
        Console.WriteLine("wrong-return=" + (binder.SelectProperty(0, properties, typeof(int), null, null) == null));
        try { binder.SelectProperty(0, properties, null, null, null); }
        catch (AmbiguousMatchException) { Console.WriteLine("ambiguous=AmbiguousMatchException"); }
    }
}
