using System.Globalization;
using System.Xml.Linq;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static partial class SvgSelectors
{
    private static SelectorTest ReadPseudoClass(ReadOnlySpan<char> input, ref int at, int depth, string name,
        ref (int Ids, int Classes, int Types) weight)
    {
        if (at == input.Length || BclCompat.ReadAt(input,at) != '(')
        {
            return name switch
            {
                "root" or "scope" => (e, _) => e.Parent == null,
                "empty" => IsEmptyElement,
                "first-child" => (e, context) => IsEdge(e, context, false, false),
                "last-child" => (e, context) => IsEdge(e, context, true, false),
                "only-child" => (e, context) => IsEdge(e, context, false, false) && IsEdge(e, context, true, false),
                "first-of-type" => (e, context) => IsEdge(e, context, false, true),
                "last-of-type" => (e, context) => IsEdge(e, context, true, true),
                "only-of-type" => (e, context) => IsEdge(e, context, false, true) && IsEdge(e, context, true, true),
                // Static glyphs have no interaction or fragment-target state.
                "hover" or "active" or "focus" or "focus-visible" or "focus-within" or "visited" or "target" => (_, _) => false,
                _ => null
            };
        }
        var argument = PseudoArgument(input, ref at);
        if (argument == null) return null;
        if (name is "is" or "where" or "not")
        {
            bool negate = name == "not";
            var choices = Selector.ParseList(argument, depth + 1, forgiving: !negate);
            if (choices == null) return null;
            weight = name == "where" ? default : GreatestSpecificity(choices);
            return (e, context) => MatchesAny(choices, e, context) != negate;
        }
        if (name is "nth-child" or "nth-last-child" or "nth-of-type" or "nth-last-of-type")
        {
            bool reverse = name is "nth-last-child" or "nth-last-of-type";
            bool ofType = name is "nth-of-type" or "nth-last-of-type";
            var nth = ReadNth(argument, depth, reverse, ofType);
            if (nth == null) return null;
            if (nth.Filter != null)
            {
                weight = GreatestSpecificity(nth.Filter);
                weight.Classes++;
            }
            return nth.Matches;
        }
        return null;
    }

    private static bool IsEmptyElement(XElement element, SelectorContext context)
    {
        foreach (var child in element.Nodes())
        {
            context.Spend();
            if (child is XElement or XText { Value.Length: > 0 }) return false;
        }
        return true;
    }

    private static bool IsEdge(XElement element, SelectorContext context, bool last, bool ofType)
    {
        for (var peer = context.Sibling(element, last); peer != null; peer = context.Sibling(peer, last))
        {
            context.Spend();
            if (!ofType || peer.Name == element.Name) return false;
        }
        return true;
    }

    private static string PseudoArgument(ReadOnlySpan<char> input, ref int at)
    {
        int start = ++at, depth = 1;
        char quote = '\0';
        for (; at < input.Length; at++)
        {
            char c = BclCompat.ReadAt(input,at);
            if (c == '\\') { at++; continue; }
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c is '"' or '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return input[start..at++].ToString();
        }
        return null;
    }

    private sealed record NthSelector(int Step, int Offset, bool Reverse, bool OfType, Selector[] Filter)
    {
        internal bool Matches(XElement element, SelectorContext context)
        {
            if (Filter != null && !MatchesAny(Filter, element, context)) return false;
            int index = 1;
            for (var peer = context.Sibling(element, Reverse); peer != null; peer = context.Sibling(peer, Reverse))
            {
                context.Spend();
                if (OfType && peer.Name != element.Name || Filter != null && !MatchesAny(Filter, peer, context)) continue;
                index++;
            }
            if (Step == 0) return index == Offset;
            long delta = (long)index - Offset;
            return delta % Step == 0 && delta / Step >= 0;
        }
    }

    private static NthSelector ReadNth(string argument, int depth, bool reverse, bool ofType)
    {
        var expression = argument.AsSpan().Trim();
        Selector[] filter = null;
        for (int i = 1; i + 2 < expression.Length; i++)
        {
            if (!CssSpace(BclCompat.ReadAt(expression,i - 1)) || !CssSpace(BclCompat.ReadAt(expression,i + 2)) ||
                !expression.Slice(i, 2).Equals("of", StringComparison.OrdinalIgnoreCase)) continue;
            if (ofType || (filter = Selector.ParseList(expression[(i + 2)..].ToString(), depth + 1)) == null) return null;
            expression = expression[..i].TrimEnd();
            break;
        }
        return ReadAnPlusB(expression, out int step, out int offset) ? new(step, offset, reverse, ofType, filter) : null;
    }

    private static bool ReadAnPlusB(ReadOnlySpan<char> expression, out int step, out int offset)
    {
        step = 0;
        offset = 0;
        if (expression.Equals("odd", StringComparison.OrdinalIgnoreCase) || expression.Equals("even", StringComparison.OrdinalIgnoreCase))
        {
            step = 2;
            offset = expression.Length == 3 ? 1 : 0;
            return true;
        }
        const NumberStyles signed = NumberStyles.AllowLeadingSign;
        var culture = CultureInfo.InvariantCulture;
        int n = expression.IndexOfAny('n', 'N');
        if (n < 0) return int.TryParse(expression, signed, culture, out offset);
        var coefficient = expression[..n];
        if (coefficient.IsEmpty || coefficient.SequenceEqual("+")) step = 1;
        else if (coefficient.SequenceEqual("-")) step = -1;
        else if (!int.TryParse(coefficient, signed, culture, out step)) return false;
        var tail = expression[(n + 1)..].TrimStart();
        if (tail.IsEmpty) return true;
        if (BclCompat.ReadAt(tail,0) is not ('+' or '-')) return false;
        if (!long.TryParse(tail[1..].TrimStart(), NumberStyles.None, culture, out long absolute)) return false;
        long signedOffset = BclCompat.ReadAt(tail,0) == '-' ? -absolute : absolute;
        if (signedOffset is < int.MinValue or > int.MaxValue) return false;
        offset = (int)signedOffset;
        return true;
    }
}
