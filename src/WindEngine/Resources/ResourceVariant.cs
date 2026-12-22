#nullable enable annotations
using System.Globalization;
using WindEngine.Assets.Catalog;

namespace WindEngine.Resources;

/// <summary>One logical name for a physical descriptor. The physical ID stays available for exact lookups.</summary>
public sealed record ResourceVariant(string Id, string? Locale = null, float Scale = 1, string? Quality = null)
{
    internal const string Prefix = "wind.variant.";

    internal ResourceVariant Normalize()
    {
        if (!float.IsFinite(Scale) || Scale <= 0 || Quality != null && (string.IsNullOrWhiteSpace(Quality) ||
            Quality != Quality.Trim() || Quality.Contains('|')))
            throw new InvalidDataException($"Invalid scale or quality on {Id}.");
        _ = new ResourceId("variant", Id);
        return this with { Locale = Locale == null ? null : LocalizationFallback.NormalizeRequired(Locale, nameof(Locale)) };
    }

    /// <summary>Add to the target's properties before constructing a descriptor in a custom package.</summary>
    public void AddTo(IDictionary<string, string> properties)
    {
        var item = Normalize();
        int index = 0;
        while (properties.ContainsKey(Prefix + index.ToString(CultureInfo.InvariantCulture))) index++;
        properties.Add(Prefix + index.ToString(CultureInfo.InvariantCulture),
            string.Join("|", new[] { item.Locale, Scale.ToString("R", CultureInfo.InvariantCulture), Quality, Id }));
    }

    /// <summary>Enumerate the logical names declared on a physical asset or descriptor.</summary>
    public static IEnumerable<ResourceVariant> Read(IReadOnlyDictionary<string, string>? properties)
    {
        if (properties == null) yield break;
        foreach (var pair in properties)
        {
            if (!pair.Key.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            string value = pair.Value;
            int first = value.IndexOf('|');
            int second = value.IndexOf('|', first + 1);
            int third = value.IndexOf('|', second + 1);
            if (first < 0 || second < 0 || third < 0 ||
                !float.TryParse(value[(first + 1)..second], NumberStyles.Float, CultureInfo.InvariantCulture, out float scale))
                throw new InvalidDataException("Invalid resource variant.");
            string? locale = first == 0 ? null : value[..first];
            string? quality = third == second + 1 ? null : value[(second + 1)..third];
            yield return new ResourceVariant(value[(third + 1)..], locale, scale, quality).Normalize();
        }
    }
}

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

    internal int Rank(string? locale)
    {
        if (locale == null) return Cultures.Count;
        for (int i = 0; i < Cultures.Count; ++i)
            if (Cultures[i] == locale) return i;
        return -1;
    }
}

public readonly record struct ResourceMatch(ResourceId LogicalId, ResourceId PhysicalId, ResourceVariant? Variant);

internal sealed class VariantIndex
{
    private readonly Dictionary<string, List<(ResourceVariant Key, string Target)>> choices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> owners = new(StringComparer.Ordinal);
    private readonly HashSet<string> pages = new(StringComparer.Ordinal);
    private readonly HashSet<string> defaults = new(StringComparer.Ordinal);
    internal IEnumerable<string> LogicalNames => choices.Keys;
    internal bool Any => choices.Count != 0;
    internal IEnumerable<string> LogicalFor(string id) => pages.Contains(id) ? [] : owners.TryGetValue(id, out var names) ? names : [id];
    internal IEnumerable<string> Targets(string id) => choices.TryGetValue(id, out var rows) ? rows.Select(r => r.Target) : [];

    internal VariantIndex(IEnumerable<AssetRecord> records) :
        this(records.Select(r => (r.Id, r.Type, r.Version, r.Properties))) { }

    internal VariantIndex(IEnumerable<ResourceDescriptor> records) :
        this(records.Select(r => (r.Id.Name, r.Type, r.FormatVersion, (IReadOnlyDictionary<string, string>?)r.Properties))) { }

    private VariantIndex(IEnumerable<(string Id, string Type, int Version, IReadOnlyDictionary<string, string>? Properties)> records)
    {
        Dictionary<string, (string, int)> signatures = new(StringComparer.Ordinal);
        foreach (var item in records)
        {
            foreach (var key in ResourceVariant.Read(item.Properties))
            {
                if (key.Id == item.Id) throw new InvalidDataException($"Self-referencing variant {key.Id}.");
                if (!choices.TryGetValue(key.Id, out var options)) choices.Add(key.Id, options = []);
                if (options.Any(o => o.Key == key)) throw new InvalidDataException($"Duplicate resource variant {key}.");
                options.Add((key, item.Id));
                if (!owners.TryGetValue(item.Id, out var names)) owners.Add(item.Id, names = []);
                if (!names.Contains(key.Id)) names.Add(key.Id);
                CheckType(key.Id, (item.Type, item.Version));
            }
        }
        if (!Any) return;
        foreach (var item in records)
        {
            if (item.Properties?.TryGetValue("atlas", out var page) == true) pages.Add(page);
            if (!choices.TryGetValue(item.Id, out var options)) continue;
            if (owners.ContainsKey(item.Id) || options.Any(o => o.Key == new ResourceVariant(item.Id)))
                throw new InvalidDataException($"Ambiguous default or chained variant {item.Id}.");
            defaults.Add(item.Id);
            CheckType(item.Id, (item.Type, item.Version));
        }

        void CheckType(string key, (string, int) type)
        {
            if (signatures.TryGetValue(key, out var previous) && previous != type)
                throw new InvalidDataException($"Variant type or version mismatch for {key}.");
            signatures[key] = type;
        }
    }

    internal ResourceMatch Match(ResourceId id, ResourceSelection selection)
    {
        ResourceMatch result = new(id, id, null);
        if (!choices.TryGetValue(id.Name, out var options)) return result;
        var best = (int.MaxValue, 1, 1, float.MaxValue);
        if (defaults.Contains(id.Name)) Consider(new ResourceVariant(id.Name), id.Name);
        foreach (var (key, target) in options) Consider(key, target);
        return result;

        void Consider(ResourceVariant key, string target)
        {
            int language = selection.Rank(key.Locale);
            if (language < 0 || key.Quality != null && key.Quality != selection.Quality) return;
            bool below = key.Scale < selection.Scale;
            var score = (language, key.Quality == null ? 1 : 0, below ? 1 : 0, below ? -key.Scale : key.Scale);
            if (score.CompareTo(best) >= 0) return;
            best = score;
            result = new(id, new ResourceId(id.Package, target), key);
        }
    }
}
