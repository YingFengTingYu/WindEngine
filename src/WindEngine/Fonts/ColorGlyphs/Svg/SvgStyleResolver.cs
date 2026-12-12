using System.Text;
using System.Xml.Linq;
using WindEngine.Fonts.OpenType;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSelectors;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgStyleResolver
{
    private Dictionary<(XElement Element, XElement Scope), Dictionary<string, CssValue>> elementStyles;
    private readonly StyleSheet styleSheet;
    private readonly OpenTypeTables tables;

    internal SvgStyleResolver(StyleSheet styleSheet, OpenTypeTables tables)
    {
        this.styleSheet = styleSheet;
        this.tables = tables;
    }

    internal ReferenceScope EnterReference(XElement element, XElement target) => new(this, element, target);

    internal readonly ref struct ReferenceScope
    {
        private readonly SvgStyleResolver resolver;
        private readonly XElement previousScope;
        private readonly VariableScope previousVariables;

        internal ReferenceScope(SvgStyleResolver resolver, XElement element, XElement target)
        {
            this.resolver = resolver;
            previousScope = resolver.selectorScope;
            previousVariables = resolver.useVariables;
            resolver.useVariables = new(target, resolver.VariablesFor(element), previousVariables);
            resolver.selectorScope = target;
        }

        public void Dispose()
        {
            resolver.useVariables = previousVariables;
            resolver.selectorScope = previousScope;
        }
    }

    private XElement selectorScope;
    private SelectorContext selectorContext;

    internal readonly record struct CssPriority(bool Important, bool Inline, (int Ids, int Classes, int Types) Specificity, int Order)
        : IComparable<CssPriority>
    {
        public int CompareTo(CssPriority other) =>
            (Important, Inline, Specificity, Order).CompareTo((other.Important, other.Inline, other.Specificity, other.Order));
    }

    internal readonly record struct CssValue(string Value, CssPriority Priority, bool Substituted = false);
    private readonly record struct CssDeclaration(string Name, string Value, bool Important, int Order);
    private readonly record struct CssRule(Selector Selector, CssDeclaration[] Declarations);

    private Dictionary<string, CssValue> CascadedDeclarations(XElement element, XElement scope)
    {
        if (!styleSheet.HasRules && element.Attribute("style") == null) return null;
        var key = (element, scope);
        if (!(elementStyles ??= []).TryGetValue(key, out var values))
            elementStyles[key] = values = styleSheet.Read(element, scope, selectorContext ??= new());
        return values;
    }

    internal CssValue Declaration(XElement element, string name)
    {
        var values = CascadedDeclarations(element, selectorScope);
        var declaration = values?.TryGetValue(name, out var value) == true
            ? value : new((string)element.Attribute(name), default);
        return SubstituteDeclaration(element, name, declaration);
    }

    internal string Property(XElement element, string name) => Declaration(element, name).Value;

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
                            var selectors = Selector.ParseList(head);
                            if (selectors == null) break;
                            foreach (var selector in selectors)
                            {
                                if (result.Count >= WorkLimit) throw new Unsupported();
                                result.Add(new(selector, declarations));
                            }
                            break;
                    }
                }
            }
            rules = result.ToArray();
        }

        internal Dictionary<string, CssValue> Read(XElement element, XElement scope, SelectorContext context)
        {
            context.Scope = scope;
            Dictionary<string, CssValue> values = null;
            foreach (var rule in rules)
            {
                if (!rule.Selector.Matches(element, context)) continue;
                context.Spend(rule.Declarations.Length);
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
            string name = declaration[..colon].Trim().ToString();
            bool customProperty = IsCustomPropertyName(name);
            if (!customProperty)
            {
                name = name.ToLowerInvariant();
                if (!StyledProperties.Contains(name)) continue;
            }
            var value = declaration[(colon + 1)..].Trim();
            int bang = value.LastIndexOf('!');
            bool important = bang >= 0 && value[(bang + 1)..].Trim().Equals("important", StringComparison.OrdinalIgnoreCase);
            if (important) value = value[..bang].TrimEnd();
            if (value.IsEmpty && !customProperty) continue;
            if (++order > WorkLimit) throw new Unsupported();
            declarations.Add(new(name, value.ToString(), important, order));
        }
        return declarations.ToArray();
    }

    // Quoted strings and functional values can contain CSS delimiters, including in data URLs.
    internal static IEnumerable<int> CssSeparators(string css, string separators)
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
}
