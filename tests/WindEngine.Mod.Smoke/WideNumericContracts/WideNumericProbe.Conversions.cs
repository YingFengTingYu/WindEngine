using System;
using System.Globalization;
using System.Numerics;

public static partial class WideNumericProbe
{
    public static void WideConversions()
    {
        var signed = new Int128(0xFEDCBA9876543210UL, 0x0123456789ABCDEFUL);
        var unsigned = new UInt128(0xFEDCBA9876543210UL, 0x0123456789ABCDEFUL);
        var minusOne = Int128.NegativeOne;
        Console.WriteLine(((Int128)long.MinValue).ToString(Invariant));
        Console.WriteLine(((UInt128)ulong.MaxValue).ToString(Invariant));
        Console.WriteLine(unchecked((long)signed));
        Console.WriteLine(unchecked((uint)unsigned));
        Console.WriteLine(unchecked((Int128)unsigned) == signed);
        Console.WriteLine(unchecked((UInt128)signed) == unsigned);
        Console.WriteLine(((Int128)(-2.75)).ToString(Invariant));
        Console.WriteLine(((Int128)decimal.MinValue).ToString(Invariant));
        Console.WriteLine(((decimal)new Int128(1, 0)).ToString(Invariant));
        Console.WriteLine((double)new UInt128(1, 0) == 18446744073709551616.0);
        Console.WriteLine(Half.IsPositiveInfinity((Half)unsigned));
        Console.WriteLine(((Int128)(Half)(-2.75f)).ToString(Invariant));
        Console.WriteLine(((UInt128)(Half)31.75f).ToString(Invariant));
        try { _ = checked((uint)unsigned); }
        catch (OverflowException) { Console.WriteLine("uint overflow"); }
        try { _ = checked((Int128)unsigned); }
        catch (OverflowException) { Console.WriteLine("signed overflow"); }
        try { _ = checked((UInt128)minusOne); }
        catch (OverflowException) { Console.WriteLine("unsigned overflow"); }
        try { _ = (decimal)UInt128.MaxValue; }
        catch (OverflowException) { Console.WriteLine("decimal overflow"); }
    }

    public static void WideGenericConversions()
    {
        var wide = new UInt128(1, 0x12345);
        var signed = Int128.NegativeOne;
        Console.WriteLine(Create<Int128, long>(long.MinValue).ToString(Invariant));
        Console.WriteLine(Create<UInt128, ulong>(ulong.MaxValue).ToString(Invariant));
        Console.WriteLine(Create<Int128, Half>((Half)(-9.75f)).ToString(Invariant));
        Console.WriteLine((float)Create<Half, Int128>((Int128)(-19)));
        Console.WriteLine(Saturate<ushort, UInt128>(wide));
        Console.WriteLine(Truncate<ushort, UInt128>(wide));
        Console.WriteLine(Saturate<UInt128, Int128>(signed).ToString(Invariant));
        Console.WriteLine(Truncate<UInt128, Int128>(signed).ToString(Invariant));
        Console.WriteLine(Saturate<Int128, UInt128>(UInt128.MaxValue).ToString(Invariant));
        Console.WriteLine(Truncate<Int128, UInt128>(UInt128.MaxValue).ToString(Invariant));
        Console.WriteLine(Half.IsPositiveInfinity(Saturate<Half, UInt128>(UInt128.MaxValue)));
        try { _ = Create<ushort, UInt128>(wide); }
        catch (OverflowException) { Console.WriteLine("generic ushort overflow"); }
        try { _ = Create<UInt128, Half>((Half)(-1)); }
        catch (OverflowException) { Console.WriteLine("generic unsigned overflow"); }
    }

    public static void WideText()
    {
        var minimum = Int128.Parse(" -170141183460469231731687303715884105728 ", Invariant);
        var maximum = UInt128.Parse(" 340282366920938463463374607431768211455 ", Invariant);
        Console.WriteLine(minimum.ToString("D", Invariant));
        Console.WriteLine(maximum.ToString("x32", Invariant));
        Console.WriteLine(UInt128.Parse("10000000000000000".AsSpan(), NumberStyles.HexNumber, Invariant).ToString(Invariant));
        Console.WriteLine(ParseText<Int128>(" -18446744073709551617 ").ToString(Invariant));
        Console.WriteLine(ParseUtf8<UInt128>("18446744073709551617"u8).ToString(Invariant));
        Console.WriteLine(Int128.TryParse("170141183460469231731687303715884105728", Invariant, out var overflow));
        Console.WriteLine(overflow.ToString(Invariant));
        Console.WriteLine(UInt128.TryParse("-1", Invariant, out var negative));
        Console.WriteLine(negative.ToString(Invariant));
        Span<char> small = new char[] { 'a', 'b', 'c' };
        Console.WriteLine(maximum.TryFormat(small, out int smallLength, "D", Invariant));
        Console.WriteLine(smallLength);
        Console.WriteLine(small[0]);
        Span<byte> utf8 = new byte[36];
        Console.WriteLine(maximum.TryFormat(utf8.Slice(2), out int count, "x32", Invariant));
        Console.WriteLine(count);
        Console.WriteLine(utf8[2]);
        Console.WriteLine(utf8[33]);
        Console.WriteLine(utf8[34]);
    }

    public static void HalfText()
    {
        Half rounded = Half.Parse("1.00048828125", Invariant);
        Half negativeZero = Half.Parse("-0".AsSpan(), Invariant);
        Console.WriteLine((float)rounded);
        Console.WriteLine(negativeZero.ToString("R", Invariant));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(negativeZero));
        Console.WriteLine((float)ParseText<Half>(" -1.75 "));
        Console.WriteLine((float)ParseUtf8<Half>("1.25"u8));
        Console.WriteLine(Half.TryParse("1e100", Invariant, out var infinity));
        Console.WriteLine(Half.IsPositiveInfinity(infinity));
        Console.WriteLine(Half.TryParse("oops", Invariant, out var failed));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(failed));
        Span<char> chars = new char[10];
        Console.WriteLine(negativeZero.TryFormat(chars.Slice(1), out int count, "F2", Invariant));
        Console.WriteLine(new string(chars.Slice(1, count)));
    }

    public static unsafe void WideConversionPointers()
    {
        Console.WriteLine(ConvertViaPointer<ushort, UInt128>(new UInt128(0, 19)));
        Console.WriteLine((float)ConvertViaPointer<Half, short>(-19));
        Console.WriteLine(ConvertViaPointer<Int128, Half>((Half)19.75f).ToString(Invariant));
        try { _ = ConvertViaPointer<ushort, UInt128>(new UInt128(1, 19)); }
        catch (OverflowException) { Console.WriteLine("pointer ushort overflow"); }
    }

    private static T Create<T, TSource>(TSource value) where T : INumberBase<T> where TSource : INumberBase<TSource> => T.CreateChecked(value);
    private static T Saturate<T, TSource>(TSource value) where T : INumberBase<T> where TSource : INumberBase<TSource> => T.CreateSaturating(value);
    private static T Truncate<T, TSource>(TSource value) where T : INumberBase<T> where TSource : INumberBase<TSource> => T.CreateTruncating(value);
    private static T ParseText<T>(string text) where T : IParsable<T> => T.Parse(text, Invariant);
    private static T ParseUtf8<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> => T.Parse(text, Invariant);

    private static unsafe T ConvertViaPointer<T, TSource>(TSource value) where T : INumberBase<T> where TSource : INumberBase<TSource>
    {
        delegate* managed<TSource, T> convert = &T.CreateChecked<TSource>;
        return convert(value);
    }
}
