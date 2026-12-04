using System;
using System.Runtime.CompilerServices;

public static partial class WideNumericProbe
{
    public static void NativeIntegerBits()
    {
        Console.WriteLine(IntPtr.Size);
        Console.WriteLine((long)nint.LeadingZeroCount(0));
        Console.WriteLine((ulong)nuint.LeadingZeroCount(1));
        Console.WriteLine((long)nint.TrailingZeroCount(0));
        Console.WriteLine((ulong)nuint.TrailingZeroCount(128));
        Console.WriteLine((long)nint.PopCount(-1));
        Console.WriteLine((ulong)nuint.PopCount(nuint.MaxValue));
        Console.WriteLine((long)nint.RotateLeft(1, IntPtr.Size * 8 - 1));
        Console.WriteLine((long)nint.RotateRight(-2, 1));
        nuint rotated = nuint.RotateRight(1, 1);
        Console.WriteLine((ulong)rotated);
        Console.WriteLine((ulong)nuint.RotateLeft(1, -1));
        Console.WriteLine((long)nint.Log2(128));
        Console.WriteLine((ulong)nuint.Log2(nuint.MaxValue));
        Console.WriteLine(nint.IsPow2(-2));
        Console.WriteLine(nuint.IsPow2(rotated));
        try { _ = nint.Log2(NegativeNativeInput()); }
        catch (ArgumentOutOfRangeException) { Console.WriteLine("negative logarithm"); }

        nuint unsignedHigh = nuint.BigMul(nuint.MaxValue, 2, out nuint unsignedLow);
        Console.WriteLine((ulong)unsignedHigh);
        Console.WriteLine((ulong)unsignedLow);
        nint signedHigh = nint.BigMul(nint.MinValue, -2, out nint signedLow);
        Console.WriteLine((long)signedHigh);
        Console.WriteLine((long)signedLow);
        signedHigh = nint.BigMul(-3, 2, out signedLow);
        Console.WriteLine((long)signedHigh);
        Console.WriteLine((long)signedLow);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static nint NegativeNativeInput() => -1;
}
