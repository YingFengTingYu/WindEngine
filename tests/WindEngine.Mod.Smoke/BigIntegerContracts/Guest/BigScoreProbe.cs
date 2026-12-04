using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static class BigScoreProbe
{
    private static CultureInfo Invariant => CultureInfo.InvariantCulture;

    public static void Main(string[] args) => typeof(BigScoreProbe).GetMethod(args[0])!.Invoke(null, null);

    public static void AccumulateScore()
    {
        BigInteger score = new BigInteger(7) << 180;
        BigInteger award = new BigInteger(13) << 145;
        BigInteger combo = (score + award) * 17 - 9;
        BigInteger quotient = BigInteger.DivRem(combo, 97, out BigInteger remainder);
        Console.WriteLine(combo.GetBitLength());
        Console.WriteLine((int)remainder);
        Console.WriteLine(quotient * 97 + remainder == combo);
        Console.WriteLine(award > (BigInteger)UInt128.MaxValue);
        Console.WriteLine(BigInteger.GreatestCommonDivisor(combo * 7, combo * 3) == combo);
    }

    public static void ScoreText()
    {
        const string checkpoint = " -1361129467683753853853498429727072845831 ";
        var invariant = CultureInfo.InvariantCulture;
        bool loaded = BigInteger.TryParse(checkpoint, NumberStyles.Integer, invariant, out BigInteger score);
        Console.WriteLine(loaded);
        Console.WriteLine(score.ToString("D", invariant));
        Console.WriteLine(score.ToString("X", invariant));
        Console.WriteLine(BigInteger.Parse("100000000000000000000000000000009".AsSpan(), NumberStyles.HexNumber, invariant).ToString(invariant));
        Span<char> destination = new char[48];
        Console.WriteLine(score.TryFormat(destination.Slice(1), out int count, "D", invariant));
        Console.WriteLine(new string(destination.Slice(1, count)));
        Console.WriteLine(BigInteger.TryParse("no-score", NumberStyles.Integer, invariant, out score));
        Console.WriteLine(score.IsZero);
    }

    public static void SaveBytes()
    {
        byte[] payload = [0x80, 0x01, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09,
            0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x12, 0x13, 0x20];
        var score = new BigInteger(payload.AsSpan(), isUnsigned: true, isBigEndian: true);
        var signed = new BigInteger(payload.AsSpan(), isUnsigned: false, isBigEndian: true);
        Console.WriteLine(score.GetBitLength());
        Console.WriteLine(score.Sign);
        Console.WriteLine(signed.Sign);
        Console.WriteLine(Convert.ToHexString(score.ToByteArray(isUnsigned: true, isBigEndian: true)));
        Console.WriteLine(Convert.ToHexString(score.ToByteArray()));
        byte[] destination = new byte[22];
        Console.WriteLine(score.TryWriteBytes(destination.AsSpan(1, 19), out int written, true, true));
        Console.WriteLine(written);
        Console.WriteLine(score.TryWriteBytes(destination.AsSpan(1, 20), out written, true, true));
        Console.WriteLine(written);
        Console.WriteLine(new BigInteger(destination.AsSpan(1, written), true, true) == score);
        Console.WriteLine(destination[0] == 0 && destination[21] == 0);
    }

    public static void ScoreRange()
    {
        BigInteger high = BigInteger.Pow(10, 72) + 12345;
        BigInteger low = (BigInteger)Int128.MinValue;
        Console.WriteLine(high.GetByteCount());
        Console.WriteLine(low < 0 && high > (BigInteger)UInt128.MaxValue);
        Console.WriteLine((long)(high % 100000));
        Console.WriteLine((Int128)low == Int128.MinValue);
        try { _ = (UInt128)high; }
        catch (OverflowException) { Console.WriteLine("uint128 overflow"); }
    }

    public static void GenericScore()
    {
        var (score, remainder) = Fold<BigInteger>(137);
        Console.WriteLine(score.GetBitLength());
        Console.WriteLine((int)remainder);
        var narrow = NarrowScore<BigInteger, UInt128>(100);
        Console.WriteLine(narrow == ((UInt128.One << 100) + 19));
        try { _ = NarrowScore<BigInteger, UInt128>(137); }
        catch (OverflowException) { Console.WriteLine("generic UInt128 overflow"); }
    }

    public static void ScoreStorage()
    {
        BigInteger score = (new BigInteger(3) << 170) + 8;
        BigInteger[] saved = [score, default, -score];
        object boxed = saved[0];
        saved[0] += 7;
        Console.WriteLine(boxed.GetType() == typeof(BigInteger));
        Console.WriteLine((BigInteger)boxed == score);
        Console.WriteLine(saved[0] == score + 7 && saved[1].IsZero && saved[2] == -score);
        Console.WriteLine(((IComparable<BigInteger>)boxed).CompareTo(BigInteger.Zero) > 0);
        Console.WriteLine(((IEquatable<BigInteger>)boxed).Equals(score));
        Array copy = new BigInteger[3];
        Array.Copy(saved, copy, 3);
        saved[2] = BigInteger.Zero;
        Console.WriteLine(((BigInteger[])copy)[2] == -score);
        Console.WriteLine((BigInteger)copy.GetValue(2)! == -score);
    }

    public static void ScoreTypeIdentity()
    {
        var type = typeof(BigInteger);
        Console.WriteLine(type.IsValueType && default(BigInteger).GetType() == type);
        Console.WriteLine(type.Assembly.GetName().Name);
        Console.WriteLine(type == Type.GetType(type.AssemblyQualifiedName!));
        Console.WriteLine(type == Type.GetType("System.Numerics.BigInteger, System.Numerics"));
        Console.WriteLine(type == Type.GetType("System.Numerics.BigInteger, netstandard"));
        Console.WriteLine(Type.GetType("System.Numerics.BigInteger, System.Runtime") == null);
        Console.WriteLine(Activator.CreateInstance<BigInteger>().IsZero);
        Console.WriteLine(RuntimeHelpers.GetUninitializedObject(type).GetType() == type);
        var constructed = Activator.CreateInstance(type, new object[] { -127 });
        Console.WriteLine(constructed is BigInteger number && number.Sign == -1);
        Console.WriteLine(typeof(IBinaryInteger<BigInteger>).IsInstanceOfType(constructed));
        Console.WriteLine(RuntimeHelpers.IsReferenceOrContainsReferences<(byte, BigInteger)>());
        try { _ = MemoryMarshal.AsBytes(new BigInteger[2].AsSpan()).Length; }
        catch (ArgumentException) { Console.WriteLine("contains managed references"); }
    }

    public static void ScoreUtf8()
    {
        BigInteger score = ParseUtf8<BigInteger>("340282366920938463463374607431768211465"u8);
        Console.WriteLine(score.GetBitLength());
        byte[] buffer = new byte[41];
        buffer[0] = 0xAA;
        buffer[40] = 0xBB;
        Console.WriteLine(TryFormatUtf8(score, buffer.AsSpan(1, 38), out int count));
        Console.WriteLine(count);
        Console.WriteLine(TryFormatUtf8(score, buffer.AsSpan(1, 39), out count));
        Console.WriteLine(count);
        var formatted = buffer.AsSpan(1, count);
        Console.WriteLine(formatted[0]);
        Console.WriteLine(formatted[count - 1]);
        Console.WriteLine(ParseUtf8<BigInteger>(formatted) == score);
        Console.WriteLine(buffer[0] == 0xAA && buffer[40] == 0xBB);

        byte[] large = new byte[302];
        large[0] = 0xCC;
        large[301] = 0xDD;
        Console.WriteLine(TryFormatUtf8(score, large.AsSpan(1, 300), out count));
        Console.WriteLine(count);
        Console.WriteLine(ParseUtf8<BigInteger>(large.AsSpan(1, count)) == score && large[0] == 0xCC && large[301] == 0xDD);

        Span<char> small = new char[2];
        small[0] = 'x';
        Console.WriteLine(score.TryFormat(small.Slice(1), out count, "D", Invariant));
        Console.WriteLine(count);
        Console.WriteLine(small[0]);
    }

    public static void Utf8ShortDestinationEffects()
    {
        var score = ParseUtf8<BigInteger>("340282366920938463463374607431768211465"u8);
        byte[] buffer = new byte[40];
        buffer[0] = 0xAA;
        buffer[39] = 0xBB;
        Console.WriteLine(TryFormatUtf8(score, buffer.AsSpan(1, 38), out int count));
        Console.WriteLine(count);
#if NET10_0
        Console.WriteLine(buffer[1]);
        Console.WriteLine(buffer[38]);
#endif
        Console.WriteLine(buffer[0] == 0xAA && buffer[39] == 0xBB);
    }

    public static void Utf8DefaultDispatch()
    {
        byte[] bytes = [0x31, 0xFF, 0x32];
        var invalid = bytes.AsSpan(1, 1);
        var score = new BigInteger(91);
        Console.WriteLine(TryParseUtf8<BigInteger>(invalid, out score));
        Console.WriteLine(score.IsZero);
        try { _ = ParseUtf8<BigInteger>(invalid); }
        catch (FormatException) { Console.WriteLine("invalid UTF-8"); }
        Console.WriteLine(ParseUtf8<BigInteger>("340282366920938463463374607431768211465"u8).GetBitLength());
    }

    public static void Utf8DefaultTryParse()
    {
        Console.WriteLine(TryParseUtf8<BigInteger>(" 31 "u8, out var score));
        Console.WriteLine((int)score);
    }

    private static (T, T) Fold<T>(int shift) where T : IBinaryInteger<T>
    {
        T score = ((T.One << shift) + T.CreateChecked(19)) * T.CreateChecked(3);
        return T.DivRem(score, T.CreateChecked(97));
    }

    private static TResult NarrowScore<T, TResult>(int shift)
        where T : IBinaryInteger<T> where TResult : INumberBase<TResult> =>
        TResult.CreateChecked((T.One << shift) + T.CreateChecked(19));

    private static T ParseUtf8<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> => T.Parse(text, Invariant);

    private static bool TryParseUtf8<T>(ReadOnlySpan<byte> text, out T value) where T : IUtf8SpanParsable<T> =>
        T.TryParse(text, Invariant, out value!);

    private static bool TryFormatUtf8<T>(T value, Span<byte> output, out int count) where T : IUtf8SpanFormattable =>
        value.TryFormat(output, out count, "D", Invariant);
}
