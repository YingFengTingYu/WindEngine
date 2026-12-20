#if ILBACKPORT
// The phone converter cannot lower nullable attributes on generic constraints.
#nullable disable annotations
#endif
global using WindEngine.Compatibility;

using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WindEngine.Compatibility;

// The portable target lacks these APIs. Keep the original BCL fast paths on modern runtimes.
internal static class BclCompat
{
    public const double Tau = 2 * Math.PI;
    public const float TauF = 2 * MathF.PI;
#if NETSTANDARD2_1
    public const int MaxArrayLength = 0x7FFFFFC7;
    public static ValueTask CompletedValueTask => default;
    public static ReadOnlyDictionary<string, string> EmptyStringDictionary { get; } = new(new Dictionary<string, string>());
    public static IEqualityComparer<object> ReferenceComparer { get; } = new ObjectReferenceComparer();
    public static string ProcessPath
    {
        get { using var process = Process.GetCurrentProcess(); return process.MainModule?.FileName; }
    }

    private sealed class ObjectReferenceComparer : IEqualityComparer<object>
    {
        bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
        int IEqualityComparer<object>.GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
    }

    private static int HexDigit(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => throw new FormatException("Invalid hexadecimal character.")
    };

    private static async Task LimitedForEachAsync<T>(IReadOnlyList<T> data, ParallelOptions options, Func<T, CancellationToken, ValueTask> body)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(options.CancellationToken);
        var token = cancellation.Token;
        int cursor = -1;
        int concurrency = options.MaxDegreeOfParallelism > 0 ? options.MaxDegreeOfParallelism : Environment.ProcessorCount;
        var workers = new Task[Math.Min(concurrency, data.Count)];
        for (int i = 0; i < workers.Length; i++) workers[i] = Task.Run(Work);
        await Task.WhenAll(workers).ConfigureAwait(false);
        async Task Work()
        {
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int index = Interlocked.Increment(ref cursor);
                    if (index >= data.Count) return;
                    await body(data[index], token).ConfigureAwait(false);
                }
            }
            catch { cancellation.Cancel(); throw; }
        }
    }
#else
    public static int MaxArrayLength => Array.MaxLength;
    public static ValueTask CompletedValueTask => ValueTask.CompletedTask;
    public static ReadOnlyDictionary<string, string> EmptyStringDictionary => ReadOnlyDictionary<string, string>.Empty;
    public static IEqualityComparer<object> ReferenceComparer => ReferenceEqualityComparer.Instance;
    public static string ProcessPath => Environment.ProcessPath;
#endif

    public static string Concat(IEnumerable<string> values) => string.Concat(values);
    public static string Concat(string a, string b, string c) => string.Concat(a, b, c);
    public static void Clear(Array value, int index, int length) => Array.Clear(value, index, length);

    public static void ThrowIfNull(object value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value is null) throw new ArgumentNullException(name);
#else
        ArgumentNullException.ThrowIfNull(value, name);
