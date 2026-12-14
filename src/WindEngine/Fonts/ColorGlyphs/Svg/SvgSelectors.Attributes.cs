using System.Xml.Linq;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static partial class SvgSelectors
{
    private enum AttributeMatch { Exists, Equals, Word, Language, Prefix, Suffix, Contains }

    private static SelectorTest ReadAttributeSelector(ReadOnlySpan<char> input, ref int at)
    {
        SkipCssSpaces(input, ref at);
        bool anyNamespace = input[at..].StartsWith("*|");
        if (anyNamespace) at += 2;
        else if (at < input.Length && BclCompat.ReadAt(input,at) == '|') at++;
        string name = Identifier(input, ref at);
        if (name == null) return null;
        SkipCssSpaces(input, ref at);
        if (at == input.Length) return null;

        string expected = null;
        var match = AttributeMatch.Exists;
        bool ignoreCase = false;
        if (BclCompat.ReadAt(input,at) != ']')
        {
            match = BclCompat.ReadAt(input,at++) switch
            {
                '=' => AttributeMatch.Equals,
                '~' => AttributeMatch.Word,
                '|' => AttributeMatch.Language,
                '^' => AttributeMatch.Prefix,
                '$' => AttributeMatch.Suffix,
                '*' => AttributeMatch.Contains,
                _ => AttributeMatch.Exists
            };
            if (match == AttributeMatch.Exists || at == input.Length) return null;
            if (match != AttributeMatch.Equals && BclCompat.ReadAt(input,at++) != '=') return null;
            SkipCssSpaces(input, ref at);
            if (at == input.Length) return null;
            expected = BclCompat.ReadAt(input,at) is '\'' or '"' ? CssString(input, ref at) : Identifier(input, ref at);
            if (expected == null) return null;
            SkipCssSpaces(input, ref at);
            if (at == input.Length) return null;
            if (BclCompat.ReadAt(input,at) != ']')
            {
                var flag = Identifier(input, ref at);
                ignoreCase = flag is "i" or "I";
                if (!ignoreCase && flag is not ("s" or "S")) return null;
                SkipCssSpaces(input, ref at);
            }
        }
        if (at == input.Length || BclCompat.ReadAt(input,at++) != ']') return null;
        if (match == AttributeMatch.Contains && ignoreCase) expected = LowerAscii(expected);

        return (element, context) =>
        {
            foreach (var attribute in element.Attributes())
            {
                context.Spend();
                if (attribute.IsNamespaceDeclaration || attribute.Name.LocalName != name ||
                    !anyNamespace && attribute.Name.Namespace != XNamespace.None) continue;
                if (match == AttributeMatch.Exists) return true;
                context.Spend(attribute.Value.Length / 16);
                if (MatchesAttributeValue(attribute.Value, expected, match, ignoreCase)) return true;
            }
            return false;
        };
    }

    private static bool MatchesAttributeValue(string value, string expected, AttributeMatch match, bool ignoreCase)
    {
        var text = value.AsSpan();
        int length = expected.Length;
        if (length > text.Length) return false;
        return match switch
        {
            AttributeMatch.Equals => CssEquals(text, expected, ignoreCase),
            AttributeMatch.Word => HasCssToken(value, expected, ignoreCase),
            AttributeMatch.Language => (text.Length == length || BclCompat.ReadAt(text,length) == '-') && CssEquals(text[..length], expected, ignoreCase),
            AttributeMatch.Prefix => length > 0 && CssEquals(text[..length], expected, ignoreCase),
            AttributeMatch.Suffix => length > 0 && CssEquals(text[^length..], expected, ignoreCase),
            AttributeMatch.Contains => length > 0 && (ignoreCase ? LowerAscii(value) : value).Contains(expected, StringComparison.Ordinal),
            _ => false
        };
    }

    private static string LowerAscii(string text)
    {
        if (text.AsSpan().IndexOfAnyInRange('A', 'Z') < 0) return text;
        return string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = AsciiLower(source[i]);
        });
    }

    private static bool CssEquals(ReadOnlySpan<char> a, ReadOnlySpan<char> b, bool ignoreCase)
    {
        if (!ignoreCase) return a.SequenceEqual(b);
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (AsciiLower(BclCompat.ReadAt(a,i)) != AsciiLower(BclCompat.ReadAt(b,i))) return false;
        return true;
    }

    private static char AsciiLower(char c) => c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
}
