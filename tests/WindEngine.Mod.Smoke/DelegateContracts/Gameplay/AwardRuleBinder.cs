using System.Globalization;
using System.Reflection;

internal sealed class AwardRuleBinder : Binder
{
    public int Candidates { get; private set; }

    public override MethodBase? SelectMethod(BindingFlags flags, MethodBase[] match, Type[] types, ParameterModifier[]? modifiers)
    {
        Candidates = match.Length;
        return Type.DefaultBinder.SelectMethod(flags, match, types, modifiers);
    }

    public override object ChangeType(object value, Type type, CultureInfo? culture) => throw new NotSupportedException();
    public override MethodBase BindToMethod(BindingFlags flags, MethodBase[] match, ref object?[] args,
        ParameterModifier[]? modifiers, CultureInfo? culture, string[]? names, out object? state) => throw new NotSupportedException();
    public override FieldInfo BindToField(BindingFlags flags, FieldInfo[] match, object value, CultureInfo? culture) => throw new NotSupportedException();
    public override PropertyInfo? SelectProperty(BindingFlags flags, PropertyInfo[] match, Type? returnType,
        Type[]? indexes, ParameterModifier[]? modifiers) => throw new NotSupportedException();
    public override void ReorderArgumentArray(ref object?[] args, object state) => throw new NotSupportedException();
}
