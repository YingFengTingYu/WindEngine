using System.Text.Json;
using System.Text.RegularExpressions;

namespace WindEngine.Build;

internal static class AppTitles
{
    internal static Dictionary<string, string> Read(Dictionary<string, string> settings)
    {
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in settings)
        {
            if (!key.StartsWith("title.", StringComparison.Ordinal)) continue;
            string tag = key[6..];
            if (!Regex.IsMatch(tag, @"\A[a-zA-Z]{2,3}(?:-[a-zA-Z]{4})?(?:-(?:[a-zA-Z]{2}|[0-9]{3}))?\z") ||
                string.IsNullOrWhiteSpace(value))
                throw new InvalidDataException($"Invalid WindEngineAppTitle '{tag}'. Use a language tag and non-empty Text.");
            string[] parts = tag.ToLowerInvariant().Split('-');
            for (int i = 1; i < parts.Length; i++)
                parts[i] = parts[i].Length == 4 ? char.ToUpperInvariant(parts[i][0]) + parts[i][1..] : parts[i].ToUpperInvariant();
            if (!titles.TryAdd(string.Join("-", parts), value))
                throw new InvalidDataException($"Duplicate title for language '{tag}'.");
        }
        return titles;
    }

    internal static string Source(string fallback, Dictionary<string, string> titles)
    {
        if (titles.Count == 0) return $"public const string Title = {JsonSerializer.Serialize(fallback)};";
        var cases = titles.Select(t => $"case {JsonSerializer.Serialize(t.Key.ToLowerInvariant())}: return {JsonSerializer.Serialize(t.Value)};");
        return $$"""
            public const string DefaultTitle = {{JsonSerializer.Serialize(fallback)}};
                    public static string Title
                    {
                        get { return GetTitle(global::System.Globalization.CultureInfo.CurrentUICulture.Name); }
                    }
                    public static string GetTitle(string language)
                    {
                        string tag = (language ?? "").Replace('_', '-').ToLowerInvariant();
                        while (tag.Length != 0)
                        {
                            switch (tag)
                            {
                                {{string.Join("\n                    ", cases)}}
                            }
                            int separator = tag.LastIndexOf('-');
                            if (separator < 0) break;
                            tag = tag.Substring(0, separator);
                        }
                        return DefaultTitle;
                    }
            """;
    }
}
