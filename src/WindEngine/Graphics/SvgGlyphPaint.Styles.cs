using System.Text;
using System.Xml.Linq;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private Dictionary<(XElement Element, XElement Scope), Dictionary<string, CssValue>> elementStyles;
    private StyleSheet styleSheet;
    private XElement selectorScope;
    private int styleWork;

    internal readonly record struct CssPriority(bool Important, bool Inline, (int Ids, int Classes, int Types) Specificity, int Order)
        : IComparable<CssPriority>
    {
        public int CompareTo(CssPriority other) =>
            (Important, Inline, Specificity, Order).CompareTo((other.Important, other.Inline, other.Specificity, other.Order));
    }

    internal readonly record struct CssValue(string Value, CssPriority Priority);
    private readonly record struct CssDeclaration(string Name, string Value, bool Important, int Order);
    private readonly record struct CssRule(Selector Selector, CssDeclaration[] Declarations);

    private CssValue Declaration(XElement element, string name)
    {
        if (styleSheet.HasRules || element.Attribute("style") != null)
        {
            var key = (element, selectorScope);
            if (!(elementStyles ??= []).TryGetValue(key, out var values))
                elementStyles[key] = values = styleSheet.Read(element, selectorScope, ref styleWork);
            if (values != null && values.TryGetValue(name, out var value)) return value;
        }
        return new((string)element.Attribute(name), default);
    }

    private string Property(XElement element, string name) => Declaration(element, name).Value;

    private static readonly HashSet<string> StyledProperties = new(StringComparer.Ordinal)
    {
        "fill", "color", "fill-opacity", "fill-rule", "clip-rule", "visibility", "image-rendering",
        "stroke", "stroke-width", "stroke-opacity", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit",
        "stroke-dasharray", "stroke-dashoffset", "opacity", "display", "filter", "clip-path",
        "stop-color", "stop-opacity", "color-interpolation", "x", "y", "width", "height", "mask-type",
        "mask", "mask-image", "mask-mode", "mask-composite", "mask-position", "mask-size", "mask-repeat", "mask-origin", "mask-clip"
    };

    internal sealed class StyleSheet
    {
        private readonly CssRule[] rules;
        internal bool HasRules => rules.Length > 0;

        internal StyleSheet(XElement document)
        {
            var result = new List<CssRule>();
            int order = 0;
            foreach (var style in document.Descendants(document.Name.Namespace + "style"))
            {
                string type = ((string)style.Attribute("type"))?.Trim();
                string media = ((string)style.Attribute("media"))?.Trim();
                if (!string.IsNullOrEmpty(type) && !type.Equals("text/css", StringComparison.OrdinalIgnoreCase) ||
                    !string.IsNullOrEmpty(media) && !media.Equals("all", StringComparison.OrdinalIgnoreCase)) continue;
                string css = StripCssComments(style.Value);
                int start = 0, body = 0, depth = 0;
                bool nested = false;
                foreach (int at in CssSeparators(css, "{};"))
                {
                    switch (css[at])
                    {
                        case '{':
                            if (depth++ == 0) { body = at + 1; nested = false; }
                            else nested = true;
                            break;
                        case ';' when depth == 0:
                            start = at + 1;
                            break;
                        case '}' when depth == 0:
                            start = at + 1;
                            break;
                        case '}' when --depth == 0:
                            string head = css[start..(body - 1)].Trim();
                            start = at + 1;
                            if (nested || head.Length == 0 || head[0] == '@') break;
                            var declarations = CssDeclarations(css[body..at], ref order);
                            if (declarations.Length == 0) break;
                            int selectorStart = 0;
                            foreach (int selectorEnd in CssSeparators(head, ",").Append(head.Length))
                            {
                                var selector = Selector.Parse(head.AsSpan(selectorStart, selectorEnd - selectorStart).Trim());
                                selectorStart = selectorEnd + 1;
                                if (selector == null) continue;
                                if (result.Count >= WorkLimit) throw new Unsupported();
                                result.Add(new(selector, declarations));
                            }
                            break;
                    }
                }
            }
            rules = result.ToArray();
        }

        internal Dictionary<string, CssValue> Read(XElement element, XElement scope, ref int work)
        {
            Dictionary<string, CssValue> values = null;
            foreach (var rule in rules)
            {
                if (!rule.Selector.Matches(element, scope, ref work)) continue;
                if ((work += rule.Declarations.Length) > WorkLimit * 128) throw new Unsupported();
                foreach (var declaration in rule.Declarations)
                    Apply(declaration, inline: false, rule.Selector.Specificity);
            }
            if ((string)element.Attribute("style") is { } style)
            {
                int order = 0;
                foreach (var declaration in CssDeclarations(StripCssComments(style), ref order))
                    Apply(declaration, inline: true, default);
            }
            return values;

            void Apply(CssDeclaration declaration, bool inline, (int, int, int) specificity)
            {
                var priority = new CssPriority(declaration.Important, inline, specificity, declaration.Order);
                values ??= new(StringComparer.Ordinal);
                if (priority.CompareTo(values.GetValueOrDefault(declaration.Name).Priority) > 0)
                    values[declaration.Name] = new(declaration.Value, priority);
            }
        }
    }

    private static CssDeclaration[] CssDeclarations(string style, ref int order)
    {
        var declarations = new List<CssDeclaration>();
        int start = 0;
        foreach (int end in CssSeparators(style, ";").Append(style.Length))
        {
            var declaration = style.AsSpan(start, end - start);
            start = end + 1;
            int colon = declaration.IndexOf(':');
            if (colon <= 0) continue;
            string name = declaration[..colon].Trim().ToString().ToLowerInvariant();
            if (!StyledProperties.Contains(name)) continue;
            var value = declaration[(colon + 1)..].Trim();
            int bang = value.LastIndexOf('!');
            bool important = bang >= 0 && value[(bang + 1)..].Trim().Equals("important", StringComparison.OrdinalIgnoreCase);
            if (important) value = value[..bang].TrimEnd();
            if (value.IsEmpty) continue;
            if (++order > WorkLimit) throw new Unsupported();
            declarations.Add(new(name, value.ToString(), important, order));
        }
        return declarations.ToArray();
    }

    // Quoted strings and functional values can contain CSS delimiters, including in data URLs.
    private static IEnumerable<int> CssSeparators(string css, string separators)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = 0; i < css.Length; i++)
        {
            char c = css[i];
            if (c == '\\') { i++; continue; }
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c is '\'' or '"') quote = c;
            else if (c is '(' or '[') depth++;
            else if (c is ')' or ']') depth = Math.Max(0, depth - 1);
            else if (depth == 0 && separators.Contains(c)) yield return i;
        }
    }

    private static string StripCssComments(string css)
    {
        if (!css.Contains("/*", StringComparison.Ordinal)) return css;
        StringBuilder result = null;
        int start = 0;
        char quote = '\0';
        for (int i = 0; i < css.Length; i++)
        {
            char c = css[i];
            if (c == '\\') { i++; continue; }
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c is '\'' or '"') quote = c;
            else if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                (result ??= new()).Append(css, start, i - start);
                int end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return result.ToString();
                start = end + 2;
                i = start - 1;
            }
        }
        return result == null ? css : result.Append(css, start, css.Length - start).ToString();
    }

    private sealed record Selector(Compound[] Parts, (int Ids, int Classes, int Types) Specificity)
    {
        internal static Selector Parse(ReadOnlySpan<char> input)
        {
            int ids = 0, classes = 0, types = 0, at = 0;
            var parts = new List<Compound>();
            bool child = false;
            while (at < input.Length)
            {
                if (parts.Count >= 32) return null;
                int start = at;
                var name = Identifier(input, ref at);
                if (name != null) types++;
                else if (input[at] == '*') at++;
                var terms = new List<(char Kind, string Name)>();
                while (at < input.Length && input[at] is '#' or '.')
                {
                    char kind = input[at++];
                    string term = Identifier(input, ref at);
                    if (term == null || terms.Count >= 32) return null;
                    if (kind == '#') ids++;
                    else classes++;
                    terms.Add((kind, term));
                }
                if (at == start) return null;
                parts.Add(new(name, terms.ToArray(), child));
                if (at == input.Length) break;
                int separator = at;
                while (at < input.Length && CssSpace(input[at])) at++;
                child = at < input.Length && input[at] == '>';
                if (child)
                {
                    while (++at < input.Length && CssSpace(input[at])) { }
                }
                else if (at == separator) return null;
                if (at == input.Length) return null;
            }
            return parts.Count == 0 ? null : new(parts.ToArray(), (ids, classes, types));
        }

        internal bool Matches(XElement element, XElement scope, ref int work)
        {
            int last = Parts.Length - 1;
            if (++work > WorkLimit * 128) throw new Unsupported();
            if (!Parts[last].Matches(element)) return false;
            if (last == 0) return true;
            Span<bool> reachable = stackalloc bool[Parts.Length];
            reachable.Clear();
            reachable[last] = true;
            // Keep all viable ancestor matches when a descendant and a child combinator mix.
            for (var current = element; current != scope && current.Parent is { } parent; current = parent)
            {
                if ((work += Parts.Length) > WorkLimit * 128) throw new Unsupported();
                for (int i = 0; i < last; i++)
                    reachable[i] = reachable[i] && !Parts[i].Child || reachable[i + 1] && Parts[i].Matches(parent);
                reachable[last] &= !Parts[last].Child;
                if (reachable[0]) return true;
            }
            return false;
        }
    }

    private sealed record Compound(string Type, (char Kind, string Name)[] Terms, bool Child)
    {
        internal bool Matches(XElement element)
        {
            if (Type != null && element.Name.LocalName != Type) return false;
            foreach (var (kind, name) in Terms)
            {
                if (kind == '#' ? (string)element.Attribute("id") != name : !HasCssClass((string)element.Attribute("class"), name))
                    return false;
            }
            return true;
        }
    }

    private static string Identifier(ReadOnlySpan<char> input, ref int at)
    {
        int start = at;
        if (at == input.Length) return null;
        if (input[at] == '-')
        {
            if (at + 1 == input.Length || input[at + 1] != '-' && !NameStart(input[at + 1])) return null;
        }
        else if (!NameStart(input[at])) return null;
        while (++at < input.Length && (NameStart(input[at]) || input[at] is '-' or >= '0' and <= '9')) { }
        return input[start..at].ToString();
    }

    private static bool NameStart(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or >= '\u0080';
    private static bool CssSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    private static bool HasCssClass(string classes, string name)
    {
        var tokens = classes.AsSpan();
        int at = 0;
        while (at < tokens.Length)
        {
            while (at < tokens.Length && CssSpace(tokens[at])) at++;
            int start = at;
            while (at < tokens.Length && !CssSpace(tokens[at])) at++;
            if (tokens[start..at].SequenceEqual(name)) return true;
        }
        return false;
    }
}
