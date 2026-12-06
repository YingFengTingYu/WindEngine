using System.Reflection;
using System.Runtime.InteropServices;
using System.Linq.Expressions;
using Microsoft.CSharp.RuntimeBinder;

public static partial class ExpressionProbe
{
    public sealed class FieldScore(int value)
    {
        public int Score = value;

        public int Award([MarshalAs(UnmanagedType.I4)] int amount) => Score + amount;
    }

    public sealed class PropertyScore(int value)
    {
        public int Score { get; set; } = value;

        public int Award(int amount) => Score - amount;
    }

    private static object ReadCSharpScore(dynamic target) => target.Score;

    private static void WriteCSharpScore(dynamic target, int points) => target.Score = points;

    private static object AwardCSharpScore(dynamic target, int amount) => target.Award(amount);

    public static void CSharpDynamicMemberAccess()
    {
        var field = new FieldScore(12);
        var property = new PropertyScore(40);
        Console.WriteLine($"read={ReadCSharpScore(field)}/{ReadCSharpScore(property)}/{ReadCSharpScore(field)}");
        WriteCSharpScore(property, 50);
        WriteCSharpScore(field, 15);
        WriteCSharpScore(property, 55);
        Console.WriteLine($"write={ReadCSharpScore(field)}/{ReadCSharpScore(property)}");
    }

    public static void CSharpDynamicMemberInvoke()
    {
        var field = new FieldScore(6);
        var property = new PropertyScore(50);
        Console.WriteLine($"invoke={AwardCSharpScore(field, 3)}/{AwardCSharpScore(property, 7)}/{AwardCSharpScore(field, 9)}");
    }

    public static void CSharpDynamicInaccessibleMember()
    {
        try
        {
            _ = ReadCSharpScore(new PrivateScore());
            throw new InvalidOperationException("The binder read a private property.");
        }
        catch (RuntimeBinderException)
        {
            Console.WriteLine("private=denied");
        }

        Console.WriteLine($"rebound={ReadCSharpScore(new FieldScore(9))}");
    }

    public static void MarshalAsParameterValue()
    {
        var attributed = typeof(FieldScore).GetMethod(nameof(FieldScore.Award))!.GetParameters()[0];
        var plain = typeof(PropertyScore).GetMethod(nameof(PropertyScore.Award))!.GetParameters()[0];
        var marshal = attributed.GetCustomAttribute<MarshalAsAttribute>()!;
        Console.WriteLine($"marshal={(int)marshal.Value}/{plain.GetCustomAttribute<MarshalAsAttribute>() == null}");
    }

    public static void BinderDeclarationListInsertRange()
    {
        var declarations = new List<object> { "Type" };
        declarations.InsertRange(0, new[] { "Namespace", "Part" });
        declarations.InsertRange(1, declarations);
        Console.WriteLine(string.Join('/', declarations));

        var cursor = declarations.GetEnumerator();
        declarations.InsertRange(0, Array.Empty<object>());
        Console.WriteLine(cursor.MoveNext());
        try { declarations.InsertRange(1, Partial()); }
        catch (FormatException) { Console.WriteLine($"partial={declarations[1]}/{declarations[2]}"); }

        static IEnumerable<object> Partial()
        {
            yield return "extra";
            throw new FormatException();
        }
    }

    private sealed class UnmanagedScore<T> where T : unmanaged;

    public static void BinderUnmanagedConstraint()
    {
        var parameter = typeof(UnmanagedScore<>).GetGenericArguments()[0];
        var constraint = parameter.GetGenericParameterConstraints()[0];
        Console.WriteLine($"constraint={constraint == typeof(ValueType)}/{constraint.BaseType == typeof(object)}/{constraint.GetRequiredCustomModifiers().Length}");
    }

    public static void BinderMethodTypeParameterNamespace()
    {
        var lambda = typeof(Expression).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.Name == nameof(Expression.Lambda) && method.IsGenericMethodDefinition &&
                method.GetParameters() is [_, var parameter] && parameter.ParameterType == typeof(ParameterExpression[]));
        var argument = lambda.ReturnType.GetGenericArguments()[0];
        Console.WriteLine($"namespace={argument.Namespace}/{argument.MakeArrayType().Namespace}");
    }
}

public sealed class PrivateScore
{
    private int Score => 6;
}