#endif
    }

    public static void ThrowIfNullOrWhiteSpace(string value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        ThrowIfNull(value, name);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("The value must not be empty.", name);
#else
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
#endif
    }

    public static void ThrowIfNullOrEmpty(string value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        ThrowIfNull(value, name);
        if (string.IsNullOrEmpty(value)) throw new ArgumentException("The value must not be empty.", name);
#else
        ArgumentException.ThrowIfNullOrEmpty(value, name);
#endif
    }

    public static void ThrowIfDisposed(bool condition, object instance)
    {
#if NETSTANDARD2_1
        if (condition) throw new ObjectDisposedException(instance.GetType().FullName);
#else
        ObjectDisposedException.ThrowIf(condition, instance);
#endif
    }

    public static void ThrowIfNegativeOrZero(int value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value <= 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
#endif
    }

    public static void ThrowIfNegativeOrZero(double value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value <= 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
#endif
    }

    public static void ThrowIfNegativeOrZero(float value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value <= 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
#endif
    }

    public static void ThrowIfNegativeOrZero(long value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value <= 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
#endif
    }

    public static void ThrowIfNegative(int value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value < 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegative(value, name);
#endif
    }

    public static void ThrowIfNegative(double value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value < 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegative(value, name);
#endif
    }

    public static void ThrowIfNegative(float value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value < 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegative(value, name);
#endif
    }

    public static void ThrowIfNegative(long value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value < 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfNegative(value, name);
#endif
    }

    public static void ThrowIfZero(int value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value == 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfZero(value, name);
#endif
    }

    public static void ThrowIfZero(uint value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value == 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfZero(value, name);
#endif
    }

    public static void ThrowIfZero(long value, [CallerArgumentExpression(nameof(value))] string name = null)
    {
#if NETSTANDARD2_1
        if (value == 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfZero(value, name);
#endif
    }

    public static void ThrowIfLessThan<T>(T value, T other, [CallerArgumentExpression(nameof(value))] string name = null) where T : IComparable<T>
    {
#if NETSTANDARD2_1
        if (value.CompareTo(other) < 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfLessThan(value, other, name);
#endif
    }

    public static void ThrowIfGreaterThanOrEqual<T>(T value, T other, [CallerArgumentExpression(nameof(value))] string name = null) where T : IComparable<T>
    {
#if NETSTANDARD2_1
        if (value.CompareTo(other) >= 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, other, name);
#endif
    }

    public static void ThrowIfGreaterThan<T>(T value, T other, [CallerArgumentExpression(nameof(value))] string name = null) where T : IComparable<T>
    {
#if NETSTANDARD2_1
        if (value.CompareTo(other) > 0) throw new ArgumentOutOfRangeException(name, value, "Value is out of range.");
#else
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, other, name);
#endif
    }

    public static T[] AllocateUninitializedArray<T>(int length)
    {
#if NETSTANDARD2_1
        return new T[length];
#else
        return GC.AllocateUninitializedArray<T>(length);
#endif
    }

    public static void Clear(Array value)
    {
#if NETSTANDARD2_1
        Array.Clear(value, 0, value.Length);
#else
        Array.Clear(value);
#endif
    }

    public static void MoveFile(string source, string destination, bool overwrite = false)
    {
#if NETSTANDARD2_1
        if (overwrite && File.Exists(destination)) File.Replace(source, destination, null);
        else
        {
            try { File.Move(source, destination); }
            catch (IOException) when (overwrite && File.Exists(destination)) { File.Replace(source, destination, null); }
        }
#else
        File.Move(source, destination, overwrite);
#endif
    }

    public static float Lerp(float a, float b, float t)
    {
#if NETSTANDARD2_1
        return a * (1 - t) + b * t;
#else
        return float.Lerp(a, b, t);
#endif
    }

    public static float Hypot(float a, float b)
    {
#if NETSTANDARD2_1
        return (float)Hypot((double)a, b);
#else
        return float.Hypot(a, b);
#endif
    }

    public static double Hypot(double a, double b)
    {
#if NETSTANDARD2_1
        a = Math.Abs(a); b = Math.Abs(b);
        if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
        if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
        double scale = Math.Max(a, b);
        if (scale == 0) return 0;
        a /= scale; b /= scale;
        return scale * Math.Sqrt(a * a + b * b);
#else
        return double.Hypot(a, b);
#endif
    }

    public static float CopySign(float value, float sign)
    {
#if NETSTANDARD2_1
        return BitConverter.Int32BitsToSingle((BitConverter.SingleToInt32Bits(value) & int.MaxValue) | (BitConverter.SingleToInt32Bits(sign) & int.MinValue));
#else
        return MathF.CopySign(value, sign);
#endif
    }

    public static (float Sin, float Cos) SinCos(float angle)
    {
#if NETSTANDARD2_1
        return (MathF.Sin(angle), MathF.Cos(angle));
#else
        return MathF.SinCos(angle);
#endif
    }

    public static (double Sin, double Cos) SinCos(double angle)
    {
#if NETSTANDARD2_1
        return (Math.Sin(angle), Math.Cos(angle));
#else
        return Math.SinCos(angle);
#endif
    }

    public static float Log2(float value)
    {
#if NETSTANDARD2_1
        return MathF.Log(value, 2);
#else
        return MathF.Log2(value);
#endif
    }

    public static float BitDecrement(float value)
    {
#if NETSTANDARD2_1
        if (float.IsNaN(value) || float.IsNegativeInfinity(value)) return value;
        if (value == 0) return -float.Epsilon;
        return BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value) + (value > 0 ? -1 : 1));
