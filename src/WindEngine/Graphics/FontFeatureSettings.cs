namespace WindEngine;

// Settings are snapshotted at font creation. Equivalent requests may share a shaped run.
internal sealed class FontFeatureSettings
{
    internal readonly KeyValuePair<string, bool>[] Entries;

    private FontFeatureSettings(Dictionary<string, bool> merged) =>
        Entries = merged.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();

    internal static void Validate(IReadOnlyDictionary<string, bool> values)
    {
        if (values == null) return;
        foreach (string tag in values.Keys)
            if (tag == null || tag.Length != 4 || tag.Any(c => c is < ' ' or > '~'))
                throw new ArgumentException("An OpenType feature tag must contain four printable ASCII characters.", nameof(values));
    }

    internal static FontFeatureSettings Create(IReadOnlyDictionary<string, bool> style, IReadOnlyDictionary<string, bool> request)
    {
        if ((style?.Count ?? 0) + (request?.Count ?? 0) == 0) return null;
        Validate(style);
        Validate(request);
        var merged = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (style != null) foreach (var (tag, value) in style) merged[tag] = value;
        if (request != null) foreach (var (tag, value) in request) merged[tag] = value;
        return new(merged);
    }

    internal bool? Value(string tag)
    {
        foreach (var pair in Entries) if (pair.Key == tag) return pair.Value;
        return null;
    }

    internal static bool Match(FontFeatureSettings a, FontFeatureSettings b) =>
        a == b || a != null && b != null && a.Entries.AsSpan().SequenceEqual(b.Entries);
}
