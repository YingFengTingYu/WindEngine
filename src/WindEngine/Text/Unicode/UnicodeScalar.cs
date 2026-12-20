using System.Buffers;
using System.Text;

namespace WindEngine.Text.Unicode
{
    public static class UnicodeScalar
    {
        /// <summary>Reads one UTF-16 scalar, substituting U+FFFD for an isolated surrogate.</summary>
        public static PortableRune DecodeRune(ReadOnlySpan<char> text, out int charsConsumed)
        {
            OperationStatus status = PortableRune.DecodeFromUtf16(text, out PortableRune aRune, out charsConsumed);
            if (status == OperationStatus.Done)
            {
                return aRune;
            }

            return PortableRune.ReplacementChar;
        }

        internal static bool IsBidiControl(int scalar) => scalar is 0x061c or 0x200e or 0x200f
            or >= 0x202a and <= 0x202e or >= 0x2066 and <= 0x2069;
    }
}
