using System;

namespace NUnit.Framework
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class TestFixtureAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class TestAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class TestCaseAttribute : Attribute
    {
        public TestCaseAttribute(params object[] args) { }
        public object ExpectedResult { get; set; }
    }

    public static class Assert
    {
        public static void IsTrue(bool value)
        {
            if (!value) throw new InvalidOperationException("Expected true.");
        }

        public static void NotNull(object value, string message)
        {
            if (value == null) throw new InvalidOperationException(message);
        }

        public static void AreEqual(object expected, object actual)
        {
            if (expected is int[] left && actual is int[] right)
            {
                IsTrue(left.Length == right.Length);
                for (int i = 0; i < left.Length; i++) IsTrue(left[i] == right[i]);
                return;
            }
            // The unchecked floor division tests compare a UInt32 literal with Int64.
            if (expected is uint unsigned && actual is long signed && unsigned == signed) return;
            if (!object.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}, got {actual}.");
        }

        public static void AreEqual(double expected, double actual, double delta)
        {
            if (!(Math.Abs(expected - actual) <= delta))
                throw new InvalidOperationException($"Expected {expected} within {delta}, got {actual}.");
        }

        public static void Throws<T>(Action action) where T : Exception
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                if (error.GetType() == typeof(T)) return;
                throw;
            }
            throw new InvalidOperationException("The expected exception was not thrown.");
        }
    }
}
