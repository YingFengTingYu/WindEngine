namespace WindEngine;

/// <summary>
/// Resolves an ordered list of language preferences without depending on OS locale data.
/// The project decides which of the candidates actually has translation tables.
/// </summary>
public sealed class LocalizationFallback
{
    private static readonly Dictionary<string, string> ChineseParents = new(StringComparer.Ordinal)
    {
        ["zh-cn"] = "zh-hans-cn", ["zh-sg"] = "zh-hans-sg",
        ["zh-hk"] = "zh-hant-hk", ["zh-mo"] = "zh-hant-mo", ["zh-tw"] = "zh-hant-tw",
        // A generic zh table commonly contains Simplified Chinese.
        ["zh-hant"] = null,
    };

    private readonly Dictionary<string, string> parents;
    private readonly Dictionary<string, string> remaps;
    private readonly string[] fallbackCultures;

    public static LocalizationFallback Default { get; } = new();

    /// <param name="fallbackCultures">Project defaults, tried after all preferences and their parent chains. No language is forced.</param>
    /// <param name="parentOverrides">
    /// Replaces the next step after trying a locale as written. A null value stops that branch.
    /// For example, es-MX → es-419 keeps an exact es-MX table at higher priority.
    /// </param>
    /// <param name="remaps">Replaces a language before trying any table for it. For example, route pt-BR directly to pt-PT.</param>
    /// <param name="useChineseScriptParents">Use script-aware parents for common Chinese region tags.</param>
    /// <param name="useTagParents">Try progressively less specific tags where the project has not specified a parent.</param>
    public LocalizationFallback(IEnumerable<string> fallbackCultures = null,
        IReadOnlyDictionary<string, string> parentOverrides = null,
        IReadOnlyDictionary<string, string> remaps = null,
        bool useChineseScriptParents = true, bool useTagParents = true)
    {
        parents = useChineseScriptParents ? new(ChineseParents, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        var overrides = NormalizeRules(parentOverrides, allowStop: true, nameof(parentOverrides));
        foreach (var (culture, parent) in overrides) parents[culture] = parent;
        this.remaps = NormalizeRules(remaps, allowStop: false, nameof(remaps));
        this.fallbackCultures = fallbackCultures?.Select(c => NormalizeRequired(c, nameof(fallbackCultures))).ToArray() ?? [];
        UseTagParents = useTagParents;

        foreach (string culture in parents.Keys.Concat(this.remaps.Keys))
            foreach (string _ in Walk(culture)) { } // Validate overrides including cycles through implicit parents.
    }

    public bool UseTagParents { get; }

    /// <summary>Returns candidates in lookup order, including configured defaults, with no duplicates.</summary>
    public IReadOnlyList<string> GetCandidates(IEnumerable<string> preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (string preference in preferences)
            if (Normalize(preference) is { } tag) AddChain(tag);
        foreach (string fallback in fallbackCultures) AddChain(fallback);
        return result.AsReadOnly();

        void AddChain(string tag)
        {
            foreach (string candidate in Walk(tag))
                if (seen.Add(candidate)) result.Add(candidate);
        }
    }

    /// <summary>Returns the first available culture using the caller's original spelling, or null if none matches.</summary>
    public string FindBestMatch(IEnumerable<string> preferences, IEnumerable<string> availableCultures)
    {
        ArgumentNullException.ThrowIfNull(availableCultures);
        var available = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string culture in availableCultures)
            available.TryAdd(NormalizeRequired(culture, nameof(availableCultures)), culture);
        foreach (string candidate in GetCandidates(preferences))
            if (available.TryGetValue(candidate, out string culture)) return culture;
        return null;
    }

    private IEnumerable<string> Walk(string tag)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (tag != null)
        {
            if (!seen.Add(tag)) throw new ArgumentException($"Localization fallback contains a cycle at '{tag}'.");
            if (remaps.TryGetValue(tag, out string remapped))
            {
                tag = remapped;
                continue;
            }
            yield return tag;
            int separator = tag.LastIndexOf('-');
            tag = parents.TryGetValue(tag, out string parent) ? parent
                : UseTagParents && separator > 1 && !tag.StartsWith("x-", StringComparison.Ordinal) ? tag[..separator] : null;
        }
    }

    internal static string NormalizeRequired(string value, string paramName) =>
        Normalize(value) ?? throw new ArgumentException($"Invalid language tag '{value}'.", paramName);

    internal static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string tag = value.Trim().Replace('_', '-').ToLowerInvariant();
        if (tag.Length > 255) return null;
        string[] parts = tag.Split('-');
        if (parts[0].Any(c => !char.IsAsciiLetter(c)) || parts.Any(p => p.Length is < 1 or > 8 || p.Any(c => !char.IsAsciiLetterOrDigit(c))))
            return null;
        // Extensions such as u-nu-arab describe formatting preferences, not
        // a translation catalogue. Private-use and grandfathered primary tags
        // can still be matched exactly or remapped by the project.
        for (int i = 1; i < parts.Length; i++)
            if (parts[i].Length == 1 && parts[0].Length != 1)
                return i + 1 < parts.Length ? string.Join("-", parts, 0, i) : null;
        return tag;
    }

    private static Dictionary<string, string> NormalizeRules(IReadOnlyDictionary<string, string> rules, bool allowStop, string paramName)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (rules == null) return result;
        foreach (var (key, value) in rules)
        {
            if (!result.TryAdd(NormalizeRequired(key, paramName),
                value == null && allowStop ? null : NormalizeRequired(value, paramName)))
                throw new ArgumentException($"Duplicate localization rule for '{key}'.", paramName);
        }
        return result;
    }
}
