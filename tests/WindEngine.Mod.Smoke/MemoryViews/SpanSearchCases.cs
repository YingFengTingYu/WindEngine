using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Globalization;

public static partial class MemoryViews
{
    public static void SpanSearchIndices()
    {
        nuint[] words = [8, 0, 9, 0, 7, 0, 8];
        var slice = words.AsSpan(1, 5);
        ReadOnlySpan<nuint> read = slice;
        Require(slice.IndexOfAnyExcept((nuint)0) == 1 && read.LastIndexOfAnyExcept((nuint)0) == 3, "relative indices");
        Require(slice.ContainsAnyExcept((nuint)0) && !read[..1].ContainsAnyExcept((nuint)0), "contains");
        Require(read[..0].IndexOfAnyExcept((nuint)0) == -1 && read[..1].LastIndexOfAnyExcept((nuint)0) == -1, "no match");
        Console.WriteLine("pass:SpanSearchIndices");
    }

    public static void SpanTrimAliases()
    {
        uint[] words = [42, 0, 0, 9, 0, 17];
        var slice = words.AsSpan(1, 4);
        Require(slice.TrimStart(0u).Length == 2 && slice.TrimEnd(0u).Length == 3, "trim length");
        var center = slice.Trim(0u);
        center[0] = 27;
        ReadOnlySpan<uint> read = slice;
        Require(center.Length == 1 && words[3] == 27 && read.Trim(0u)[0] == 27, "write through result");
        var zeros = read[..2];
        Require(Unsafe.AreSame(ref MemoryMarshal.GetReference(zeros[2..]), ref MemoryMarshal.GetReference(zeros.TrimStart(0u))) &&
            Unsafe.AreSame(ref MemoryMarshal.GetReference(zeros), ref MemoryMarshal.GetReference(zeros.TrimEnd(0u))), "all-trimmed empty location");
        Require(words[0] == 42 && words[5] == 17, "neighbor elements");
        Console.WriteLine("pass:SpanTrimAliases");
    }

    private sealed class Threshold(int threshold) : IEquatable<Threshold?>
    {
        public int Limit { get; } = threshold;
        public bool Equals(Threshold? other) => other == null || other.Limit <= Limit;
    }

    public static void SpanEqualityDirection()
    {
        var threshold = new Threshold(5);
        Threshold?[] tokens = [null, new Threshold(1), new Threshold(8), null];
        var slice = tokens.AsSpan();
        // Trim calls the needle's IEquatable implementation even for a null array element.
        Require(slice.TrimStart(threshold).Length == 2 && slice.Trim(threshold).Length == 1, "needle equality");
        Require(slice.Trim((Threshold?)null).Length == 2, "null needle");
        ReadOnlySpan<Threshold?> read = slice[1..3];
        Require(read.IndexOfAnyExcept(threshold) == 0 && read.LastIndexOfAnyExcept(threshold) == 0, "element equality");
        Console.WriteLine("pass:SpanEqualityDirection");
    }

    public static void NativeIntegerLimits()
    {
        int width = IntPtr.Size * 8;
        Require(nuint.MaxValue == unchecked((nuint)(-1)) && nuint.MinValue == 0, "unsigned bounds");
        Require(nint.MinValue == ((nint)1 << (width - 1)) && nint.MaxValue == ~nint.MinValue, "signed bounds");
        Console.WriteLine("pass:NativeIntegerLimits");
    }

    public static void SpanArrayRanges()
    {
        uint[] words = [9, 4, 5, 17];
        words.AsSpan(1..^1)[1] = 37;
        Require(words.AsSpan(^2)[0] == 37 && "score".AsSpan(^2..)[0] == 'r', "offset and alias");
        uint[]? missing = null;
        Require(missing.AsSpan(default(Range)).IsEmpty && missing.AsSpan(Index.Start).IsEmpty, "null zero range");
        Require(Expect<ArgumentNullException>(() => missing.AsSpan(..), "null array and open range").ParamName == "array", "array parameter");
        string? label = null;
        Require(Expect<ArgumentOutOfRangeException>(() => label.AsSpan(^0), "null string and from end").ParamName == "startIndex", "string index");
        Require(Expect<ArgumentNullException>(() => label.AsSpan(..), "null string and open range").ParamName == "text", "string range");
        object[] covariant = new string[1];
        Expect<ArrayTypeMismatchException>(() => covariant.AsSpan(7..9), "array type before bounds");
        Console.WriteLine("pass:SpanArrayRanges");
    }

    private sealed class FormatSource : IFormatProvider
    {
        public int Requests;
        public object? GetFormat(Type? requested)
        {
            Requests++;
            return requested == typeof(NumberFormatInfo) ? CultureInfo.InvariantCulture.NumberFormat : null;
        }
    }

    public static void NumericFormatProviders()
    {
        var source = new FormatSource();
        var info = NumberFormatInfo.GetInstance(source);
        Require(source.Requests == 1 && ReferenceEquals(info, CultureInfo.InvariantCulture.NumberFormat), "provider selection");
        Require(ReferenceEquals(NumberFormatInfo.GetInstance(info), info) &&
            ReferenceEquals(NumberFormatInfo.GetInstance(null), NumberFormatInfo.CurrentInfo), "direct and ambient provider");
        var groups = info.NumberGroupSizes;
        groups[0] = 8;
        Require(info.NumberGroupSizes[0] == 3 && info.PercentDecimalSeparator == ".", "array copy and percent format");
        Console.WriteLine("pass:NumericFormatProviders");
    }
}
