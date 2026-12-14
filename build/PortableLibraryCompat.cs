#nullable enable
global using WindEngine.Portability;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using System.Threading;

#if NETSTANDARD2_1
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Field | AttributeTargets.Property)]
    internal sealed class RequiredMemberAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
    internal sealed class CompilerFeatureRequiredAttribute(string featureName) : Attribute
    {
        public string FeatureName { get; } = featureName;
        public bool IsOptional { get; init; }
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    internal sealed class CallerArgumentExpressionAttribute(string parameterName) : Attribute
    {
        public string ParameterName { get; } = parameterName;
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    [AttributeUsage(AttributeTargets.Constructor)]
    internal sealed class SetsRequiredMembersAttribute : Attribute { }
}
#endif

namespace WindEngine.Portability
{
    // Compiled into opt-in runtime libraries. Keep the same fast paths on modern .NET.
    internal static class PortableLibraryCompat
    {
        internal static void ThrowIfNull([System.Diagnostics.CodeAnalysis.NotNull] object? value, [CallerArgumentExpression(nameof(value))] string? name = null)
        {
#if NETSTANDARD2_1
            if (value is null) throw new ArgumentNullException(name);
#else
            ArgumentNullException.ThrowIfNull(value, name);
#endif
        }

        internal static void ThrowIfNullOrWhiteSpace([System.Diagnostics.CodeAnalysis.NotNull] string? value, [CallerArgumentExpression(nameof(value))] string? name = null)
        {
#if NETSTANDARD2_1
            if (value is null) throw new ArgumentNullException(name);
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("The value cannot be empty or whitespace.", name);
#else
            ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
#endif
        }

        internal static void ThrowIfDisposed(bool disposed, object instance)
        {
#if NETSTANDARD2_1
            if (disposed) throw new ObjectDisposedException(instance.GetType().FullName);
#else
            ObjectDisposedException.ThrowIf(disposed, instance);
#endif
        }

        internal static void ThrowIfGreaterThan<T>(T value, T bound, [CallerArgumentExpression(nameof(value))] string? name = null) where T : IComparable<T>
        {
#if NETSTANDARD2_1
            if (value.CompareTo(bound) > 0) throw new ArgumentOutOfRangeException(name, value, $"Must be at most {bound}.");
#else
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, bound, name);
#endif
        }

        internal static void ThrowIfGreaterThanOrEqual<T>(T value, T bound, [CallerArgumentExpression(nameof(value))] string? name = null) where T : IComparable<T>
        {
#if NETSTANDARD2_1
            if (value.CompareTo(bound) >= 0) throw new ArgumentOutOfRangeException(name, value, $"Must be less than {bound}.");
#else
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, bound, name);
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref readonly T ReadAt<T>(ReadOnlySpan<T> span, int index)
        {
#if NETSTANDARD2_1
            // Classic Mono's mscorlib omits the readonly return modifier on its span indexer.
            return ref MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(span), span.Length)[index];
#else
            return ref span[index];
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref readonly T ReadAt<T>(ReadOnlySpan<T> span, Index index) =>
            ref ReadAt(span, index.GetOffset(span.Length));

        internal static TimeSpan GetElapsedTime(long start)
        {
#if NETSTANDARD2_1
            return TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency);
#else
            return Stopwatch.GetElapsedTime(start);
#endif
        }

#if NETSTANDARD2_1
        internal static CancellationTokenRegistration UnsafeRegister(
            this CancellationToken token, Action<object?> callback, object? state)
        {
            if (ExecutionContext.IsFlowSuppressed()) return token.Register(callback, state);
            using (ExecutionContext.SuppressFlow()) return token.Register(callback, state);
        }
#endif

#if NETSTANDARD2_1
        private sealed class ObjectIdentityComparer : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object? x, object? y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }

        internal static IEqualityComparer<object> ReferenceComparer { get; } = new ObjectIdentityComparer();
        internal static Encoding Latin1 { get; } = Encoding.GetEncoding(28591);
        internal static T[] GetEnumValues<T>() where T : struct, Enum => (T[])Enum.GetValues(typeof(T));
        internal static bool IsEnumDefined<T>(T value) where T : struct, Enum => Enum.IsDefined(typeof(T), value);
        internal static float ReadSingleLittleEndian(ReadOnlySpan<byte> bytes) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
        internal static float ReadSingleBigEndian(ReadOnlySpan<byte> bytes) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(bytes));
        internal static T[] AllocateUninitializedArray<T>(int length) => new T[length];
        internal static void ClearArray(Array array) => Array.Clear(array, 0, array.Length);
        internal static ref T GetArrayDataReference<T>(T[] array) => ref MemoryMarshal.GetReference(array.AsSpan());
        internal static void SortPrefix<T>(T[] array, int count) => Array.Sort(array, 0, count);

        internal static void ReadExactly(Stream input, byte[] bytes, int length)
        {
            int offset = 0;
            while (offset < length)
            {
                int read = input.Read(bytes, offset, length - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
        }

        // Used only for the parser's local name cache; no allocations or persisted hash values.
        internal static int GetOrdinalHash(ReadOnlySpan<char> text)
        {
            int hash = 5381;
            // CopyTo is safe on classic Mono builds affected by readonly-span return metadata.
            Span<char> name = text.Length <= 64 ? stackalloc char[text.Length] : new char[text.Length];
            text.CopyTo(name);
            for (int i = 0; i < text.Length; i++) hash = unchecked((hash * 33) ^ name[i]);
            return hash;
        }

        internal static int IndexOfAnyExcept(this ReadOnlySpan<byte> bytes, byte value)
        {
            Span<byte> chunk = stackalloc byte[64];
            for (int offset = 0; offset < bytes.Length;)
            {
                int length = Math.Min(chunk.Length, bytes.Length - offset);
                bytes.Slice(offset, length).CopyTo(chunk);
                for (int i = 0; i < length; i++)
                    if (chunk[i] != value) return offset + i;
                offset += length;
            }
            return -1;
        }

        internal static int IndexOfAnyInRange(this Span<byte> bytes, byte minimum, byte maximum)
        {
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] >= minimum && bytes[i] <= maximum) return i;
            return -1;
        }
#else
        internal static IEqualityComparer<object> ReferenceComparer => ReferenceEqualityComparer.Instance;
        internal static Encoding Latin1 => Encoding.Latin1;
        internal static T[] GetEnumValues<T>() where T : struct, Enum => Enum.GetValues<T>();
        internal static bool IsEnumDefined<T>(T value) where T : struct, Enum => Enum.IsDefined(value);
        internal static float ReadSingleLittleEndian(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadSingleLittleEndian(bytes);
        internal static float ReadSingleBigEndian(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadSingleBigEndian(bytes);
        internal static T[] AllocateUninitializedArray<T>(int length) => GC.AllocateUninitializedArray<T>(length);
        internal static void ClearArray(Array array) => Array.Clear(array);
        internal static ref T GetArrayDataReference<T>(T[] array) => ref MemoryMarshal.GetArrayDataReference(array);
        internal static void SortPrefix<T>(T[] array, int count) => array.AsSpan(0, count).Sort();
        internal static void ReadExactly(Stream input, byte[] bytes, int length) => input.ReadExactly(bytes, 0, length);
        internal static int GetOrdinalHash(ReadOnlySpan<char> text) => string.GetHashCode(text, StringComparison.Ordinal);
#endif
    }
}
