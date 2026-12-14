using System.Globalization;
using System.Text;
using System.Xml.Linq;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSelectors;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgStyleResolver
{
    private const int VariableDepthLimit = 64;
    private const int VariableLengthLimit = 1024 * 1024;
    private int variableWork;
    private VariableScope documentVariables, useVariables;

    private sealed record VariableValues(Dictionary<string, string> Local, VariableValues Parent);

    private sealed class VariableScope(XElement root = null, VariableValues inherited = null, VariableScope outer = null)
    {
        internal readonly XElement Root = root;
        internal readonly VariableValues Inherited = inherited;
        internal readonly VariableScope Outer = outer;
        internal readonly Dictionary<XElement, VariableValues> Elements = [];
    }

    private sealed class CustomProperty(string value)
    {
        internal readonly string Value = value;
        internal int Index, Low;
        internal bool OnStack;
    }

    private readonly record struct VariableCall(string Name, int Fallback, int End);

    private CssValue SubstituteDeclaration(XElement element, string name, CssValue declaration)
    {
        if (declaration.Value is not { } value || !value.Contains("var(", StringComparison.OrdinalIgnoreCase)) return declaration;
        if (declaration.Priority == default) value = StripCssComments(value);
        if (FindVariable(value, 0) < 0) return declaration;
        var variables = VariablesFor(element);
        string computed = SubstituteVariables(value, key => FindVariableValue(variables, key))?.Trim();
        if (computed != null && !ValidSubstitution(name, computed)) computed = null;
        return declaration with { Value = computed, Substituted = true };
    }

    private static bool ValidSubstitution(string name, string value)
    {
        if (value.Length == 0) return false;
        string keyword = value.ToLowerInvariant();
        if (keyword is "inherit" or "initial" or "unset")
            return name is not ("opacity" or "stop-opacity" or "filter" or "clip-path" or "x" or "y" or "width" or "height");
        try
        {
            if (name is "fill" or "stroke" or "color" or "stop-color")
            {
                if (keyword == "currentcolor" || name is "fill" or "stroke" &&
                    (keyword == "none" || value.StartsWith("url(", StringComparison.Ordinal))) return true;
                ParseColor(value);
            }
            else if (name is "opacity" or "fill-opacity" or "stroke-opacity" or "stop-opacity" or
                "stroke-width" or "stroke-dashoffset" or "stroke-miterlimit" or "x" or "y" or "width" or "height")
            {
                int unit = value.EndsWith('%') ? value.Length - 1 :
                    value.EndsWith("px", StringComparison.Ordinal) ? value.Length - 2 : 0;
                if (unit > 0 && CssSpace(value[unit - 1])) return false;
                Length(value, 1);
            }
            return true;
        }
        catch (Unsupported) { return false; }
    }

    private VariableValues VariablesFor(XElement element)
    {
        for (var scope = useVariables; scope != null; scope = scope.Outer)
            if (element.AncestorsAndSelf().Contains(scope.Root))
                return ElementVariables(element, scope, 0);
        return ElementVariables(element, documentVariables ??= new(), 0);
    }

    private VariableValues ElementVariables(XElement element, VariableScope scope, int depth)
    {
        if (scope.Elements.TryGetValue(element, out var cached)) return cached;
        if (depth >= VariableDepthLimit) throw new Unsupported();
        var parent = element == scope.Root ? scope.Inherited : element.Parent == null ? null : ElementVariables(element.Parent, scope, depth + 1);
        var declarations = CascadedDeclarations(element, scope.Root);
        Dictionary<string, CustomProperty> specified = null;
        if (declarations != null)
            foreach (var (name, declaration) in declarations)
            {
                if (!IsCustomPropertyName(name)) continue;
                string value = declaration.Value;
                if (value.Equals("revert", StringComparison.OrdinalIgnoreCase) || value.Equals("revert-layer", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (value.Equals("inherit", StringComparison.OrdinalIgnoreCase) || value.Equals("unset", StringComparison.OrdinalIgnoreCase))
                {
                    if (element.Parent != null || scope.Root != null) continue;
                    value = null;
                }
                if (string.Equals(value, "initial", StringComparison.OrdinalIgnoreCase)) value = null;
                (specified ??= new(StringComparer.Ordinal)).Add(name, new(value));
            }
        var computed = specified == null ? parent : ComputeVariables(specified, parent);
        scope.Elements.Add(element, computed);
        return computed;
    }

    private VariableValues ComputeVariables(Dictionary<string, CustomProperty> properties, VariableValues parent)
    {
        var values = new VariableValues(new(StringComparer.Ordinal), parent);
        var stack = new Stack<string>();
        int index = 0;
        foreach (var (name, property) in properties)
            if (property.Index == 0) Visit(name, property, 0);
        return values;

        // Resolve strongly connected components of the local declarations. Even
        // unused fallbacks add dependencies, while inherited values are already computed.
        void Visit(string name, CustomProperty property, int depth)
        {
            if (depth >= VariableDepthLimit) throw new Unsupported();
            property.Index = property.Low = ++index;
            property.OnStack = true;
            stack.Push(name);
            bool self = false;
            if (property.Value is { } value)
            {
                SpendVariableWork(value.Length);
                for (int start = FindVariable(value, 0); start >= 0; start = FindVariable(value, start + 4))
                {
                    var key = VariableArgument(value, start + 4, out _);
                    if (key == null || !properties.TryGetValue(key, out var dependency)) continue;
                    self |= dependency == property;
                    if (dependency.Index == 0)
                    {
                        Visit(key, dependency, depth + 1);
                        property.Low = Math.Min(property.Low, dependency.Low);
                    }
                    else if (dependency.OnStack) property.Low = Math.Min(property.Low, dependency.Index);
                }
            }
            if (property.Low != property.Index) return;
            bool cyclic = self || stack.Peek() != name;
            string member;
            do
            {
                member = stack.Pop();
                properties[member].OnStack = false;
                values.Local.Add(member, cyclic ? null : SubstituteVariables(property.Value, key => FindVariableValue(values, key)));
            } while (member != name);
        }
    }

    private string FindVariableValue(VariableValues values, string name)
    {
        for (; values != null; values = values.Parent)
            if (values.Local.TryGetValue(name, out var value)) return value;
        if (name.StartsWith("--color", StringComparison.Ordinal) && name.Length > 7 && (name.Length == 8 || name[7] != '0') &&
            int.TryParse(name.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out int entry) && tables?.PaletteEntry(entry) is { } color)
            return $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}";
        return null;
    }

    private string SubstituteVariables(string value, Func<string, string> lookup, int depth = 0)
    {
        if (value == null || value.Length > VariableLengthLimit || depth >= VariableDepthLimit) return null;
        SpendVariableWork(value.Length);
        StringBuilder output = null;
        int copied = 0;
        for (int start = FindVariable(value, 0); start >= 0; start = FindVariable(value, copied))
        {
            if (!TryReadVariable(value, start, out var call)) return null;
            string replacement = lookup(call.Name);
            if (replacement == null && call.Fallback >= 0)
                replacement = SubstituteVariables(value[call.Fallback..call.End], lookup, depth + 1);
            if (replacement == null) return null;
            output ??= new();
            int segment = start - copied;
            if (output.Length + segment + replacement.Length + 2 > VariableLengthLimit) return null;
            SpendVariableWork(replacement.Length);
            // Keep replacement tokens separate from their neighbours. For example
            // var(--number)px cannot synthesize a CSS dimension token.
            output.Append(value, copied, segment).Append(' ').Append(replacement).Append(' ');
            copied = call.End + 1;
        }
        if (output == null) return value;
        return output.Length + value.Length - copied > VariableLengthLimit
            ? null : output.Append(value, copied, value.Length - copied).ToString();
    }

    private void SpendVariableWork(int characters)
    {
        if ((variableWork += characters) > 16 * VariableLengthLimit) throw new Unsupported();
    }

    private static bool IsCustomPropertyName(ReadOnlySpan<char> name)
    {
        if (name.Length <= 2 || !name.StartsWith("--", StringComparison.Ordinal)) return false;
        foreach (char c in BclCompat.ReadOnlyItems(name[2..]))
            if (!VariableNameCharacter(c)) return false;
        return true;
    }

    private static bool VariableNameCharacter(char c) => c is '-' or '_' or >= '0' and <= '9' or
        >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '\u0080';

    private static int FindVariable(string value, int start)
    {
        for (int at = start; at < value.Length; at++)
        {
            char c = value[at];
            if (c == '\\') { at++; continue; }
            if (c is '\'' or '"') { at = SkipCssString(value, at); continue; }
            if (at > 0 && (VariableNameCharacter(value[at - 1]) || value[at - 1] is '#' or '@')) continue;
            if ((c is 'v' or 'V') && value.AsSpan(at).StartsWith("var(", StringComparison.OrdinalIgnoreCase)) return at;
            // An unquoted url() is a single CSS token.
            if ((c is 'u' or 'U') && value.AsSpan(at).StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                for (at += 4; at < value.Length && value[at] != ')'; at++)
                    if (value[at] == '\\') at++;
                    else if (value[at] is '\'' or '"') at = SkipCssString(value, at);
        }
        return -1;
    }

    private static bool TryReadVariable(string value, int start, out VariableCall call)
    {
        call = default;
        string name = VariableArgument(value, start + 4, out int end);
        if (name == null) return false;
        if (value[end] == ')')
        {
            call = new(name, -1, end);
            return true;
        }
        int nesting = 0;
        for (int at = end + 1; at < value.Length; at++)
        {
            switch (value[at])
            {
                case '\\': at++; break;
                case '\'' or '"': at = SkipCssString(value, at); break;
                case '(' or '[' or '{':
                    if (++nesting >= VariableDepthLimit) return false;
                    break;
                case ']' or '}': nesting--; break;
                case ')' when nesting > 0: nesting--; break;
                case ')':
                    if (nesting != 0) return false;
                    call = new(name, end + 1, at);
                    return true;
            }
        }
        return false;
    }

    private static string VariableArgument(string value, int start, out int end)
    {
        while (start < value.Length && CssSpace(value[start])) start++;
        int at = start;
        while (at < value.Length && VariableNameCharacter(value[at])) at++;
        var name = value.AsSpan(start, at - start);
        while (at < value.Length && CssSpace(value[at])) at++;
        end = at;
        return at < value.Length && value[at] is ',' or ')' && IsCustomPropertyName(name) ? name.ToString() : null;
    }

    private static int SkipCssString(string value, int start)
    {
        char quote = value[start++];
        for (; start < value.Length && value[start] != quote; start++)
            if (value[start] == '\\') start++;
        return start;
    }
}
