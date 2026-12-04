using System.Text;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private static readonly Encoding BigEndianUtf32 = new UTF32Encoding(bigEndian: true, byteOrderMark: true);

        private static bool TryEncodingCodePage(MethodReference method, object?[] args, out object? result)
        {
            result = null;
            if (method.HasThis || method.FullName != "System.Text.Encoding System.Text.Encoding::GetEncoding(System.Int32)" ||
                !ValidScalarSignature(method) || args is not [int codepage])
            {
                return false;
            }

            // Encoding.GetEncoding first consults process-wide providers, including for code page zero.
            // A mod uses only the built-in modern .NET encodings without consulting those providers.
            result = codepage switch
            {
                0 => Encoding.Default,
                1200 => Encoding.Unicode,
                1201 => Encoding.BigEndianUnicode,
                12000 => Encoding.UTF32,
                12001 => BigEndianUtf32,
                20127 => Encoding.ASCII,
                28591 => Encoding.Latin1,
                65001 => Encoding.UTF8,
                < 0 or > 65535 => throw new ArgumentOutOfRangeException(nameof(codepage), "Valid values are between 0 and 65535, inclusive."),
                1 or 2 or 3 or 42 => throw new ArgumentException($"{codepage} is not a supported code page.", nameof(codepage)),
                65000 => throw new NotSupportedException("UTF-7 is disabled for mods."),
                _ => throw new NotSupportedException($"No data is available for encoding {codepage} in the mod.")
            };
            return true;
        }
    }
}
