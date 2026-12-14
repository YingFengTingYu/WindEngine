using System.Runtime.CompilerServices;
using System.Text;

namespace Lua.Internal
{
    static class StringHelper
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ReadOnlySpan<char> Slice(string s, int i, int j)
        {
            if (i < 0)
            {
                i = s.Length + i + 1;
            }

            if (j < 0)
            {
                j = s.Length + j + 1;
            }

            if (i < 1)
            {
                i = 1;
            }

            if (j > s.Length)
            {
                j = s.Length;
            }

            return i > j ? "" : s.AsSpan()[(i - 1)..j];
        }

        public static string Escape(ReadOnlySpan<char> str)
        {
            ValueStringBuilder builder = new(str.Length);

            for (var i = 0; i < str.Length; i++)
            {
                var c = PortableLibraryCompat.ReadAt(str, i);

                switch (c)
                {
                    case '\a':
                        builder.Append("\\7");
                        break;
                    case '\b':
                        builder.Append("\\8");
                        break;
                    case '\f':
                        builder.Append("\\12");
                        break;
                    case '\n':
                        builder.Append("\\\n");
                        break;
                    case '\r':
                        builder.Append("\\13");
                        break;
                    case '\t':
                        builder.Append("\\9");
                        break;
                    case '\v':
                        builder.Append("\\11");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\"':
                        builder.Append("\\\"");
                        break;
                    case '\'':
                        builder.Append("\\\'");
                        break;
                    default:
                        builder.Append(c);
                        break;
                }
            }

            return builder.ToString();
        }
    }
}
