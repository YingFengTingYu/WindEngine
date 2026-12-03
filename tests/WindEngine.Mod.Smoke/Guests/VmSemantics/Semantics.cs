namespace VmSemantics
{
    public static class Semantics
    {
        private interface ICounter { void Increment(); }
        private struct Counter : ICounter
        {
            public int Value;
            public void Increment() => Value++;
        }

        private static void Increment<T>(ref T counter) where T : struct, ICounter => counter.Increment();
        private static int trace;
        private static void Mark(int digit) => trace = trace * 10 + digit;
        private static bool Filter() { Mark(2); return true; }
        private static void ThrowFromNestedTry()
        {
            try { Mark(1); throw new InvalidOperationException("test"); }
            finally { Mark(3); }
        }

        public static int Run(int points)
        {
            trace = 0;
            try { ThrowFromNestedTry(); }
            catch (InvalidOperationException) when (Filter()) { Mark(4); }
            if (trace != 1234)
            {
                throw new Exception("Caller filter must run before callee finally.");
            }

            var original = new Counter { Value = 10 };
            var copy = original;
            Increment(ref copy);
            var items = new List<Counter> { copy };
            ICounter boxed = original;
            boxed.Increment();
            if (original.Value != 10 || ((Counter)boxed).Value != 11 || items[0].Value != 11)
            {
                throw new Exception("Struct copy, constrained generic call, or boxed mutation failed.");
            }

            var bytes = new byte[2];
            bytes[1] = 255;
            ref byte element = ref bytes[1];
            element -= 2;
            if (bytes[1] != 253)
            {
                throw new Exception("Managed array address did not retain its element.");
            }

            uint factor = (uint)Math.Max(1, points);
            ulong wide = uint.MaxValue;
            if (wide != 4_294_967_295L || ((uint.MaxValue / factor) * (ulong)factor + uint.MaxValue % factor) != wide)
            {
                throw new Exception("Unsigned arithmetic or widening failed.");
            }

            try { _ = checked(int.MaxValue + (int)factor); }
            catch (OverflowException) { return 42; }
            throw new Exception("Expected checked arithmetic overflow.");
        }
    }
}
