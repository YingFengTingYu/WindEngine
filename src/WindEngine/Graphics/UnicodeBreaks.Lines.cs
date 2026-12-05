using static WindEngine.LineClass;

namespace WindEngine;

internal static partial class UnicodeBreaks
{
    private readonly record struct Token(int Scalar, LineClass Class, int Offset, bool EndsWithJoiner, int RegionalCount);
    internal static bool[] Opportunities(string text)
    {
        var breaks = new bool[text.Length + 1];
        breaks[^1] = true;
        var tokens = new List<Token>(text.Length);
        int regional = 0;
        for (int offset = 0; offset < text.Length;)
        {
            int scalar = Font.DecodeRune(text.AsSpan(offset), out int length).Value;
            var kind = UnicodeTextData.LineBreak(scalar);
            kind = kind switch { AI or SG or XX => AL, CJ => NS, SA => UnicodeTextData.Category(scalar) is 1 or 2 ? CM : AL, _ => kind };
            bool joiner = kind == ZWJ;
            if (kind is CM or ZWJ)
            {
                // LB9 collapses the combining sequence for all subsequent context rules.
                if (tokens.Count != 0 && tokens[^1].Class is not (BK or CR or LF or NL or SP or ZW))
                {
                    tokens[^1] = tokens[^1] with { EndsWithJoiner = joiner };
                    offset += length;
                    continue;
                }
                kind = AL; scalar = 'A';
            }
            regional = kind == RI ? regional + 1 : 0;
            tokens.Add(new(scalar, kind, offset, joiner, regional));
            offset += length;
        }
        for (int i = 1; i < tokens.Count; i++) breaks[tokens[i].Offset] = Allows(tokens, i);
        return breaks;
    }

    private static bool Allows(List<Token> t, int i)
    {
        var left = t[i - 1];
        var right = t[i];
        LineClass l = left.Class, r = right.Class;
        LineClass At(int n) => (uint)n < t.Count ? t[n].Class : XX; // XX is resolved by LB1; here it denotes sot/eot.
        static bool East(Token token) => UnicodeTextData.EastAsian(token.Scalar);
        static bool Letter(LineClass c) => c is AL or HL;
        static bool Hangul(LineClass c) => c is JL or JV or JT or H2 or H3;
        static bool Aksara(Token token) => token.Class is AK or AS || token.Scalar == 0x25cc;

        if (l == CR && r == LF) return false;
        if (l is BK or CR or LF or NL) return true;
        if (r is BK or CR or LF or NL or SP or ZW) return false;
        int nonspace = i - 1;
        while (nonspace >= 0 && At(nonspace) == SP) nonspace--;
        LineClass beforeSpaces = At(nonspace);
        if (beforeSpaces == ZW) return true;
        if (left.EndsWithJoiner || l == WJ || r == WJ || l == GL) return false;
        if (r == GL && l is not (SP or BA or HY)) return false;
        if (r is CL or CP or EX or SY || beforeSpaces == OP) return false;
        if (beforeSpaces == QU && UnicodeTextData.Category(t[nonspace].Scalar) == 3 &&
            At(nonspace - 1) is XX or BK or CR or LF or NL or OP or QU or GL or SP or ZW) return false;
        if (r == QU && UnicodeTextData.Category(right.Scalar) == 4 &&
            At(i + 1) is XX or SP or GL or WJ or CL or QU or CP or EX or IS or SY or BK or CR or LF or NL or ZW) return false;
        if (l == SP && r == IS && At(i + 1) == NU) return true;
        if (r == IS || beforeSpaces is CL or CP && r == NS || beforeSpaces == B2 && r == B2) return false;
        if (l == SP) return true;
        if (r == QU && (UnicodeTextData.Category(right.Scalar) != 3 || !East(left) || i + 1 == t.Count || !East(t[i + 1]))) return false;
        if (l == QU && (UnicodeTextData.Category(left.Scalar) != 4 || !East(right) || i < 2 || !East(t[i - 2]))) return false;
        if (l == CB || r == CB) return true;
        if ((l == HY || left.Scalar == 0x2010) && r == AL && At(i - 2) is XX or BK or CR or LF or NL or SP or ZW or CB or GL) return false;
        if (r is BA or HY or NS || l == BB || At(i - 2) == HL && (l == HY || l == BA && !East(left)) && r != HL) return false;
        if (l == SY && r == HL || r == IN) return false;
        if (Letter(l) && r == NU || l == NU && Letter(r)) return false;
        if (l == PR && r is ID or EB or EM || l is ID or EB or EM && r == PO) return false;
        if (l is PR or PO && Letter(r) || Letter(l) && r is PR or PO) return false;
        if (r is PO or PR or NU)
        {
            int k = i - 1;
            if (r != NU && At(k) is CL or CP) k--;
            while (At(k) is SY or IS) k--;
            if (At(k) == NU) return false;
        }
        if (l is PO or PR && (r == NU || r == OP && (At(i + 1) == NU || At(i + 1) == IS && At(i + 2) == NU))) return false;
        if (l is HY or IS && r == NU) return false;
        if (l == JL && r is JL or JV or H2 or H3 || l is JV or H2 && r is JV or JT || l is JT or H3 && r == JT) return false;
        if (Hangul(l) && r == PO || l == PR && Hangul(r) || Letter(l) && Letter(r)) return false;
        if (l == AP && Aksara(right) || Aksara(left) && r is VF or VI ||
            i >= 2 && Aksara(t[i - 2]) && l == VI && (r == AK || right.Scalar == 0x25cc) ||
            Aksara(left) && Aksara(right) && At(i + 1) == VF) return false;
        if (l == IS && Letter(r) || (Letter(l) || l == NU) && r == OP && !East(right) ||
            l == CP && !East(left) && (Letter(r) || r == NU)) return false;
        if (l == RI && r == RI && (left.RegionalCount & 1) != 0) return false;
        if (r == EM && (l == EB || UnicodeTextData.Pictographic(left.Scalar) && UnicodeTextData.Category(left.Scalar) == 0)) return false;
        return true;
    }
}
