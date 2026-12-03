using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Mod;

namespace StructImportGuest
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Packed
    {
        public byte Tag;
        public int Count;
        public short Delta;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct Totals
    {
        [FieldOffset(0)] public int Count;
        [FieldOffset(8)] public double Total;
    }

    public static class Awards
    {
        [DllImport("windengine_abi_fixture", EntryPoint = "adjust", CallingConvention = CallingConvention.Cdecl)]
        private static extern Packed Adjust(Packed value, int extra, Totals totals);

        [DllImport("windengine_abi_fixture", EntryPoint = "summarize", CallingConvention = CallingConvention.Cdecl)]
        private static extern Totals Summarize(Packed first, Packed second);

        [DllImport("windengine_abi_fixture", EntryPoint = "score", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Score(int value);

        private static class InternalMethods
        {
            [MethodImpl(MethodImplOptions.InternalCall)]
            internal static extern Packed Adjust(Packed value, int extra, Totals totals);

            [MethodImpl(MethodImplOptions.InternalCall)]
            internal static extern Totals Summarize(Packed first, Packed second);

            [MethodImpl(MethodImplOptions.InternalCall)]
            internal static extern int Score(int value);
        }

        [ModCallback("struct-import")]
        public static int Evaluate(int seed)
        {
            var input = new Packed { Count = seed, Tag = 7, Delta = -3 };
            var totals = new Totals { Count = 4, Total = 12.5 };
            var adjusted = Adjust(input, 2, totals);
            var sum = Summarize(input, adjusted);
            return Score(Result(seed, input, totals, adjusted, sum));
        }

        [ModCallback("struct-internal")]
        public static int EvaluateInternal(int seed)
        {
            var input = new Packed { Count = seed, Tag = 7, Delta = -3 };
            var totals = new Totals { Count = 4, Total = 12.5 };
            var adjusted = InternalMethods.Adjust(input, 2, totals);
            var sum = InternalMethods.Summarize(input, adjusted);
            return InternalMethods.Score(Result(seed, input, totals, adjusted, sum));
        }

        private static int Result(int seed, Packed input, Totals totals, Packed adjusted, Totals sum)
        {
            if (input.Count != seed || input.Tag != 7 || totals.Total != 12.5)
            {
                throw new Exception("A by-value input was modified.");
            }

            return sum.Count + (int)(sum.Total * 2) + adjusted.Tag;
        }
    }
}