#else
        return MathF.BitDecrement(value);
#endif
    }

    public static bool IsAsciiDigit(char c)
    {
#if NETSTANDARD2_1
        return (uint)(c - '0') <= 9;
#else
        return char.IsAsciiDigit(c);
#endif
    }

    public static bool IsAsciiLetter(char c)
    {
#if NETSTANDARD2_1
        return (uint)((c | 32) - 'a') <= 25;
#else
        return char.IsAsciiLetter(c);
#endif
    }

    public static bool IsAsciiLetterOrDigit(char c)
    {
#if NETSTANDARD2_1
        return IsAsciiLetter(c) || IsAsciiDigit(c);
#else
        return char.IsAsciiLetterOrDigit(c);
#endif
    }

    public static string ToHexString(ReadOnlySpan<byte> bytes)
    {
#if NETSTANDARD2_1
        return BitConverter.ToString(bytes.ToArray()).Replace("-", "");
#else
        return Convert.ToHexString(bytes);
#endif
    }

    public static byte[] FromHexString(string text)
    {
#if NETSTANDARD2_1
        if ((text.Length & 1) != 0) throw new FormatException("Expected an even number of hex digits.");
        var data = new byte[text.Length / 2];
        for (int i = 0; i < data.Length; ++i) data[i] = (byte)((HexDigit(text[i * 2]) << 4) | HexDigit(text[i * 2 + 1]));
        return data;
#else
        return Convert.FromHexString(text);
#endif
    }

    public static TimeSpan GetElapsedTime(long start, long stop)
    {
#if NETSTANDARD2_1
        return TimeSpan.FromTicks((long)((stop - start) * (TimeSpan.TicksPerSecond / (double)Stopwatch.Frequency)));
#else
        return Stopwatch.GetElapsedTime(start, stop);
#endif
    }

    public static TimeSpan GetElapsedTime(long start)
    {
#if NETSTANDARD2_1
        return GetElapsedTime(start, Stopwatch.GetTimestamp());
#else
        return Stopwatch.GetElapsedTime(start);
#endif
    }

    public static bool IsPow2(int n)
    {
#if NETSTANDARD2_1
        return n > 0 && (n & (n - 1)) == 0;
#else
        return BitOperations.IsPow2(n);
#endif
    }

    public static bool IsPow2(uint n)
    {
#if NETSTANDARD2_1
        return n != 0 && (n & (n - 1)) == 0;
#else
        return BitOperations.IsPow2(n);
#endif
    }

    public static int PopCount(uint value)
    {
#if NETSTANDARD2_1
        int n = 0;
        while (value != 0) { value &= value - 1; n++; }
        return n;
#else
        return BitOperations.PopCount(value);
#endif
    }

    public static uint RoundUpToPowerOf2(uint value)
    {
#if NETSTANDARD2_1
        value--;
        value |= value >> 1; value |= value >> 2; value |= value >> 4; value |= value >> 8; value |= value >> 16;
        return value + 1;
#else
        return BitOperations.RoundUpToPowerOf2(value);
#endif
    }

    public static float ReadSingleLittleEndian(ReadOnlySpan<byte> data)
    {
#if NETSTANDARD2_1
        return BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data));
