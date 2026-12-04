using System.Globalization;
using System.Numerics;

public static partial class GenericMathProbe
{
    public static void NumericChecked()
    {
        Console.WriteLine(NumericAdd<byte>(255, 1));
        try { Console.WriteLine(NumericAddChecked<byte>(255, 1)); }
        catch (OverflowException) { Console.WriteLine("byte overflow"); }
        Console.WriteLine(Increment<sbyte>(127));
        try { Console.WriteLine(IncrementChecked<sbyte>(127)); }
        catch (OverflowException) { Console.WriteLine("sbyte overflow"); }
        Console.WriteLine(NumericAdd<char>('A', (char)1));
        Console.WriteLine((int)NumericAdd<nint>((nint)79, (nint)23));
        Console.WriteLine((uint)Divide<nuint>((nuint)100u, (nuint)9u));
    }

    public static void NumericConversions()
    {
        Console.WriteLine(Saturating<byte, int>(999));
        Console.WriteLine(Truncating<byte, int>(999));
        Console.WriteLine(Truncating<char, int>(65));
        Console.WriteLine(Create<int, double>(-2.6));
        Console.WriteLine(Create<decimal, double>(-2.5));
        Console.WriteLine(Create<uint, nint>((nint)42));
        try { Console.WriteLine(Create<byte, double>(double.PositiveInfinity)); }
        catch (OverflowException) { Console.WriteLine("infinity overflow"); }
    }

    public static void NumericBinary()
    {
        var (quotient, remainder) = DivRem<short>(17, 6);
        Console.WriteLine(quotient);
        Console.WriteLine(remainder);
        Console.WriteLine(LeadingZeros((byte)1));
        Console.WriteLine(LeadingZeros((ulong)256));
        Console.WriteLine(UnsignedRightShift(-16, 2));
        Console.WriteLine(ReadEndian<short>([0x12, 0x34], true));
        Console.WriteLine(TryReadEndian([0x34, 0x12], out ushort little));
        Console.WriteLine(little);
        Console.WriteLine(TryReadEndian([0xFF, 0xFF], out sbyte small));
        Console.WriteLine(small);
        var (min, max) = MinMaxValues<short>();
        Console.WriteLine(min);
        Console.WriteLine(max);
    }

    public static void NumericParsing()
    {
        Console.WriteLine(NumericParse<decimal>(" -12.5 ", CultureInfo.InvariantCulture));
        Console.WriteLine(NumericParse<char>("Q", CultureInfo.InvariantCulture));
        Console.WriteLine(ParseSpan<int>(" +127 ".AsSpan()));
        Console.WriteLine(ParseUtf8<int>(new byte[] { 0x37, 0x39 }));
        Console.WriteLine(ParseHex<ushort>(new byte[] { 0x41, 0x42 }));
        Console.WriteLine(TryParse<int>("abcd", out int failed));
        Console.WriteLine(failed);
        try { Console.WriteLine(NumericParse<decimal>(null!, CultureInfo.InvariantCulture)); }
        catch (ArgumentNullException) { Console.WriteLine("null parse"); }
        try { Console.WriteLine(NumericParse<sbyte>("128", CultureInfo.InvariantCulture)); }
        catch (OverflowException) { Console.WriteLine("parse overflow"); }
    }

    public static void NumericFloating()
    {
        Console.WriteLine(Round<decimal>(2.25m));
        Console.WriteLine(Round<double>(-3.25));
        Console.WriteLine(Sqrt<float>(16.0f));
        Console.WriteLine(IsNaN<double>(NaN<double>()));
        Console.WriteLine(IsNegative<double>(NegativeZero<double>()));
        Console.WriteLine(NegativeOne<decimal>());
        Console.WriteLine(SelectMax<decimal>(2.5m, -1.3m));
        var (sin, cos) = SinCos<double>(0);
        Console.WriteLine(sin);
        Console.WriteLine(cos);
    }

    private static T NumericAdd<T>(T first, T second) where T : IAdditionOperators<T, T, T> => unchecked(first + second);
    private static T NumericAddChecked<T>(T first, T second) where T : IAdditionOperators<T, T, T> => checked(first + second);
    private static T Increment<T>(T value) where T : IIncrementOperators<T> => unchecked(++value);
    private static T IncrementChecked<T>(T value) where T : IIncrementOperators<T> => checked(++value);
    private static T Divide<T>(T first, T second) where T : IDivisionOperators<T, T, T> => first / second;
    private static T Create<T, TInput>(TInput value) where T : INumberBase<T> where TInput : INumberBase<TInput> => T.CreateChecked(value);
    private static T Saturating<T, TInput>(TInput value) where T : INumberBase<T> where TInput : INumberBase<TInput> => T.CreateSaturating(value);
    private static T Truncating<T, TInput>(TInput value) where T : INumberBase<T> where TInput : INumberBase<TInput> => T.CreateTruncating(value);
    private static (T, T) DivRem<T>(T first, T second) where T : IBinaryInteger<T> => T.DivRem(first, second);
    private static T LeadingZeros<T>(T value) where T : IBinaryInteger<T> => T.LeadingZeroCount(value);
    private static T UnsignedRightShift<T>(T value, int count) where T : IShiftOperators<T, int, T> => value >>> count;
    private static (T, T) MinMaxValues<T>() where T : IMinMaxValue<T> => (T.MinValue, T.MaxValue);
    private static T ReadEndian<T>(byte[] bytes, bool unsigned) where T : IBinaryInteger<T> => T.ReadBigEndian(bytes, unsigned);
    private static bool TryReadEndian<T>(byte[] bytes, out T value) where T : IBinaryInteger<T> => T.TryReadLittleEndian(bytes, true, out value);
    private static T NumericParse<T>(string text, IFormatProvider provider) where T : IParsable<T> => T.Parse(text, provider);
    private static T ParseSpan<T>(ReadOnlySpan<char> text) where T : ISpanParsable<T> => T.Parse(text, null);
    private static T ParseUtf8<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> => T.Parse(text, null);
    private static T ParseHex<T>(ReadOnlySpan<byte> text) where T : INumberBase<T> => T.Parse(text, NumberStyles.HexNumber, null);
    private static bool TryParse<T>(string text, out T value) where T : IParsable<T> => T.TryParse(text, null, out value!);
    private static T Round<T>(T value) where T : IFloatingPoint<T> => T.Round(value, 1, MidpointRounding.AwayFromZero);
    private static T Sqrt<T>(T value) where T : IRootFunctions<T> => T.Sqrt(value);
    private static T NaN<T>() where T : IFloatingPointIeee754<T> => T.NaN;
    private static T NegativeZero<T>() where T : IFloatingPointIeee754<T> => T.NegativeZero;
    private static bool IsNaN<T>(T value) where T : INumberBase<T> => T.IsNaN(value);
    private static bool IsNegative<T>(T value) where T : INumberBase<T> => T.IsNegative(value);
    private static T NegativeOne<T>() where T : ISignedNumber<T> => T.NegativeOne;
    private static T SelectMax<T>(T left, T right) where T : INumber<T> => T.Max(left, right);
    private static (T, T) SinCos<T>(T value) where T : ITrigonometricFunctions<T> => T.SinCos(value);
}
