using System.Globalization;
using System.Reflection;

public static class ModifierCases
{
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Values): Values(); break;
            case nameof(Defaults): Defaults(); break;
            case nameof(Selection): Selection(); break;
            case nameof(Invocation): Invocation(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void Values()
    {
        var modifier = new ParameterModifier(2);
        Check(!modifier[0] && !modifier[1], "initial flags");

        var copy = Copy(modifier);
        var elements = new[] { modifier };
        object firstBox = modifier;
        object secondBox = modifier;
        Check(!ReferenceEquals(firstBox, secondBox) && firstBox.Equals(secondBox), "box equality and identity");
        Check(firstBox.GetType() == typeof(ParameterModifier) && firstBox.GetType().IsValueType, "boxed type");

        copy[0] = true;
        elements[0][1] = true;
        var unboxed = (ParameterModifier)firstBox;
        Check(modifier[0] && modifier[1] && unboxed[0] && unboxed[1], "shared flags");
        unboxed[1] = false;
        Check(!copy[1] && !elements[0][1], "unboxed copy shares flags");

        elements[0] = new ParameterModifier(2);
        Check(!elements[0][0] && modifier[0] && !firstBox.Equals(elements[0]), "array replacement");
        Console.WriteLine("value copies share flags and preserve box identity");
    }

    public static void Defaults()
    {
        CheckDefault(default);
        CheckDefault(new ParameterModifier());
        CheckDefault((new ParameterModifier[1])[0]);
        CheckDefault(Activator.CreateInstance<ParameterModifier>());
        CheckDefault((ParameterModifier)Activator.CreateInstance(typeof(ParameterModifier))!);

        bool invalidCount = false;
        try { _ = new ParameterModifier(0); }
        catch (ArgumentException error) { invalidCount = error.GetType() == typeof(ArgumentException); }
        Check(invalidCount, "zero parameter count");
        invalidCount = false;
        try { _ = new ParameterModifier(-1); }
        catch (ArgumentException error) { invalidCount = error.GetType() == typeof(ArgumentException); }
        Check(invalidCount, "negative parameter count");

        var modifier = new ParameterModifier(1);
        bool outOfRange = false;
        try { _ = modifier[-1]; }
        catch (IndexOutOfRangeException) { outOfRange = true; }
        Check(outOfRange, "negative index");
        outOfRange = false;
        try { modifier[1] = true; }
        catch (IndexOutOfRangeException) { outOfRange = true; }
        Check(outOfRange, "index at length");
        Console.WriteLine("default and invalid modifier operations throw CLR exceptions");
    }

    public static void Selection()
    {
        var modifier = new ParameterModifier(1);
        modifier[0] = true;
        var modifiers = new[] { modifier };
        var types = new[] { typeof(int) };
        var binder = new ModifierBinder(modifiers, types);

        var defaultSelection = typeof(Target).GetMethod(nameof(Target.Update), PublicInstance, null, types, modifiers);
        Check(defaultSelection?.GetParameters()[0].ParameterType == typeof(int) && modifier[0], "default binder ignores flags");
        var selected = typeof(Target).GetMethod(nameof(Target.Update), PublicInstance, binder, types, modifiers);
        Check(selected?.GetParameters()[0].ParameterType.IsByRef == true && !modifier[0], "method by-ref flag");

        var property = typeof(Target).GetProperty("Item", PublicInstance, binder, typeof(int), types, modifiers);
        Check(property?.GetIndexParameters()[0].ParameterType == typeof(int) && modifier[0], "property flag mutation");
        Console.WriteLine("binder receives original modifiers and can mutate shared flags");
    }

    public static void Invocation()
    {
        var modifier = new ParameterModifier(1);
        modifier[0] = true;
        var modifiers = new[] { modifier };
        var binder = new ModifierBinder(modifiers, Type.EmptyTypes);
        object?[] arguments = [4];

        typeof(Target).InvokeMember(nameof(Target.Update), PublicInstance | BindingFlags.InvokeMethod, binder, new Target(),
            arguments, modifiers, CultureInfo.InvariantCulture, null);
        Check((int)arguments[0]! == 5 && !modifier[0], "by-ref invocation updates arguments and flags");
        Console.WriteLine("invocation binder receives original modifiers and selects a by-ref method");
    }

    private static T Copy<T>(T value) => value;

    private static void CheckDefault(ParameterModifier modifier)
    {
        bool missing = false;
        try { _ = modifier[0]; }
        catch (NullReferenceException) { missing = true; }
        Check(missing, "default flag read");
        missing = false;
        try { modifier[0] = true; }
        catch (NullReferenceException) { missing = true; }
        Check(missing, "default flag write");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public sealed class Target
    {
        public void Update(int value) { }
        public void Update(ref int value) => value++;
        public int this[int index] => index;
        public int this[string index] => index.Length;
    }

    private sealed class ModifierBinder(ParameterModifier[] expectedModifiers, Type[] expectedTypes) : Binder
    {
        public override MethodBase? SelectMethod(BindingFlags bindingAttr, MethodBase[] match, Type[] types,
            ParameterModifier[]? modifiers)
        {
            Check(ReferenceEquals(types, expectedTypes), "method callback type array identity");
            return SelectByFlag(match, modifiers);
        }

        public override PropertyInfo? SelectProperty(BindingFlags bindingAttr, PropertyInfo[] match, Type? returnType,
            Type[]? indexes, ParameterModifier[]? modifiers)
        {
            Check(ReferenceEquals(modifiers, expectedModifiers) && ReferenceEquals(indexes, expectedTypes), "property callback argument identity");
            Check(!modifiers![0][0], "method callback mutation visible");
            modifiers[0][0] = true;
            foreach (var property in match)
            {
                if (property.GetIndexParameters()[0].ParameterType == indexes![0]) return property;
            }
            return null;
        }

        public override MethodBase BindToMethod(BindingFlags bindingAttr, MethodBase[] match, ref object?[] args,
            ParameterModifier[]? modifiers, CultureInfo? culture, string[]? names, out object? state)
        {
            state = null;
            return SelectByFlag(match, modifiers) ?? throw new MissingMethodException();
        }

        private MethodBase? SelectByFlag(MethodBase[] match, ParameterModifier[]? modifiers)
        {
            Check(ReferenceEquals(modifiers, expectedModifiers), "method callback modifier array identity");
            var modifier = modifiers![0];
            var byRef = modifier[0];
            modifier[0] = false;
            foreach (var method in match)
            {
                if (method.GetParameters()[0].ParameterType.IsByRef == byRef) return method;
            }
            return null;
        }

        public override FieldInfo BindToField(BindingFlags bindingAttr, FieldInfo[] match, object value, CultureInfo? culture) =>
            throw new NotSupportedException();

        public override object ChangeType(object value, Type type, CultureInfo? culture) => throw new NotSupportedException();

        public override void ReorderArgumentArray(ref object?[] args, object state) => throw new NotSupportedException();
    }
}
