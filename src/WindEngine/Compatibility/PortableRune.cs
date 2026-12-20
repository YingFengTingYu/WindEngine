#if NETSTANDARD2_1
global using Rune = WindEngine.Text.Unicode.PortableRune;
#endif

using System.Buffers;
using System.Collections;
using System.Globalization;

namespace WindEngine.Text.Unicode
{
    /// <summary>A validated Unicode scalar value with a stable representation across all target frameworks.</summary>
    public readonly struct PortableRune : IEquatable<PortableRune>
    {
        public int Value { get; }
        public bool IsBmp => Value <= char.MaxValue;
        public int Utf16SequenceLength => IsBmp ? 1 : 2;
        public static PortableRune ReplacementChar => new(0xFFFD);

        public PortableRune(int value)
        {
            if (!IsValid(value)) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

#if !NETSTANDARD2_1
        public static implicit operator PortableRune(System.Text.Rune rune) => new(rune.Value);
        public static implicit operator System.Text.Rune(PortableRune rune) => new(rune.Value);
#endif

        public static bool IsValid(int value) => (uint)value <= 0x10FFFF && (value < 0xD800 || value > 0xDFFF);

        public static OperationStatus DecodeFromUtf16(ReadOnlySpan<char> text, out PortableRune rune, out int consumed)
        {
            rune = ReplacementChar;
            consumed = 0;
            if (text.IsEmpty) return OperationStatus.NeedMoreData;
            char first = BclCompat.ReadAt(text,0);
            consumed = 1;
            if (!char.IsSurrogate(first))
            {
                rune = new(first);
                return OperationStatus.Done;
            }
            if (!char.IsHighSurrogate(first)) return OperationStatus.InvalidData;
            if (text.Length == 1) return OperationStatus.NeedMoreData;
            if (!char.IsLowSurrogate(BclCompat.ReadAt(text,1))) return OperationStatus.InvalidData;
            rune = new(char.ConvertToUtf32(first, BclCompat.ReadAt(text,1)));
            consumed = 2;
            return OperationStatus.Done;
        }

        public static OperationStatus DecodeLastFromUtf16(ReadOnlySpan<char> text, out PortableRune rune, out int consumed)
        {
            if (text.Length < 2 || !char.IsLowSurrogate(BclCompat.ReadAt(text,^1)) || !char.IsHighSurrogate(BclCompat.ReadAt(text,^2)))
                return DecodeFromUtf16(text.IsEmpty ? text : text[^1..], out rune, out consumed);
            rune = new(char.ConvertToUtf32(BclCompat.ReadAt(text,^2), BclCompat.ReadAt(text,^1)));
            consumed = 2;
            return OperationStatus.Done;
        }

        public int EncodeToUtf16(Span<char> destination)
        {
            if (destination.Length < Utf16SequenceLength) throw new ArgumentException("Destination is too small.", nameof(destination));
            if (IsBmp)
            {
                destination[0] = (char)Value;
                return 1;
            }
            int offset = Value - 0x10000;
            destination[0] = (char)(0xD800 + (offset >> 10));
            destination[1] = (char)(0xDC00 + (offset & 0x3FF));
            return 2;
        }

        public static UnicodeCategory GetUnicodeCategory(PortableRune rune) => rune.IsBmp
            ? CharUnicodeInfo.GetUnicodeCategory((char)rune.Value)
            : CharUnicodeInfo.GetUnicodeCategory(rune.ToString(), 0);
        public override string ToString() => char.ConvertFromUtf32(Value);
        public bool Equals(PortableRune other) => Value == other.Value;
        public override bool Equals(object? obj) => obj is PortableRune rune && Equals(rune);
        public override int GetHashCode() => Value;
        public static bool operator ==(PortableRune a, PortableRune b) => a.Equals(b);
        public static bool operator !=(PortableRune a, PortableRune b) => !a.Equals(b);
    }

}

#if NETSTANDARD2_1
namespace WindEngine.Text.Unicode
{
    internal struct PortableRuneEnumerator : IEnumerable<PortableRune>, IEnumerator<PortableRune>
    {
        private readonly string text;
        private int position;
        public PortableRune Current { get; private set; }
        object IEnumerator.Current => Current;
        public PortableRuneEnumerator(string text) { this.text = text ?? throw new ArgumentNullException(nameof(text)); position = 0; Current = default; }
        public PortableRuneEnumerator GetEnumerator() => new(text);
        IEnumerator<PortableRune> IEnumerable<PortableRune>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public bool MoveNext()
        {
            if (position >= text.Length) return false;
            PortableRune.DecodeFromUtf16(text.AsSpan(position), out var rune, out int consumed);
            position += consumed;
            Current = rune;
            return true;
        }
        public void Reset() { position = 0; Current = default; }
        public void Dispose() { }
    }
}

namespace System.Text
{
    internal ref struct PortableRuneSpanEnumerator
    {
        private ReadOnlySpan<char> remaining;
        public WindEngine.Text.Unicode.PortableRune Current { get; private set; }
        public PortableRuneSpanEnumerator(ReadOnlySpan<char> text) { remaining = text; Current = default; }
        public PortableRuneSpanEnumerator GetEnumerator() => this;
        public bool MoveNext()
        {
            if (remaining.IsEmpty) return false;
            WindEngine.Text.Unicode.PortableRune.DecodeFromUtf16(remaining, out var rune, out int consumed);
            Current = rune;
            remaining = remaining[consumed..];
            return true;
        }
    }

    internal static class PortableRuneExtensions
    {
        internal static WindEngine.Text.Unicode.PortableRuneEnumerator EnumerateRunes(this string text) => new(text);
        internal static PortableRuneSpanEnumerator EnumerateRunes(this ReadOnlySpan<char> text) => new(text);
    }
}
#endif
