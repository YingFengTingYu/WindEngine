using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace VmSemantics
{
    public static class MetadataAndMemoryCases
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        private struct Wire
        {
            public bool Flag;
            [MarshalAs(UnmanagedType.U1)] public bool Compact;
            public char Mark;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 3)] public string Label;
        }

        private struct Counter { public int Value; }

        public static int Tuples()
        {
            var pair = (new Counter { Value = 4 }, "abc");
            var copy = pair;
            copy.Item1.Value = 7;
            object boxed = pair;
            pair.Item1.Value = 9;
            var old = ((Counter, string))boxed;
            var key = (1, "a");
            var map = new Dictionary<(int, string), int> { [key] = 13 };
            ITuple wide = (1, 2, 3, 4, 5, 6, 7, 8, 9);
            if (old.Item1.Value != 4 || copy.Item1.Value != 7 || pair.Item1.Value != 9 ||
                wide.Length != 9 || (int)wide[8] != 9 || !key.Equals((1, "a")) ||
                key.GetHashCode() != (1, "a").GetHashCode() || ValueTuple.Create(31).GetHashCode() != 31)
            {
                throw new InvalidOperationException("Tuple value/identity mismatch.");
            }

            return map[(1, "a")] + old.Item1.Value + copy.Item1.Value + (int)wide[7];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowAtGuestFrame() => throw new InvalidOperationException("guest trace");

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Validate()
        {
            var owner = typeof(MetadataAndMemoryCases);
            var method = MethodBase.GetCurrentMethod();
            var module = owner.Module;
            if (method.Name != nameof(Validate) || module.ResolveMethod(method.MetadataToken) != method ||
                module.GetType(owner.FullName.ToLowerInvariant(), true) != owner ||
                owner.Assembly != Assembly.GetExecutingAssembly() || module.ResolveType(owner.MetadataToken) != owner)
            {
                throw new InvalidOperationException("Guest metadata identity mismatch.");
            }

            try { ThrowAtGuestFrame(); }
            catch (InvalidOperationException error)
            {
                var trace = new StackTrace(error);
                if (trace.GetFrame(0).GetMethod().Name != nameof(ThrowAtGuestFrame) ||
                    trace.GetFrame(1).GetMethod().Name != nameof(Validate))
                {
                    throw new InvalidOperationException("Unexpected guest exception stack.");
                }
            }
            int bits = int.MaxValue;
            if (Interlocked.Increment(ref bits) != int.MinValue || Interlocked.Or(ref bits, 3) != int.MinValue)
            {
                throw new InvalidOperationException("Unexpected atomic result.");
            }

            double zero = -0.0;
            Interlocked.CompareExchange(ref zero, 1.0, +0.0);
            if (BitConverter.DoubleToInt64Bits(zero) != long.MinValue)
            {
                throw new InvalidOperationException("Floating-point comparand used numeric equality.");
            }

            return Marshal.SizeOf<Wire>() + (bits & 3);
        }
    }
}
