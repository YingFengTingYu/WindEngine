using System.Text;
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

    internal static string Lookup(Dictionary<string, string> titles, string locale)
    {
        if (titles.TryGetValue(locale, out var exact)) return exact;
        if (locale is "zh-TW" or "zh-CN" or "zh-HK" &&
            titles.TryGetValue(locale == "zh-CN" ? "zh-Hans" : "zh-Hant", out var script)) return script;
        return titles.GetValueOrDefault(locale.Split('-')[0]);
    }

    // libnx nacp.c maps system languages to 16 UTF-8 name/author slots.
    internal static void LocalizeNro(string settings, string package)
    {
        var titles = Read(AppMetadata.Settings(settings));
        using var file = File.Open(package, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var reader = new BinaryReader(file);
        file.Position = 0x10;
        if (reader.ReadUInt32() != 0x304F524E) throw new InvalidDataException("Expected a libnx NRO.");
        file.Position = 0x18;
        long assets = reader.ReadUInt32();
        file.Position = assets;
        if (reader.ReadUInt32() != 0x54455341) throw new InvalidDataException("Missing NRO asset header.");
        file.Position = assets + 24;
        long nacp = checked(assets + reader.ReadInt64());
        if (reader.ReadInt64() != 0x4000 || nacp < assets + 56 || nacp > file.Length - 0x4000)
            throw new InvalidDataException("Invalid NRO control metadata.");
        file.Position = nacp;
        byte[] control = reader.ReadBytes(0x4000);
        LocalizeNacp(control, titles);
        file.Position = nacp;
        file.Write(control);
    }

    internal static void LocalizeNacp(byte[] control, Dictionary<string, string> titles)
    {
        if (control.Length != 0x4000) throw new InvalidDataException("Invalid Switch control metadata.");
        string[] locales = ["en-US", "en-GB", "ja", "fr", "de", "es-419", "es", "it", "nl", "fr-CA",
            "pt-PT", "ru", "ko", "zh-TW", "zh-CN", "pt-BR"];
        for (int i = 0; i < locales.Length; i++)
        {
            string text = Lookup(titles, locales[i]);
            if (text == null) continue;
            if (Encoding.UTF8.GetByteCount(text) >= 0x200)
                throw new InvalidDataException($"Switch title too long for {locales[i]}.");
            var name = control.AsSpan(i * 0x300, 0x200);
            name.Clear();
            Encoding.UTF8.GetBytes(text, name);
            control[0x302C + i / 8] |= (byte)(1 << (i % 8)); // supported_language_flag
        }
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
