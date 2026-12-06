using System;

namespace NUnit.Framework
{
    internal sealed class TestFixtureAttribute : Attribute;
    internal sealed class TestAttribute : Attribute;

    internal sealed class PlatformAttribute : Attribute
    {
        public string Exclude { get; set; }
    }

    internal static class Assert
    {
        internal static void Zero(int actual)
        {
            if (actual != 0)
                throw new InvalidOperationException($"Expected zero live objects, observed {actual}.");
        }
    }
}
