using System.Globalization;
using System.Reflection;

public static class BinderConversionCases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Methods): Methods(); break;
            case nameof(RefArguments): RefArguments(); break;
            case nameof(Exceptions): Exceptions(); break;
            case nameof(Constructors): Constructors(); break;
            case nameof(Fields): Fields(); break;
            case nameof(Properties): Properties(); break;
            case nameof(ArrayMembers): ArrayMembers(); break;
            case nameof(DirectOverloads): DirectOverloads(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void Methods()
    {
        var method = typeof(Sample).GetMethod(nameof(Sample.Combine))!;
        var binder = new ConversionBinder();
        var culture = CultureInfo.InvariantCulture;
        object?[] args = ["int", (short)4, null];
        Print(method.Invoke(null, BindingFlags.Default, binder, args, culture));
        Print(args[0]);
        Print(ReferenceEquals(args[0], binder.LastValue));
        Print(args[1]?.GetType().Name);
        Print(args[2]);

        args = ["short", "long", 3];
        Print(method.Invoke(null, BindingFlags.SuppressChangeType, binder, args, null));
        Print(args[0]);
        Print(args[1]);

        args = ["null", 4L, 3];
        Print(method.Invoke(null, BindingFlags.Default, binder, args, null));
        Print(args[0]);

        Print(method.Invoke(null, BindingFlags.ExactBinding, binder, [(byte)1, (short)2, null], null));
        Reject(method, binder, BindingFlags.ExactBinding);
        Reject(method, Type.DefaultBinder, BindingFlags.Default);

        var optional = typeof(Sample).GetMethod(nameof(Sample.Optional))!;
        args = [Type.Missing];
        Print(optional.Invoke(null, BindingFlags.Default, binder, args, null));
        Print(args[0]);

        var receiveTag = typeof(Sample).GetMethod(nameof(Sample.ReceiveTag))!;
        args = ["tag"];
        Print(receiveTag.Invoke(null, BindingFlags.Default, binder, args, null));
        Print(args[0]?.GetType().Name);

        string[] covariant = ["int", "long", "int"];
        try { method.Invoke(null, BindingFlags.Default, binder, covariant, null); }
        catch (ArrayTypeMismatchException) { Print("covariant copy-back rejected"); }
        Print(covariant[0]);
        Print(binder.Calls);
    }

    public static void RefArguments()
    {
        var method = typeof(Sample).GetMethod(nameof(Sample.Advance))!;
        var binder = new ConversionBinder();
        object?[] args = ["int", "int", "ref"];
        Print(method.Invoke(null, BindingFlags.Default, binder, args, null));
        Print(args[0]);
        Print(args[1]);
        Print(args[2]);

        args = ["short", "int", null];
        try { method.Invoke(null, BindingFlags.Default, binder, args, null); }
        catch (ArgumentException) { Print("ref rejected"); }
        Print(args[0]);
    }

    public static void Exceptions()
    {
        var method = typeof(Sample).GetMethod(nameof(Sample.Combine))!;
        var binder = new ConversionBinder();
        object?[] args = ["int", "bad", 3];
        try { method.Invoke(null, BindingFlags.Default, binder, args, null); }
        catch (ArgumentException) { Print("argument rejected"); }
        Print(args[0]);
        args[1] = "throw";
        try { method.Invoke(null, BindingFlags.Default, binder, args, null); }
        catch (FormatException e) { Print(e.Message); }
        Print(args[0]);

        var fails = typeof(Sample).GetMethod(nameof(Sample.Fail))!;
        args = ["int", "int"];
        try { fails.Invoke(null, BindingFlags.Default, binder, args, null); }
        catch (TargetInvocationException e) { Print(e.InnerException!.Message); }
        Print(args[0]);
        Print(args[1]);
        try { fails.Invoke(null, BindingFlags.DoNotWrapExceptions, binder, args, null); }
        catch (InvalidOperationException e) { Print(e.Message); }
        Print(args[0]);
        Print(args[1]);

        var instance = typeof(Sample).GetMethod(nameof(Sample.Read))!;
        try { instance.Invoke(null, BindingFlags.Default, binder, ["int"], null); }
        catch (TargetException) { Print("target rejected"); }
        try { instance.Invoke(new Sample(0), BindingFlags.Default, binder, [], null); }
        catch (TargetParameterCountException) { Print("count rejected"); }
        Print(binder.Calls);
    }

    public static void Constructors()
    {
        var constructor = typeof(Sample).GetConstructor([typeof(int)])!;
        var binder = new ConversionBinder();
        object?[] args = ["int"];
        var instance = (Sample)constructor.Invoke(BindingFlags.Default, binder, args, CultureInfo.InvariantCulture);
        Print(instance.Number);
        Print(args[0]);

        args[0] = "short";
        Print(constructor.Invoke(instance, BindingFlags.Default, binder, args, null));
        Print(instance.Number);
        Print(args[0]);

        args[0] = "fail";
        try { constructor.Invoke(BindingFlags.Default, binder, args, null); }
        catch (TargetInvocationException e) { Print(e.InnerException!.Message); }
        Print(args[0]);
    }

    public static void Fields()
    {
        var instance = new Sample(0);
        var field = typeof(Sample).GetField(nameof(Sample.Number))!;
        var binder = new ConversionBinder();
        field.SetValue(instance, "int", BindingFlags.Default, binder, CultureInfo.InvariantCulture);
        Print(field.GetValue(instance));
        field.SetValue(instance, (short)3, BindingFlags.ExactBinding, binder, CultureInfo.InvariantCulture);
        Print(instance.Number);
        try { field.SetValue(instance, "bad", BindingFlags.Default, binder, null); }
        catch (ArgumentException) { Print("field rejected"); }
        try { field.SetValue(instance, "int", BindingFlags.ExactBinding, binder, null); }
        catch (ArgumentException) { Print("field exact"); }
        try { field.SetValue(new object(), "int", BindingFlags.Default, binder, null); }
        catch (ArgumentException) { Print("field target rejected"); }
        field.SetValue(instance, "null", BindingFlags.Default, binder, null);
        Print(instance.Number);
    }

    public static void Properties()
    {
        var instance = new Sample(5);
        var binder = new ConversionBinder();
        var prop = typeof(Sample).GetProperty("Item")!;
        object?[] index = ["int"];
        Print(prop.GetValue(instance, BindingFlags.Default, binder, index, CultureInfo.InvariantCulture));
        Print(index[0]);

        index[0] = "int";
        prop.SetValue(instance, "int", BindingFlags.Default, binder, index, CultureInfo.InvariantCulture);
        Print(instance.Number);
        Print(index[0]);

        var number = typeof(Sample).GetProperty(nameof(Sample.Value))!;
        number.SetValue(instance, "int", BindingFlags.Default, binder, null, CultureInfo.InvariantCulture);
        Print(number.GetValue(instance));
        try { prop.GetValue(instance, BindingFlags.DoNotWrapExceptions, binder, ["fail"], null); }
        catch (InvalidOperationException e) { Print(e.Message); }
        try { prop.GetValue(instance, BindingFlags.ExactBinding, binder, ["int"], null); }
        catch (ArgumentException) { Print("property exact"); }
    }

    public static void ArrayMembers()
    {
        var binder = new ConversionBinder();
        var type = typeof(int[,]);
        var ctor = type.GetConstructor([typeof(int), typeof(int)])!;
        object?[] args = ["int", 4];
        var array = (int[,])ctor.Invoke(BindingFlags.Default, binder, args, CultureInfo.InvariantCulture);
        Print(args[0]);
        array[0, 3] = 12;
        var get = type.GetMethod("Get")!;
        args = [0, "short"];
        Print(get.Invoke(array, BindingFlags.Default, binder, args, null));
        Print(args[1]);
    }

    public static void DirectOverloads()
    {
        var type = typeof(Sample);
        var ctor = type.GetConstructor([typeof(int)])!;
        var instance = (Sample)ctor.Invoke(BindingFlags.Default, null, [2], null);
        var read = type.GetMethod(nameof(Sample.Read))!;
        Print(read.Invoke(instance, BindingFlags.Default, null, [3], null));
        type.GetField(nameof(Sample.Number))!.SetValue(instance, 4, BindingFlags.Default, null, null);
        var property = type.GetProperty("Item")!;
        Print(property.GetValue(instance, BindingFlags.Default, null, [1], null));
        property.SetValue(instance, 7, BindingFlags.Default, null, [2], null);
        Print(instance.Number);
    }

    private static void Reject(MethodInfo method, Binder binder, BindingFlags flags)
    {
        try { method.Invoke(null, flags, binder, ["int", 4L, 3], null); }
        catch (ArgumentException) { Print("binding rejected"); }
    }

    private static void Print(object? value) => Console.WriteLine(value ?? "null");

    public sealed class Sample
    {
        public int Number;
        public Sample(int value)
        {
            if (value == -1) { throw new InvalidOperationException("constructor failed"); }
            Number = value;
        }

        public static long Combine(int a, long b, int c) => a + b + c;
        public static int Optional(int value = 17) => value;
        public static string ReceiveTag(Tag value) => value.GetType().Name;
        public int Read(int delta) => Number + delta;
        public static int Advance(ref int value, out int output, ref object? reference)
        {
            output = value * 2;
            value++;
            reference = reference == null ? "empty" : "object";
            return output;
        }

        public static void Fail(ref int value, int converted)
        {
            value += converted;
            throw new InvalidOperationException("target failed");
        }

        public int Value { get => Number; set => Number = value; }
        public int this[int index]
        {
            get => index < 0 ? throw new InvalidOperationException("getter failed") : Number + index;
            set => Number = value * index;
        }
    }

    public class Tag { }

    public sealed class SpecialTag : Tag { }
}

