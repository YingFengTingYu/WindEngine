using System;
using System.Globalization;
using System.Numerics;

public static partial class WideNumericProbe
{
    private static CultureInfo Invariant => CultureInfo.InvariantCulture;

    public static void Main(string[] args) => typeof(WideNumericProbe).GetMethod(args[0])!.Invoke(null, null);

    public static void HalfDirect()
    {
        Half first = (Half)17.5f;
        Half second = (Half)2.25f;
        Console.WriteLine((float)(first + second));
        Console.WriteLine((float)(first - second));
        Console.WriteLine((float)(first * second));
        Console.WriteLine((float)(first / second));
        Console.WriteLine((float)(first % second));
        Console.WriteLine(first > second);
        Console.WriteLine((float)Half.Sqrt((Half)2));
        Console.WriteLine(Half.IsPositiveInfinity(checked(Half.MaxValue * (Half)2)));
    }

    public static void HalfBits()
    {
        Half negativeZero = BitConverter.UInt16BitsToHalf(0x8000);
        Half subnormal = BitConverter.UInt16BitsToHalf(1);
        Half payload = BitConverter.Int16BitsToHalf(unchecked((short)0xFE2A));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(negativeZero));
        Console.WriteLine(BitConverter.HalfToInt16Bits(payload));
        Console.WriteLine(Half.IsSubnormal(subnormal));
        Console.WriteLine(Half.IsNaN(payload));
        Console.WriteLine(negativeZero == (Half)0);
        Console.WriteLine(negativeZero.Equals((Half)0));
        Console.WriteLine(BitConverter.HalfToUInt16Bits((Half)(1.0f / (float)negativeZero)));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(Half.BitIncrement(negativeZero)));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(Half.BitDecrement((Half)0)));
        Console.WriteLine(BitConverter.HalfToUInt16Bits((Half)1.00048828125f));
        Console.WriteLine(BitConverter.HalfToUInt16Bits((Half)1.00146484375f));
        var bytes = BitConverter.GetBytes(payload);
        Console.WriteLine(bytes[0]);
        Console.WriteLine(bytes[1]);
        Console.WriteLine(BitConverter.HalfToUInt16Bits(BitConverter.ToHalf(bytes, 0)));
    }

    public static void HalfGeneric()
    {
        Half value = (Half)2.25f;
        Half other = (Half)1.5f;
        Console.WriteLine((float)GenericArithmetic(value, other));
        Console.WriteLine((float)GenericCheckedAdd(value, other));
        Console.WriteLine((float)GenericRound(value));
        Console.WriteLine((float)GenericSqrt((Half)4));
        Console.WriteLine(GenericIsNaN(Half.NaN));
        Console.WriteLine(GenericIsNegative(GenericNegativeZero<Half>()));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(GenericNegativeZero<Half>()));
        var (sin, cos) = GenericSinCos((Half)0);
        Console.WriteLine((float)sin);
        Console.WriteLine((float)cos);
    }

    public static void Int128Direct()
    {
        var low = new Int128(0, ulong.MaxValue);
        var high = new Int128(1, 0);
        var divisor = new Int128(0, 7);
        Console.WriteLine((low + Int128.One).ToString(Invariant));
        Console.WriteLine((high - Int128.One).ToString(Invariant));
        Console.WriteLine((high * (Int128)3).ToString(Invariant));
        Console.WriteLine((-high / divisor).ToString(Invariant));
        Console.WriteLine((-high % divisor).ToString(Invariant));
        Console.WriteLine((-high < low) && (low != high));
        Console.WriteLine(unchecked(Int128.MaxValue + Int128.One) == Int128.MinValue);
        Console.WriteLine((Int128.MinValue >> 127).ToString(Invariant));
        Console.WriteLine((Int128.MinValue >>> 127).ToString(Invariant));
        Console.WriteLine(((high << 128) | ((Int128)0x42 ^ (Int128)0x40)).ToString(Invariant));
        Console.WriteLine((~high & Int128.MaxValue).ToString(Invariant));
    }

    public static void UInt128Direct()
    {
        var low = new UInt128(0, ulong.MaxValue);
        var high = new UInt128(0x8000000000000000UL, 1);
        var divisor = new UInt128(1, 1);
        Console.WriteLine((low + UInt128.One).ToString(Invariant));
        Console.WriteLine((high - UInt128.One).ToString(Invariant));
        Console.WriteLine(unchecked(high * (UInt128)3).ToString(Invariant));
        Console.WriteLine((high / divisor).ToString(Invariant));
        Console.WriteLine((high % divisor).ToString(Invariant));
        Console.WriteLine((high > low) && (low != high));
        Console.WriteLine(unchecked(UInt128.MaxValue + UInt128.One) == UInt128.Zero);
        Console.WriteLine((high >> 127).ToString(Invariant));
        Console.WriteLine((high << 129).ToString(Invariant));
        Console.WriteLine(((high ^ UInt128.One) & ~low).ToString(Invariant));
    }

    public static void WideChecked()
    {
        var signedOne = Int128.One;
        var unsignedOne = UInt128.One;
        var signedMinusOne = Int128.NegativeOne;
        var signedTwo = (Int128)2;
        var unsignedTwo = (UInt128)2;
        try { _ = checked(Int128.MaxValue + signedOne); }
        catch (OverflowException) { Console.WriteLine("signed addition overflow"); }
        try { _ = checked(Int128.MinValue - signedOne); }
        catch (OverflowException) { Console.WriteLine("signed subtraction overflow"); }
        try { _ = checked(Int128.MaxValue * signedTwo); }
        catch (OverflowException) { Console.WriteLine("signed multiplication overflow"); }
        try { _ = Int128.MinValue / signedMinusOne; }
        catch (OverflowException) { Console.WriteLine("signed division overflow"); }
        try { _ = UInt128.One / UInt128.Zero; }
        catch (DivideByZeroException) { Console.WriteLine("unsigned division by zero"); }
        try { _ = checked(UInt128.MaxValue + unsignedOne); }
        catch (OverflowException) { Console.WriteLine("unsigned addition overflow"); }
        try { _ = checked(UInt128.Zero - unsignedOne); }
        catch (OverflowException) { Console.WriteLine("unsigned subtraction overflow"); }
        try { _ = checked(UInt128.MaxValue * unsignedTwo); }
        catch (OverflowException) { Console.WriteLine("unsigned multiplication overflow"); }
        try { _ = GenericCheckedAdd(Int128.MaxValue, signedOne); }
        catch (OverflowException) { Console.WriteLine("generic signed overflow"); }
        try { _ = GenericCheckedAdd(UInt128.MaxValue, unsignedOne); }
        catch (OverflowException) { Console.WriteLine("generic unsigned overflow"); }
    }

    public static void WideGeneric()
    {
        Int128 signed = new(1, ulong.MaxValue);
        UInt128 unsigned = new(1, ulong.MaxValue);
        Console.WriteLine(GenericArithmetic(signed, (Int128)3).ToString(Invariant));
        Console.WriteLine(GenericArithmetic(unsigned, (UInt128)3).ToString(Invariant));
        Console.WriteLine(GenericCheckedAdd(signed, Int128.One).ToString(Invariant));
        Console.WriteLine(GenericCheckedAdd(unsigned, UInt128.One).ToString(Invariant));
        Console.WriteLine(GenericMax(Int128.MinValue, signed).ToString(Invariant));
        Console.WriteLine(GenericMax(UInt128.MaxValue, unsigned).ToString(Invariant));
        var (quotient, remainder) = GenericDivRem(-signed, (Int128)9);
        Console.WriteLine(quotient.ToString(Invariant));
        Console.WriteLine(remainder.ToString(Invariant));
        var (unsignedQuotient, unsignedRemainder) = GenericDivRem(unsigned, (UInt128)9);
        Console.WriteLine(unsignedQuotient.ToString(Invariant));
        Console.WriteLine(unsignedRemainder.ToString(Invariant));
        Console.WriteLine(GenericLeadingZeros(unsigned).ToString(Invariant));
        Console.WriteLine(GenericRotateRight(unsigned, 65).ToString(Invariant));
        Console.WriteLine(GenericPopCount(signed).ToString(Invariant));
        Console.WriteLine(GenericUnsignedRightShift(Int128.MinValue, 127).ToString(Invariant));
    }

    private static T GenericArithmetic<T>(T first, T second) where T : INumber<T> => (first + second) * second - first;
    private static T GenericCheckedAdd<T>(T first, T second) where T : INumber<T> => checked(first + second);
    private static T GenericMax<T>(T first, T second) where T : INumber<T> => T.Max(first, second);
    private static (T, T) GenericDivRem<T>(T first, T second) where T : IBinaryInteger<T> => T.DivRem(first, second);
    private static T GenericLeadingZeros<T>(T value) where T : IBinaryInteger<T> => T.LeadingZeroCount(value);
    private static T GenericRotateRight<T>(T value, int count) where T : IBinaryInteger<T> => T.RotateRight(value, count);
    private static T GenericPopCount<T>(T value) where T : IBinaryInteger<T> => T.PopCount(value);
    private static T GenericUnsignedRightShift<T>(T value, int count) where T : IBinaryInteger<T> => value >>> count;
    private static T GenericRound<T>(T value) where T : IFloatingPoint<T> => T.Round(value, 1, MidpointRounding.AwayFromZero);
    private static T GenericSqrt<T>(T value) where T : IRootFunctions<T> => T.Sqrt(value);
    private static bool GenericIsNaN<T>(T value) where T : INumberBase<T> => T.IsNaN(value);
    private static bool GenericIsNegative<T>(T value) where T : INumberBase<T> => T.IsNegative(value);
    private static T GenericNegativeZero<T>() where T : IFloatingPointIeee754<T> => T.NegativeZero;
    private static (T, T) GenericSinCos<T>(T value) where T : ITrigonometricFunctions<T> => T.SinCos(value);
}
