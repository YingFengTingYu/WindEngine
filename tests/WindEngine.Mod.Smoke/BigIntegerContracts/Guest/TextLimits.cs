using System;
using System.Globalization;
using System.Numerics;

public static class TextLimits
{
    public static void CompactExponent() =>
        Console.WriteLine(BigInteger.Parse("1e+30000", NumberStyles.Float, CultureInfo.InvariantCulture).Sign);

    public static void GenericUtf8Exponent() =>
        Console.WriteLine(Parse<BigInteger>("2E30000"u8));

    private static bool Parse<T>(ReadOnlySpan<byte> text) where T : INumberBase<T> =>
        T.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    public static void CompositePrecision() =>
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:D1000100}", BigInteger.One).Length);

    public static void SmallExponents()
    {
        const NumberStyles style = NumberStyles.Float;
        Console.WriteLine(BigInteger.Parse("1e+0003", style, CultureInfo.InvariantCulture));
        Console.WriteLine(BigInteger.TryParse("17e-2000", style, CultureInfo.InvariantCulture, out _));
        Console.WriteLine(Parse<BigInteger>("2E+002"u8));
    }
}
