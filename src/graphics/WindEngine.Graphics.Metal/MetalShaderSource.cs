using System.Text.RegularExpressions;

namespace WindEngine.Graphics.Metal;

internal static class MetalShaderSource
{
    internal static string Legacy(string source)
    {
        source = source.Replace("[[vertex]]", "vertex").Replace("[[fragment]]", "fragment").Replace("[[kernel]]", "kernel");
        // Older MSL forbids default construction or assignment of texture and sampler handles.
        // Fold Slang's consecutive field assignments into an aggregate only for a complete,
        // declaration-ordered initializer. WindFx can include #line directives between assignments.
        const string initialization = @"thread (KernelContext_\d+) (kernelContext_\d+);" +
            @"(?:\s*(?:#line[^\n]*\n\s*)?\(&\2\)->(\w+) = (\w+);)+";
        return Regex.Replace(source, initialization, match =>
        {
            string type = match.Groups[1].Value;
            var definition = Regex.Match(source, @"\bstruct " + type + @"\s*\{([^{}]*)\};");
            if (!definition.Success) return match.Value;
            var fields = Regex.Matches(definition.Groups[1].Value, @"(\w+)\s*;");
            var assigned = match.Groups[3].Captures;
            if (fields.Count != assigned.Count) return match.Value;
            for (int i = 0; i < fields.Count; i++)
                if (fields[i].Groups[1].Value != assigned[i].Value) return match.Value;

            string values = string.Join(", ", match.Groups[4].Captures.Select(value => value.Value));
            return $"thread {type} {match.Groups[2].Value} = {{ {values} }};";
        }, RegexOptions.CultureInvariant);
    }
}
