using System.Collections.Frozen;
using WindEngine.IO;
using WindEngine.Resources;
using WindEngine.Text.Unicode;

namespace WindEngine.Fonts.OpenType;

internal sealed class OpenTypeLanguages
{
    // Registry mappings from HarfBuzz 7b50f127611896ad280b610626bef94e761c6467, src/hb-ot-tag-table.hh.
    // ISO 639-2 aliases use the Library of Congress ISO-639-2_utf-8 registry.
    // Four-character tags in preference order. An empty mapping prevents an unrelated ISO code collision.
    private readonly FrozenDictionary<string, string> languages;

    // Only the standalone entry point opens installed storage. An application parses its own
    // table on the resource owner thread and never retains the lease or its backing memory.
    private static readonly Lazy<OpenTypeLanguages> standalone = new(() =>
        EngineTextResources.ReadStandalone(nameof(EngineResources.OpenTypeLanguages), Parse));
    internal static OpenTypeLanguages Standalone => standalone.Value;
    internal static OpenTypeLanguages Load(EngineResources resources) =>
        EngineTextResources.Read(resources.OpenTypeLanguages, Parse);

    private static OpenTypeLanguages Parse(ReadOnlyMemory<byte> bytes) => new(bytes);

    private OpenTypeLanguages(ReadOnlyMemory<byte> bytes)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StreamReader(new ReadOnlyMemoryStream(bytes));
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(' ');
            result.Add(fields[0], BclCompat.Concat(fields.Skip(1).Select(s => s.PadRight(4))));
        }
        languages = result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    internal (int CjkFace, string Tags) Resolve(string culture)
    {
        var parts = culture.Replace('_', '-').ToLowerInvariant().Split('-');
        string language = parts[0];
        int i = 1;
        if (language.Length is 2 or 3 && i < parts.Length && parts[i].Length == 3 && parts[i].All(BclCompat.IsAsciiLetter))
            language = parts[i++];
        string script = i < parts.Length && parts[i].Length == 4 ? parts[i++] : null;
        string region = i < parts.Length && parts[i].Length == 2 ? parts[i] : null;
        string tags = languages.GetValueOrDefault(language);
        if (tags == null && language.Length == 3 && language.All(BclCompat.IsAsciiLetter)) tags = language.ToUpperInvariant() + " ";
        if (tags is "ZHS " or "ZHT " or "ZHH ")
        {
            if (script == "hans") return (2, "ZHS ");
            if (region == "mo") return (4, "ZHTMZHH ZHT ");
            if (region == "hk") return (4, "ZHH ZHT ");
            if (script == "hant" || region == "tw") return (3, "ZHT ");
            if (tags == "ZHH ") return (4, "ZHH ZHT ");
            if (tags == "ZHT ") return (3, tags);
        }
        int face = language is "ja" or "jpn" ? 0 : language is "ko" or "kor" ? 1 : 2;
        return (face, string.IsNullOrEmpty(tags) ? null : tags);
    }
}
