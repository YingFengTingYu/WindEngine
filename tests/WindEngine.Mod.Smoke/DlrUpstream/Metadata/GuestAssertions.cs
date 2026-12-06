namespace NUnit.Framework;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class TestFixtureAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
internal sealed class TestCaseAttribute(params object[] values) : Attribute
{
    public object[] Arguments { get; } = values;
}

internal static class Is
{
    public static object True => true;
    public static object False => false;
    public static object EqualTo(object expected) => expected;
}

// These fixtures only use value equality and boolean constraints. The desktop
// oracle executes the same assertions with the upstream version of NUnit.
internal static class Assert
{
    public static void That(object actual, object expected)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }
}
