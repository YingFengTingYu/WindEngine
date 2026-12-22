#nullable enable annotations
namespace WindEngine.Resources;

/// <summary>Selection attributes of a source within one resource. No attribute is part of the resource ID.</summary>
public sealed record ResourceVariant(string? Locale = null, float Scale = 1, string? Quality = null)
{
    internal static readonly ResourceVariant Default = new();

    internal ResourceVariant Normalize()
    {
        if (!float.IsFinite(Scale) || Scale <= 0 || Quality != null && (string.IsNullOrWhiteSpace(Quality) ||
            Quality != Quality.Trim())) throw new InvalidDataException("Invalid resource variant scale or quality.");
        if (Locale == null) return this;
        string tag = LocalizationFallback.NormalizeRequired(Locale, nameof(Locale));
        return tag == Locale ? this : this with { Locale = tag };
    }

    internal static void Validate(IEnumerable<ResourceVariant> variants)
    {
        HashSet<ResourceVariant> seen = [];
        foreach (var key in variants)
            if (key == null || !seen.Add(key.Normalize()))
                throw new InvalidDataException($"Invalid or duplicate resource variant {key}.");
        if (seen.Count == 0) throw new InvalidDataException("A resource requires at least one source.");
    }
}

[Flags]
public enum ResourceFallback
{
    None = 0, ParentLanguage = 1, NeutralLanguage = 2, DefaultQuality = 4, HigherScale = 8, LowerScale = 16,
    Unavailable = 32, Override = 64
}

public readonly record struct ResourceMatch(ResourceId Id, ResourceVariant? Variant, string? Bundle,
    ResourceFallback Fallback, ResourceId? Replacement);

/// <summary>Immutable selection shared by delivery, dependency planning and runtime lookups.</summary>
public sealed class ResourceSelection
{
    public IReadOnlyList<string> Cultures { get; }
    public float Scale { get; }
    public string? Quality { get; }

    public ResourceSelection(string? culture = null, float scale = 1, string? quality = null, LocalizationFallback? fallback = null)
        : this((fallback ?? LocalizationFallback.Default).GetCandidates(culture == null ? [] : [culture]), scale, quality) { }

    internal ResourceSelection(IReadOnlyList<string> candidates, float scale, string? quality)
    {
        if (!float.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        Cultures = Array.AsReadOnly(candidates.ToArray());
        Scale = scale;
        Quality = quality;
    }

    internal ResourceFallback Explain(ResourceVariant? key)
    {
        if (key == null) return ResourceFallback.Unavailable;
        var reason = ResourceFallback.None;
        if (Cultures.Count != 0 && key.Locale != Cultures[0])
            reason |= key.Locale == null ? ResourceFallback.NeutralLanguage : ResourceFallback.ParentLanguage;
        if (key.Quality != Quality) reason |= ResourceFallback.DefaultQuality;
        if (key.Scale != Scale) reason |= key.Scale > Scale ? ResourceFallback.HigherScale : ResourceFallback.LowerScale;
        return reason;
    }

    internal T? Choose<T>(IReadOnlyList<T> sources, Func<T, ResourceVariant> attributes) where T : class
    {
        T result = null;
        var best = (int.MaxValue, 1, 1, float.MaxValue);
        foreach (var source in sources)
        {
            var key = attributes(source);
            int language = Rank(key.Locale);
            if (language < 0 || key.Quality != null && key.Quality != Quality) continue;
            bool below = key.Scale < Scale;
            var score = (language, key.Quality == null ? 1 : 0, below ? 1 : 0, below ? -key.Scale : key.Scale);
            if (score.CompareTo(best) >= 0) continue;
            best = score;
            result = source;
        }
        return result;
    }

    internal int Rank(string? locale)
    {
        if (locale == null) return Cultures.Count;
        for (int i = 0; i < Cultures.Count; ++i)
            if (Cultures[i] == locale) return i;
        return -1;
    }
}
