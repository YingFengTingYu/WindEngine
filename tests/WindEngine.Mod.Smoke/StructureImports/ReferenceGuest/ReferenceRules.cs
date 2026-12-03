using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Mod;

namespace ReferenceImportGuest;

[StructLayout(LayoutKind.Explicit, Size = 16)]
public struct Record
{
    [FieldOffset(0)] public int Count;
    [FieldOffset(8)] public double Total;
}

[StructLayout(LayoutKind.Explicit)]
internal struct Overlay
{
    [FieldOffset(0)] public int Whole;
    [FieldOffset(1)] public byte Middle;
}

public static class ReferenceRules
{
    private delegate int Alias(ref int first, in int reader, out int last);
    private delegate int Mix(ref Record whole, ref int count, in Record reader, out Record destination);
    private delegate int Overlap(ref int word, ref byte middle);
    private delegate void Failure(ref int first, out int second);
    private delegate void Widths(ref sbyte a, ref short b, ref ushort c, ref uint d, ref long e, ref ulong f, ref float g, ref double h);

    private static class Runtime
    {
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Alias(ref int first, in int reader, out int last);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Mix(ref Record whole, ref int count, in Record reader, out Record destination);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Overlap(ref int word, ref byte middle);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void Failure(ref int first, out int second);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void Widths(ref sbyte a, ref short b, ref ushort c, ref uint d, ref long e, ref ulong f, ref float g, ref double h);
    }

    private static class Native
    {
        private const string Library = "windengine_abi_fixture";
        [DllImport(Library, EntryPoint = "alias_slots", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Alias(ref int first, in int reader, out int last);
        [DllImport(Library, EntryPoint = "mix_slots", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Mix(ref Record whole, ref int count, in Record reader, out Record destination);
        [DllImport(Library, EntryPoint = "overlap_slots", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Overlap(ref int word, ref byte middle);
        [DllImport(Library, EntryPoint = "write_failure", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void WriteFailure(ref int first, out int second);
        [DllImport(Library, EntryPoint = "numeric_slots", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void Widths(ref sbyte a, ref short b, ref ushort c, ref uint d, ref long e, ref ulong f, ref float g, ref double h);
    }

    [ModCallback("reference-import")]
    public static int Evaluate(int seed) => Run(seed, Runtime.Alias, Runtime.Mix, Runtime.Overlap, Runtime.Failure);

    public static int NativeExpected(int seed) => Run(seed, Native.Alias, Native.Mix, Native.Overlap, NativeFailure);

    [ModCallback("reference-widths")]
    public static int EvaluateWidths() => NumericWidths(Runtime.Widths);

    public static int ExpectedWidths() => NumericWidths(Native.Widths);

    private static int NumericWidths(Widths call)
    {
        sbyte a = -100;
        short b = -27000;
        ushort c = 60000;
        uint d = 4_000_000_000;
        long e = -9_007_199_254_740_993L;
        ulong f = 18_000_000_000_000_000_001UL;
        float g = 1.25f;
        double h = -0.125;
        call(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
        return (a == -99 ? 1 : 0) | (b == -26998 ? 2 : 0) | (c == 60003 ? 4 : 0) | (d == 4_000_000_004 ? 8 : 0) |
            (e == -9_007_199_254_740_998L ? 16 : 0) | (f == 18_000_000_000_000_000_007UL ? 32 : 0) |
            (g == 1.75f ? 64 : 0) | (h == -0.375 ? 128 : 0);
    }

    private static void NativeFailure(ref int first, out int second)
    {
        Native.WriteFailure(ref first, out second);
        throw new InvalidOperationException("after writes");
    }

    private static int Run(int seed, Alias alias, Mix mix, Overlap overlap, Failure failure)
    {
        int local = seed;
        int score = alias(ref local, in local, out local) + local;
        var slots = new[] { seed, seed + 1, seed + 2 };
        score += alias(ref slots[0], in slots[1], out slots[2]) + slots[0] + slots[2];
        score += alias(ref slots[1], in slots[1], out slots[1]) + slots[1];
        int skip = 12345678, untouched = seed + 14;
        score += alias(ref local, in skip, out untouched) + untouched;

        var record = new Record { Count = seed, Total = 10.5 };
        score += mix(ref record, ref record.Count, in record, out record) + record.Count + (int)record.Total;
        var bits = new Overlay { Whole = seed };
        score += overlap(ref bits.Whole, ref bits.Middle) + bits.Whole;
        try
        {
            failure(ref slots[0], out slots[1]);
            throw new Exception("The callback should have thrown.");
        }
        catch (InvalidOperationException) { return score + slots[0] - slots[1]; }
    }
}