#else
        return BinaryPrimitives.ReadSingleLittleEndian(data);
#endif
    }

    public static void WriteSingleLittleEndian(Span<byte> data, float value)
    {
#if NETSTANDARD2_1
        BinaryPrimitives.WriteInt32LittleEndian(data, BitConverter.SingleToInt32Bits(value));
#else
        BinaryPrimitives.WriteSingleLittleEndian(data, value);
#endif
    }

    public static double ReadDoubleLittleEndian(ReadOnlySpan<byte> data)
    {
#if NETSTANDARD2_1
        return BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(data));
#else
        return BinaryPrimitives.ReadDoubleLittleEndian(data);
#endif
    }

    public static void WriteDoubleLittleEndian(Span<byte> data, double value)
    {
#if NETSTANDARD2_1
        BinaryPrimitives.WriteInt64LittleEndian(data, BitConverter.DoubleToInt64Bits(value));
#else
        BinaryPrimitives.WriteDoubleLittleEndian(data, value);
#endif
    }

    public static ushort ReverseEndianness(ushort value)
    {
        return BinaryPrimitives.ReverseEndianness(value);
    }

    public static void ReverseEndianness(ReadOnlySpan<ushort> source, Span<ushort> destination)
    {
#if NETSTANDARD2_1
        if (destination.Length < source.Length) throw new ArgumentException("Destination is too small.", nameof(destination));
        // These overloads are used only for an in-place swap. Handle overlap as well.
        if (source.Overlaps(destination, out int offset) && offset > 0)
            for (int i = source.Length - 1; i >= 0; i--) destination[i] = ReverseEndianness(BclCompat.ReadAt(source,i));
        else
            for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(BclCompat.ReadAt(source,i));
#else
        BinaryPrimitives.ReverseEndianness(source, destination);
#endif
    }

    public static int ReverseEndianness(int value)
    {
        return BinaryPrimitives.ReverseEndianness(value);
    }

    public static void ReverseEndianness(ReadOnlySpan<int> source, Span<int> destination)
    {
#if NETSTANDARD2_1
        if (destination.Length < source.Length) throw new ArgumentException("Destination is too small.", nameof(destination));
        // These overloads are used only for an in-place swap. Handle overlap as well.
        if (source.Overlaps(destination, out int offset) && offset > 0)
            for (int i = source.Length - 1; i >= 0; i--) destination[i] = ReverseEndianness(BclCompat.ReadAt(source,i));
        else
            for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(BclCompat.ReadAt(source,i));
#else
        BinaryPrimitives.ReverseEndianness(source, destination);
#endif
    }

    public static uint ReverseEndianness(uint value)
    {
        return BinaryPrimitives.ReverseEndianness(value);
    }

    public static void ReverseEndianness(ReadOnlySpan<uint> source, Span<uint> destination)
    {
#if NETSTANDARD2_1
        if (destination.Length < source.Length) throw new ArgumentException("Destination is too small.", nameof(destination));
        // These overloads are used only for an in-place swap. Handle overlap as well.
        if (source.Overlaps(destination, out int offset) && offset > 0)
            for (int i = source.Length - 1; i >= 0; i--) destination[i] = ReverseEndianness(BclCompat.ReadAt(source,i));
        else
            for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(BclCompat.ReadAt(source,i));
#else
        BinaryPrimitives.ReverseEndianness(source, destination);
#endif
    }

    public static byte[] HashData(ReadOnlySpan<byte> value)
    {
#if NETSTANDARD2_1
        using var hash = SHA256.Create();
        return hash.ComputeHash(value.ToArray());
#else
        return SHA256.HashData(value);
#endif
    }

    public static void HashData(ReadOnlySpan<byte> value, Span<byte> destination)
    {
#if NETSTANDARD2_1
        using var hash = SHA256.Create();
        if (!hash.TryComputeHash(value, destination, out _)) throw new ArgumentException("Destination is too small.", nameof(destination));
#else
        SHA256.HashData(value, destination);
#endif
    }

    public static T[] GetEnumValues<T>() where T : struct, Enum
    {
#if NETSTANDARD2_1
        return (T[])Enum.GetValues(typeof(T));
#else
        return Enum.GetValues<T>();
#endif
    }

    public static bool IsEnumDefined<T>(T value) where T : struct, Enum
    {
#if NETSTANDARD2_1
        return Enum.IsDefined(typeof(T), value);
#else
        return Enum.IsDefined(value);
#endif
    }

    public static ValueTask<T> FromCanceled<T>(CancellationToken cancellation)
    {
#if NETSTANDARD2_1
        return new ValueTask<T>(Task.FromCanceled<T>(cancellation));
#else
        return ValueTask.FromCanceled<T>(cancellation);
#endif
    }

    public static ValueTask FromCanceled(CancellationToken cancellation)
    {
#if NETSTANDARD2_1
        return new ValueTask(Task.FromCanceled(cancellation));
#else
        return ValueTask.FromCanceled(cancellation);
#endif
    }

    public static string TrimEndingDirectorySeparator(string path)
    {
#if NETSTANDARD2_1
        return path.Length > Path.GetPathRoot(path).Length && (path[^1] == Path.DirectorySeparatorChar || path[^1] == Path.AltDirectorySeparatorChar) ? path[..^1] : path;
#else
        return Path.TrimEndingDirectorySeparator(path);
#endif
    }

    public static bool IsWindows()
    {
#if NETSTANDARD2_1
        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
#else
        return OperatingSystem.IsWindows();
#endif
    }

    public static bool IsIOS()
    {
#if NETSTANDARD2_1
        return RuntimeInformation.IsOSPlatform(OSPlatform.Create("IOS"));
#else
        return OperatingSystem.IsIOS();
#endif
    }

    public static unsafe void* Alloc(nuint bytes)
    {
#if NETSTANDARD2_1
        return (void*)Marshal.AllocHGlobal((IntPtr)checked((nint)bytes));
#else
        return NativeMemory.Alloc(bytes);
#endif
    }

    public static unsafe void Free(void* pointer)
    {
#if NETSTANDARD2_1
        Marshal.FreeHGlobal((IntPtr)pointer);
#else
        NativeMemory.Free(pointer);
#endif
    }

    public static string Concat(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
#if NETSTANDARD2_1
        return string.Concat(a.ToString(), b.ToString());
#else
        return string.Concat(a, b);
#endif
    }

    public static string Concat(ReadOnlySpan<char> a, ReadOnlySpan<char> b, ReadOnlySpan<char> c)
    {
#if NETSTANDARD2_1
        return string.Concat(a.ToString(), b.ToString(), c.ToString());
#else
        return string.Concat(a, b, c);
#endif
    }

    public static int HashChars(ReadOnlySpan<char> text)
    {
#if NETSTANDARD2_1
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in BclCompat.ReadOnlyItems(text)) hash = (hash ^ c) * 16777619;
            return (int)hash;
        }
