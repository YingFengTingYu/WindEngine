using static WindEngine.Text.Unicode.GraphemeClass;

namespace WindEngine.Text.Unicode;

internal enum GraphemeClass : byte { Other, CR, LF, Control, Extend, ZWJ, RI, Prepend, SpacingMark, L, V, T, LV, LVT }
internal enum LineClass : byte { XX, AI, AK, AL, AP, AS, B2, BA, BB, BK, CB, CJ, CL, CM, CP, CR, EB, EM, EX, GL, H2, H3, HH, HL, HY, ID, IN, IS, JL, JT, JV, LF, NL, NS, NU, OP, PO, PR, QU, RI, SA, SG, SP, SY, VF, VI, WJ, ZW, ZWJ }

internal static partial class UnicodeBreaks
{
    internal static IEnumerable<(int Start, int Length)> Elements(string text)
    {
        for (int i = 0; i < text.Length;)
        {
            int length = GraphemeLength(text.AsSpan(i));
            yield return (i, length);
            i += length;
        }
    }
    internal static int[] Starts(string text) => Elements(text).Select(e => e.Start).ToArray();

    internal static int GraphemeLength(ReadOnlySpan<char> text)
    {
        GraphemeClass previous = Other;
        bool pictographic = false, afterJoiner = false;
        bool afterLinker = false;
        int ri = 0, at = 0;
        while (at < text.Length)
        {
            int scalar = UnicodeScalar.DecodeRune(text[at..], out int consumed).Value;
            var current = UnicodeTextData.Grapheme(scalar);
            int conjunct = UnicodeTextData.Indic(scalar);
            bool pict = UnicodeTextData.Pictographic(scalar);
            if (at > 0)
            {
                bool keep = previous == CR && current == LF;
                if (previous is not (CR or LF or Control) && current is not (CR or LF or Control))
                {
                    keep = previous == L && current is L or V or LV or LVT
                        || previous is LV or V && current is V or T
                        || previous is LVT or T && current == T
                        || current is Extend or ZWJ or SpacingMark || previous == Prepend
                        || afterLinker && conjunct == 1 || afterJoiner && pict
                        || current == RI && (ri & 1) != 0;
                }
                if (!keep) break;
            }
            afterJoiner = current == ZWJ && pictographic;
            pictographic = pict || current == Extend && pictographic;
            ri = current == RI ? ri + 1 : 0;
            afterLinker = conjunct == 3 || conjunct == 2 && afterLinker;
            previous = current;
            at += consumed;
        }
        return at;
    }
}