internal sealed class ConversionBinder : Binder
{
    internal int Calls { get; private set; }
    internal object? LastValue { get; private set; }

    public override object ChangeType(object value, Type type, CultureInfo? culture)
    {
        Calls++;
        if (type == typeof(int) && !ReferenceEquals(type, typeof(int)))
        {
            throw new InvalidOperationException("Target type has different reference identity");
        }
        Console.WriteLine("convert " + value + " to " + type.FullName + (culture == null ? " no culture" : " with culture"));
        return (LastValue = (string)value switch
        {
            "int" => 7,
            "long" => 9L,
            "short" => (short)3,
            "fail" => -1,
            "ref" => new object(),
            "tag" => new BinderConversionCases.SpecialTag(),
            "null" => null!,
            "throw" => throw new FormatException("binder failed"),
            _ => new object()
        })!;
    }

    public override FieldInfo BindToField(BindingFlags flags, FieldInfo[] matches, object value, CultureInfo? culture) =>
        throw new InvalidOperationException(nameof(BindToField));

    public override MethodBase BindToMethod(BindingFlags flags, MethodBase[] matches, ref object?[] args,
        ParameterModifier[]? modifiers, CultureInfo? culture, string[]? names, out object? state) =>
        throw new InvalidOperationException(nameof(BindToMethod));

    public override void ReorderArgumentArray(ref object?[] args, object state) =>
        throw new InvalidOperationException(nameof(ReorderArgumentArray));

    public override MethodBase? SelectMethod(BindingFlags flags, MethodBase[] matches, Type[] types, ParameterModifier[]? modifiers) =>
        throw new InvalidOperationException(nameof(SelectMethod));

    public override PropertyInfo? SelectProperty(BindingFlags flags, PropertyInfo[] matches, Type? returnType,
        Type[]? indexes, ParameterModifier[]? modifiers) => throw new InvalidOperationException(nameof(SelectProperty));
}
