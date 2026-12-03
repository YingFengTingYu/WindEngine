using System.Runtime.CompilerServices;

public static class ConversionCases
{
    private const long SignedMidpoint = (1L << 60) + (1L << 36);
    private const ulong UnsignedMidpoint = (1UL << 63) + (1UL << 39);

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(SignedSingle): SignedSingle(); break;
            case nameof(UnsignedSingle): UnsignedSingle(); break;
            case nameof(Checked): Checked(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void SignedSingle()
    {
        Report("i8 below tie", BitConverter.SingleToInt32Bits(SignedToSingle(SignedMidpoint - 1)));
        Report("i8 tie", BitConverter.SingleToInt32Bits(SignedToSingle(SignedMidpoint)));
        Report("i8 above tie", BitConverter.SingleToInt32Bits(SignedToSingle(SignedMidpoint + 1)));
        Report("negative i8 beyond tie", BitConverter.SingleToInt32Bits(SignedToSingle(-SignedMidpoint - 1)));
        Report("i8 extreme", BitConverter.SingleToInt32Bits(SignedToSingle(long.MinValue)));
        Report("i8 through r8", BitConverter.SingleToInt32Bits((float)SignedToDouble(SignedMidpoint + 1)));
        if (IntPtr.Size == 8)
        {
            Report("native above tie", BitConverter.SingleToInt32Bits(NativeToSingle(unchecked((nint)(SignedMidpoint + 1)))));
        }
    }

    public static void UnsignedSingle()
    {
        Report("u4 as r4", BitConverter.SingleToInt32Bits(UnsignedIntToSingle(uint.MaxValue)));
        Report("u8 below tie", BitConverter.SingleToInt32Bits(UnsignedToSingle(UnsignedMidpoint - 1)));
        Report("u8 tie", BitConverter.SingleToInt32Bits(UnsignedToSingle(UnsignedMidpoint)));
        Report("u8 above tie", BitConverter.SingleToInt32Bits(UnsignedToSingle(UnsignedMidpoint + 1)));
        Report("u8 extreme", BitConverter.SingleToInt32Bits(UnsignedToSingle(ulong.MaxValue)));
        Report("u8 extreme as r8", BitConverter.DoubleToInt64Bits(UnsignedToDouble(ulong.MaxValue)));
        Report("u8 through r8", BitConverter.SingleToInt32Bits((float)UnsignedToDouble(UnsignedMidpoint + 1)));
        Report("u8 through r8 in the same method", BitConverter.SingleToInt32Bits(UnsignedToSingleViaDouble(UnsignedMidpoint + 1)));
    }

    public static void Checked()
    {
        Report("conv.u8 from i4", UncheckedUnsignedLong(uint.MaxValue));
        Report("conv.i8 from i4", UncheckedSignedLong(-1));
        Report("conv.ovf.i4.un below limit", CheckedSignedInt(int.MaxValue));
        try
        {
            Report("conv.ovf.i4.un above limit", CheckedSignedInt((ulong)int.MaxValue + 1));
        }
        catch (OverflowException)
        {
            Console.WriteLine("result=conv.ovf.i4.un above limit: OverflowException");
        }
        Report("conv.ovf.u8 upper half", unchecked((long)CheckedUnsignedLong(9223372036854777856d)));
        try
        {
            Report("conv.ovf.u8 at limit", unchecked((long)CheckedUnsignedLong(18446744073709551616d)));
        }
        catch (OverflowException)
        {
            Console.WriteLine("result=conv.ovf.u8 at limit: OverflowException");
        }
        try
        {
            Report("conv.ovf.u2 from negative fraction", CheckedUnsignedShort(-0.75d));
        }
        catch (OverflowException)
        {
            Console.WriteLine("result=conv.ovf.u2 from negative fraction: OverflowException");
        }
    }

    private static void Report(string name, long value) => Console.WriteLine("result=" + name + ": " + value.ToString());

    // Keep the conversion separate from its constant input so the JIT executes the opcode.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float SignedToSingle(long value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float NativeToSingle(nint value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double SignedToDouble(long value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float UnsignedIntToSingle(uint value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float UnsignedToSingle(ulong value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double UnsignedToDouble(ulong value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float UnsignedToSingleViaDouble(ulong value) => (float)(double)value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UncheckedUnsignedLong(uint value) => (long)(ulong)value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UncheckedSignedLong(int value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CheckedSignedInt(ulong value) => checked((int)value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong CheckedUnsignedLong(double value) => checked((ulong)value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ushort CheckedUnsignedShort(double value) => checked((ushort)value);
}
