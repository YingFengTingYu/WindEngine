using System.Globalization;
using System.Runtime.CompilerServices;

namespace VmSemantics
{
    internal static class ModernRuntimeCases
    {
        internal static int Check()
        {
            var key = new object();
            var table = new ConditionalWeakTable<object, object>();
            var value = table.GetOrCreateValue(key);
            if (!table.TryGetValue(key, out var read) || read != value || !table.Remove(key))
            {
                return -1;
            }

            if (table.GetValue(key, _ => value) != value || table.TryAdd(key, new object()))
            {
                return -2;
            }

            var text = new DefaultInterpolatedStringHandler(0, 2, CultureInfo.InvariantCulture);
            text.AppendFormatted(42, 5, "X2");
            var copy = text;
            copy.AppendLiteral("!");
            string extended = copy.ToStringAndClear();
            string prefix = text.ToString();
            if (extended != "   2A!" || prefix != "   2A")
            {
                throw new InvalidOperationException("Copied interpolation result [" + extended + "], original [" + prefix + "]");
            }

            text.AppendFormatted("x", -3);
            if (text.ToStringAndClear() != "   2Ax  ")
            {
                return -4;
            }

            Span<char> scratch = stackalloc char[4];
            var buffered = new DefaultInterpolatedStringHandler(0, 2, CultureInfo.InvariantCulture, scratch);
            buffered.AppendLiteral("ab");
            if (scratch[0] != 'a' || scratch[1] != 'b')
            {
                return -7;
            }

            buffered.AppendLiteral("longer");
            if (string.Create(CultureInfo.InvariantCulture, ref buffered) != "ablonger")
            {
                return -8;
            }

            if (!ReferenceEquals(typeof(string), Type.GetTypeFromHandle(typeof(string).TypeHandle)) ||
                            new object().GetType() != typeof(object) || new ArgumentException().GetType() != typeof(ArgumentException))
            {
                return -9;
            }

            var encoding = System.Text.Encoding.UTF8;
            Span<byte> utf8 = stackalloc byte[3];
            if (encoding.GetBytes("风".AsSpan(), utf8) != 3 || encoding.GetCharCount(utf8) != 1 ||
                encoding.GetString(utf8) != "风")
            {
                return -10;
            }

            Span<char> chars = stackalloc char[1];
            if (encoding.GetChars(utf8, chars) != 1 || chars[0] != '风')
            {
                return -11;
            }

            using (var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle(-1, false))
            {
                if (!handle.IsInvalid || handle.IsClosed || handle.DangerousGetHandle() != -1)
                {
                    return -12;
                }

                handle.SetHandleAsInvalid();
                if (!handle.IsClosed)
                {
                    return -13;
                }
            }
            var arguments = Environment.GetCommandLineArgs();
            if (arguments.Length == 0)
            {
                return -5;
            }

            var original = arguments[0];
            arguments[0] = "modified in guest";
            return Environment.GetCommandLineArgs()[0] == original ? 42 : -6;
        }
    }
}
