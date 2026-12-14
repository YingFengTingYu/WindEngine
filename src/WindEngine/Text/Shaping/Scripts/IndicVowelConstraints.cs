using System.Text;
using WindEngine.Text.Unicode;

namespace WindEngine.Text.Shaping.Scripts;

// Matches the USE IndicShapingInvalidCluster sequences in the source text, before
// canonical composition, so an inserted dotted circle never becomes an editing stop.
internal struct IndicVowelConstraints
{
    private int previous, previousPrevious;

    internal string Expand(string source, ReadOnlySpan<int> scalars)
    {
        StringBuilder result = null;
        int copied = 0, offset = 0;
        foreach (int scalar in BclCompat.ReadOnlyItems(scalars))
        {
            if (scalar is >= 0x0900 and <= 0x0dff or >= 0x11000 and <= 0x116ff)
            {
                if (IsPair(previous, scalar) || previousPrevious == 0x0930 && previous == 0x094d && scalar == 0x0907)
                {
                    result ??= new StringBuilder(source.Length + 1);
                    result.Append(source.AsSpan(copied, offset - copied)).Append('\u25cc');
                    copied = offset;
                    // A matched pair consumes its last scalar. Longer rules with
                    // an already-invalid prefix use that first break.
                    previousPrevious = previous = 0;
                }
                else
                {
                    previousPrevious = previous;
                    previous = scalar;
                }
            }
            else if (previous != 0 && !UnicodeTextData.DefaultIgnorable(scalar))
                previousPrevious = previous = 0;
            offset += scalar > 0xffff ? 2 : 1;
        }
        return result == null ? source : result.Append(source.AsSpan(copied)).ToString();
    }

    // Microsoft USE IndicShapingInvalidCluster.txt, 2019-11-08 revision.
    private static bool IsPair(int first, int last) => first switch
    {
        0x0905 => last is 0x093a or 0x093b or 0x093e or 0x0945 or 0x0946 or 0x0949 or 0x094a or 0x094b or 0x094c or 0x094f or 0x0956 or 0x0957,
        0x0906 => last is 0x093a or 0x0945 or 0x0946 or 0x0947 or 0x0948,
        0x0909 => last is 0x0941,
        0x090f => last is 0x0945 or 0x0946 or 0x0947,
        0x0985 => last is 0x09be,
        0x098b => last is 0x09c3,
        0x098c => last is 0x09e2,
        0x0a05 => last is 0x0a3e or 0x0a48 or 0x0a4c,
        0x0a72 => last is 0x0a3f or 0x0a40 or 0x0a47,
        0x0a73 => last is 0x0a41 or 0x0a42 or 0x0a4b,
        0x0a85 => last is 0x0abe or 0x0ac5 or 0x0ac7 or 0x0ac8 or 0x0ac9 or 0x0acb or 0x0acc,
        0x0ac5 => last is 0x0abe,
        0x0b05 => last is 0x0b3e,
        0x0b0f => last is 0x0b57,
        0x0b13 => last is 0x0b57,
        0x0b85 => last is 0x0bc2,
        0x0c12 => last is 0x0c4c or 0x0c55,
        0x0c3f => last is 0x0c55,
        0x0c46 => last is 0x0c55,
        0x0c4a => last is 0x0c55,
        0x0c89 => last is 0x0cbe,
        0x0c8b => last is 0x0cbe,
        0x0c92 => last is 0x0ccc,
        0x0d07 => last is 0x0d57,
        0x0d09 => last is 0x0d57,
        0x0d0e => last is 0x0d46,
        0x0d12 => last is 0x0d3e or 0x0d57,
        0x0d85 => last is 0x0dcf or 0x0dd0 or 0x0dd1,
        0x0d8b => last is 0x0ddf,
        0x0d8d => last is 0x0dd8,
        0x0d8f => last is 0x0ddf,
        0x0d91 => last is 0x0dca or 0x0dd9 or 0x0dda or 0x0ddc or 0x0ddd or 0x0dde,
        0x0d94 => last is 0x0ddf,
        0x11005 => last is 0x11038,
        0x1100b => last is 0x1103e,
        0x1100f => last is 0x11042,
        0x11200 => last is 0x1122c or 0x11231 or 0x11233,
        0x11206 => last is 0x1122c,
        0x1122c => last is 0x11230 or 0x11231,
        0x11240 => last is 0x1122e,
        0x112b0 => last is 0x112e0 or 0x112e5 or 0x112e6 or 0x112e7 or 0x112e8,
        0x11481 => last is 0x114b0,
        0x1148b => last is 0x114ba,
        0x1148d => last is 0x114ba,
        0x114aa => last is 0x114b5 or 0x114b6,
        0x11600 => last is 0x11639 or 0x1163a,
        0x11601 => last is 0x11639 or 0x1163a,
        0x11680 => last is 0x116ad or 0x116b4 or 0x116b5,
        0x11686 => last is 0x116b2,
        _ => false
    };
}
