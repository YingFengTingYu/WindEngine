namespace WindEngine.Fonts;

// Settings are snapshotted at font creation. Equivalent requests may share a shaped run.
internal sealed class FontFeatureSettings
{
    internal readonly KeyValuePair<string, int>[] Entries;

    private FontFeatureSettings(Dictionary<string, int> merged) =>
        Entries = merged.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();

    internal static void Validate(IReadOnlyDictionary<string, bool>? values)
    {
        if (values == null) return;
        foreach (string tag in values.Keys) ValidateTag(tag);
    }

    internal static void ValidateValues(IReadOnlyDictionary<string, int>? values)
    {
        if (values == null) return;
        foreach (var (tag, value) in values)
        {
            ValidateTag(tag);
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(values), "OpenType feature values must be nonnegative.");
        }
    }

    internal static void ValidateTag(string tag)
    {
        if (tag == null || tag.Length != 4 || tag.Any(c => c is < ' ' or > '~'))
            throw new ArgumentException("An OpenType feature tag must contain four printable ASCII characters.", nameof(tag));
    }

    internal static FontFeatureSettings Create(IReadOnlyDictionary<string, bool> style, IReadOnlyDictionary<string, bool> request,
        IReadOnlyDictionary<string, int> styleValues = null, IReadOnlyDictionary<string, int> requestValues = null)
    {
        if ((style?.Count ?? 0) + (request?.Count ?? 0) + (styleValues?.Count ?? 0) + (requestValues?.Count ?? 0) == 0) return null;
        var merged = new Dictionary<string, int>(StringComparer.Ordinal);
        void Merge(IReadOnlyDictionary<string, bool> flags, IReadOnlyDictionary<string, int> values)
        {
            Validate(flags);
            ValidateValues(values);
            if (flags != null) foreach (var (tag, enabled) in flags) merged[tag] = enabled ? 1 : 0;
            if (values != null) foreach (var (tag, value) in values) merged[tag] = value;
        }
        Merge(style, styleValues);
        Merge(request, requestValues);
        return new(merged);
    }

    internal int? Number(string tag)
    {
        foreach (var pair in Entries) if (pair.Key == tag) return pair.Value;
        return null;
    }

    internal bool? Value(string tag) => Number(tag) is int number ? number != 0 : null;
    internal static bool Match(FontFeatureSettings a, FontFeatureSettings b) =>
        a == b || a != null && b != null && BclCompat.EqualEntries(a.Entries, b.Entries);
}