#else
        return string.GetHashCode(text);
#endif
    }

    public static Task ForEachAsync<T>(IReadOnlyList<T> data, ParallelOptions options, Func<T, CancellationToken, ValueTask> body)
    {
#if NETSTANDARD2_1
        return LimitedForEachAsync(data, options, body);
#else
        return Parallel.ForEachAsync(data, options, body);
#endif
    }

    public static float ReadHalfAsSingle(ReadOnlySpan<byte> data)
    {
#if NETSTANDARD2_1
        return TextureHalf.ToSingle(BinaryPrimitives.ReadUInt16LittleEndian(data));
#else
        return (float)BinaryPrimitives.ReadHalfLittleEndian(data);
#endif
    }

    public static ReadOnlySpan<T> AsReadOnlySpan<T>(in T value, int count) =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in value), count);

    public static bool EqualEntries(KeyValuePair<string, int>[] left, KeyValuePair<string, int>[] right)
    {
#if NETSTANDARD2_1
        if (left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++)
            if (left[i].Key != right[i].Key || left[i].Value != right[i].Value) return false;
        return true;
#else
        return left.AsSpan().SequenceEqual(right);
#endif
    }

    public static void ValidateBufferArguments(byte[] buffer, int offset, int count)
    {
        ThrowIfNull(buffer);
        ThrowIfNegative(offset);
        ThrowIfNegative(count);
        if (buffer.Length - offset < count) throw new ArgumentException("Offset and count are outside the buffer.");
    }

    public static void ValidateCopyToArguments(Stream destination, int bufferSize)
    {
        ThrowIfNull(destination);
        ThrowIfNegativeOrZero(bufferSize);
        if (!destination.CanWrite)
        {
            if (!destination.CanRead) throw new ObjectDisposedException(destination.GetType().FullName);
            throw new NotSupportedException("Destination is not writable.");
        }
    }

    public static float Component(System.Numerics.Vector3 v, int i) => i switch
    {
        0 => v.X, 1 => v.Y, 2 => v.Z, _ => throw new IndexOutOfRangeException()
    };

    public static float Component(Vector4 v, int i) => i switch
    {
        0 => v.X, 1 => v.Y, 2 => v.Z, 3 => v.W, _ => throw new IndexOutOfRangeException()
    };

    public static void SetComponent(ref System.Numerics.Vector3 v, int i, float value)
    {
        switch (i)
        {
            case 0: v.X = value; break;
            case 1: v.Y = value; break;
            case 2: v.Z = value; break;
            default: throw new IndexOutOfRangeException();
        }
    }

    public static void SetComponent(ref Vector4 v, int i, float value)
    {
        switch (i)
        {
            case 0: v.X = value; break;
            case 1: v.Y = value; break;
            case 2: v.Z = value; break;
            case 3: v.W = value; break;
            default: throw new IndexOutOfRangeException();
        }
    }

