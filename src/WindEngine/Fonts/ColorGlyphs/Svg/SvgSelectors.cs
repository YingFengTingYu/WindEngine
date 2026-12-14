using System.Text;
using System.Xml.Linq;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgStyleResolver;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static partial class SvgSelectors
{
    private const int SelectorDepthLimit = 8;
    private const int SelectorPartLimit = 32;
    private const int SelectorWorkLimit = WorkLimit * 128;
    internal delegate bool SelectorTest(XElement element, SelectorContext context);
    internal enum Relation { Descendant, Child, Adjacent, Sibling }

    internal sealed class SelectorContext
    {
        private readonly Dictionary<XElement, (XElement Previous, XElement Next)> siblings = [];
        internal XElement Scope { get; set; }
        private int work;

        internal void Spend(int count = 1)
        {
            if ((work += count) > SelectorWorkLimit) throw new Unsupported();
        }

        internal XElement Parent(XElement element) => element == Scope ? null : element.Parent;

        internal XElement Sibling(XElement element, bool next)
        {
            if (Parent(element) is not { } parent) return null;
            if (!siblings.TryGetValue(element, out var pair))
            {
                // XElement's backward navigation scans from the beginning of the sibling list.
                XElement previous = null, current = null;
                foreach (var child in parent.Elements())
                {
                    Spend();
                    if (current != null) siblings[current] = (previous, child);
                    previous = current;
                    current = child;
                }
                siblings[current] = (previous, null);
                pair = siblings[element];
            }
            return next ? pair.Next : pair.Previous;
        }
    }

    internal sealed record Selector(Compound[] Parts, (int Ids, int Classes, int Types) Specificity)
    {
        internal static Selector[] ParseList(string input, int depth = 0, bool forgiving = false)
        {
            if (depth > SelectorDepthLimit) return null;
            var selectors = new List<Selector>();
            int start = 0, count = 0;
            foreach (int end in CssSeparators(input, ",").Append(input.Length))
            {
                if (++count > (depth == 0 ? WorkLimit : SelectorPartLimit)) return null;
                var selector = Parse(input.AsSpan(start, end - start).Trim(), depth);
                if (selector != null) selectors.Add(selector);
                else if (!forgiving) return null;
                start = end + 1;
            }
            return selectors.ToArray();
        }

        private static Selector Parse(ReadOnlySpan<char> input, int depth)
        {
            int at = 0;
            (int Ids, int Classes, int Types) specificity = default;
            var parts = new List<Compound>();
            var relation = Relation.Descendant;
            while (at < input.Length)
            {
                if (parts.Count >= SelectorPartLimit) return null;
                int start = at;
                string type = Identifier(input, ref at);
                if (type != null) specificity.Types++;
                else if (BclCompat.ReadAt(input,at) == '*') at++;
                var tests = new List<SelectorTest>();
                while (at < input.Length && BclCompat.ReadAt(input,at) is '#' or '.' or '[' or ':')
                {
                    if (tests.Count >= SelectorPartLimit) return null;
                    char kind = BclCompat.ReadAt(input,at++);
                    var test = ReadSimpleSelector(input, ref at, depth, kind, out var weight);
                    if (test == null) return null;
                    tests.Add(test);
                    specificity.Ids += weight.Ids;
                    specificity.Classes += weight.Classes;
                    specificity.Types += weight.Types;
                }
                if (at == start) return null;
                parts.Add(new(type, tests.ToArray(), relation));
                if (at == input.Length) break;

                bool whitespace = SkipCssSpaces(input, ref at);
                if (at == input.Length) break;
                relation = BclCompat.ReadAt(input,at) switch
                {
                    '>' => Relation.Child,
                    '+' => Relation.Adjacent,
                    '~' => Relation.Sibling,
                    _ => Relation.Descendant
                };
                if (relation != Relation.Descendant)
                {
                    at++;
                    SkipCssSpaces(input, ref at);
                }
                else if (!whitespace) return null;
                if (at == input.Length) return null;
            }
            return parts.Count == 0 ? null : new(parts.ToArray(), specificity);
        }

        internal bool Matches(XElement element, SelectorContext context)
        {
            int last = Parts.Length - 1;
            context.Spend();
            if (!Parts[last].Matches(element, context)) return false;
            if (last == 0) return true;
            return MatchesLeft(element, last, context, []);
        }

        private bool MatchesLeft(XElement element, int index, SelectorContext context,
            Dictionary<(XElement, int), bool> visited)
        {
            var relation = Parts[index].Relation;
            bool siblings = relation is Relation.Adjacent or Relation.Sibling;
            for (var candidate = Related(element); candidate != null; candidate = Related(candidate))
            {
                context.Spend();
                var key = (candidate, index - 1);
                if (!visited.TryGetValue(key, out bool match))
                {
                    match = Parts[index - 1].Matches(candidate, context) &&
                        (index == 1 || MatchesLeft(candidate, index - 1, context, visited));
                    visited[key] = match;
                }
                if (match) return true;
                if (relation is Relation.Adjacent or Relation.Child) break;
            }
            return false;

            XElement Related(XElement current) => siblings ? context.Sibling(current, next: false) : context.Parent(current);
        }
    }

    internal sealed record Compound(string Type, SelectorTest[] Tests, Relation Relation)
    {
        internal bool Matches(XElement element, SelectorContext context)
        {
            if (Type != null && element.Name.LocalName != Type) return false;
            foreach (var test in Tests)
            {
                context.Spend();
                if (!test(element, context)) return false;
            }
            return true;
        }
    }

    private static SelectorTest ReadSimpleSelector(ReadOnlySpan<char> input, ref int at, int depth, char kind,
        out (int Ids, int Classes, int Types) weight)
    {
        weight = kind == '#' ? (1, 0, 0) : (0, 1, 0);
        if (kind == '[') return ReadAttributeSelector(input, ref at);
        var name = Identifier(input, ref at);
        if (name == null) return null;
        if (kind == '#') return (e, _) => (string)e.Attribute("id") == name;
        if (kind == '.') return (e, context) =>
        {
            string classes = (string)e.Attribute("class");
            context.Spend((classes?.Length ?? 0) / 16);
            return HasCssToken(classes, name, false);
        };
        return ReadPseudoClass(input, ref at, depth, name.ToLowerInvariant(), ref weight);
    }

    private static (int, int, int) GreatestSpecificity(Selector[] selectors)
    {
        (int, int, int) greatest = default;
        foreach (var selector in selectors)
            if (selector.Specificity.CompareTo(greatest) > 0) greatest = selector.Specificity;
        return greatest;
    }

    private static bool MatchesAny(Selector[] selectors, XElement element, SelectorContext context)
    {
        foreach (var selector in selectors)
            if (selector.Matches(element, context)) return true;
        return false;
    }

    private static bool SkipCssSpaces(ReadOnlySpan<char> input, ref int at)
    {
        int start = at;
        while (at < input.Length && CssSpace(BclCompat.ReadAt(input,at))) at++;
        return at != start;
    }

    private static string Identifier(ReadOnlySpan<char> input, ref int at)
    {
        int start = at;
        if (at == input.Length) return null;
        if (!IdentifierStart(input, at) &&
            (BclCompat.ReadAt(input,at) != '-' || at + 1 == input.Length || BclCompat.ReadAt(input,at + 1) != '-' && !IdentifierStart(input, at + 1)))
            return null;

        StringBuilder decoded = null;
        while (at < input.Length)
        {
            char c = BclCompat.ReadAt(input,at);
            if (c == '\\' && ValidEscape(input, at))
            {
                (decoded ??= new()).Append(input[start..at]);
                ReadEscape(input, ref at, decoded);
                start = at;
            }
            else if (NameStart(c) || c is '-' or >= '0' and <= '9') at++;
            else break;
        }
        return decoded == null ? input[start..at].ToString() : decoded.Append(input[start..at]).ToString();
    }

    private static string CssString(ReadOnlySpan<char> input, ref int at)
    {
        char quote = BclCompat.ReadAt(input,at++);
        var decoded = new StringBuilder();
        while (at < input.Length)
        {
            char c = BclCompat.ReadAt(input,at);
            if (c == quote) { at++; return decoded.ToString(); }
            if (CssNewline(c)) return null;
            if (c != '\\') { decoded.Append(c); at++; continue; }
            if (ValidEscape(input, at)) ReadEscape(input, ref at, decoded);
            else if (at + 1 == input.Length) return null;
            else
            {
                at += 2;
                if (BclCompat.ReadAt(input,at - 1) == '\r' && at < input.Length && BclCompat.ReadAt(input,at) == '\n') at++;
            }
        }
        return null;
    }

    private static void ReadEscape(ReadOnlySpan<char> input, ref int at, StringBuilder decoded)
    {
        at++;
        if (!Uri.IsHexDigit(BclCompat.ReadAt(input,at)))
        {
            decoded.Append(BclCompat.ReadAt(input,at++));
            return;
        }
        int scalar = 0, digits = 0;
        while (at < input.Length && digits++ < 6 && Uri.IsHexDigit(BclCompat.ReadAt(input,at)))
            scalar = scalar * 16 + Uri.FromHex(BclCompat.ReadAt(input,at++));
        if (at < input.Length && CssSpace(BclCompat.ReadAt(input,at)))
        {
            if (BclCompat.ReadAt(input,at++) == '\r' && at < input.Length && BclCompat.ReadAt(input,at) == '\n') at++;
        }
        decoded.Append(scalar != 0 && Rune.IsValid(scalar) ? char.ConvertFromUtf32(scalar) : "\ufffd");
    }

    private static bool IdentifierStart(ReadOnlySpan<char> input, int at) =>
        NameStart(BclCompat.ReadAt(input,at)) || BclCompat.ReadAt(input,at) == '\\' && ValidEscape(input, at);

    private static bool ValidEscape(ReadOnlySpan<char> input, int at) => at + 1 < input.Length && !CssNewline(BclCompat.ReadAt(input,at + 1));
    private static bool NameStart(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or >= '\u0080';
    private static bool CssNewline(char c) => c is '\n' or '\r' or '\f';
    internal static bool CssSpace(char c) => c is ' ' or '\t' || CssNewline(c);

    private static bool HasCssToken(string text, string name, bool ignoreCase)
    {
        if (name.Length == 0) return false;
        var tokens = text.AsSpan();
        int at = 0;
        while (at < tokens.Length)
        {
            SkipCssSpaces(tokens, ref at);
            int start = at;
            while (at < tokens.Length && !CssSpace(BclCompat.ReadAt(tokens,at))) at++;
            if (CssEquals(tokens[start..at], name, ignoreCase)) return true;
        }
        return false;
    }
}