#if NETSTANDARD2_1
    public static void MoveListItem<T>(List<T> list, int from, int to)
    {
        if (from == to) return;
        T item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }
#endif

    // Classic Mono exposes the readonly Span<T> indexer with a different metadata
    // signature than the .NET Standard reference assembly. GetReference is shared
    // by both; preserve bounds checks and the readonly return contract.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly T PinReadOnly<T>(ReadOnlySpan<T> span)
    {
        if (span.IsEmpty) return ref Unsafe.NullRef<T>();
        return ref MemoryMarshal.GetReference(span);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly T ReadAt<T>(ReadOnlySpan<T> span, int index)
    {
#if NETSTANDARD2_1
        if ((uint)index >= (uint)span.Length) throw new IndexOutOfRangeException();
        return ref Unsafe.Add(ref MemoryMarshal.GetReference(span), index);
#else
        return ref span[index];
#endif
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly T ReadAt<T>(ReadOnlySpan<T> span, Index index) =>
        ref ReadAt(span, index.GetOffset(span.Length));

#if NETSTANDARD2_1
    public static ReadOnlyItemsEnumerator<T> ReadOnlyItems<T>(ReadOnlySpan<T> span) => new(span);

    public ref struct ReadOnlyItemsEnumerator<T>
    {
        private readonly ReadOnlySpan<T> span;
        private int index;
        public ReadOnlyItemsEnumerator(ReadOnlySpan<T> span) { this.span = span; index = -1; }
        public readonly ReadOnlyItemsEnumerator<T> GetEnumerator() => this;
        public bool MoveNext() => ++index < span.Length;
        public readonly ref readonly T Current => ref ReadAt(span, index);
    }
#else
    public static ReadOnlySpan<T> ReadOnlyItems<T>(ReadOnlySpan<T> span) => span;
#endif
}
