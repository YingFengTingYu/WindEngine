using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using WindEngine.Resources;

namespace WindEngine
{
    public sealed class LocalizationTable
    {
        public IReadOnlyDictionary<string, string> Strings { get; }

        public LocalizationTable(IReadOnlyDictionary<string, string> strings) => Strings = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(strings, StringComparer.Ordinal));
        // Tod string-table syntax: [KEY] followed by one or more lines of text.
        public static LocalizationTable Parse(string text)
        {
            Dictionary<string, string> values = new(StringComparer.Ordinal);
            StringBuilder value = new();
            string key = null;
            foreach (string raw in text.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    Store();
                    key = line[1..^1];
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        throw new InvalidDataException("Empty localization key.");
                    }
                }
                else if (key != null)
                {
                    value.AppendLine(line);
                }
                else if (!string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))
                {
                    throw new InvalidDataException("Text appears before the first localization key.");
                }
            }

            Store();
            return new LocalizationTable(values);
            void Store()
            {
                if (key != null && !values.TryAdd(key, value.ToString().TrimEnd('\r', '\n')))
                {
                    throw new InvalidDataException($"Duplicate localization key: {key}");
                }

                value.Clear();
            }
        }
    }

    public sealed class LocalizationLoader : IResourceLoader<LocalizationTable>
    {
        public string Type => "wind.localization";
        public int FormatVersion => 1;
        public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

        public LocalizationTable Load(ResourceLoadContext context, ResourcePayload payload) => LocalizationTable.Parse(new UTF8Encoding(false, true).GetString(payload.Bytes.Span));
    }

    public sealed class Localization : IDisposable
    {
        private readonly ResourceManager resources;
        private ResourceLease<LocalizationTable>[] tables = [];
        private NumberFormatInfo numberFormat;
        private string[] tableCultures;
        internal IReadOnlyList<string> EngineTextCandidates { get; private set; } = [];
        private readonly Dictionary<string, ResourceLease<LocalizationTable>> engineEditorMenus = new(StringComparer.Ordinal);
        internal int Revision { get; private set; }
        public string Culture { get; private set; } = "";
        public NumberFormatInfo NumberFormat => numberFormat ?? NumberFormatInfo.CurrentInfo;

        public event Action? Changed;
        public Localization(ResourceManager resources) => this.resources = resources;
        public void SetCulture(string culture, params ResourceId[] tableIds) => SetCulture(culture, tableIds, null);

        /// <summary>
        /// Selects the first available culture and loads all matching tables in
        /// priority order, so fallback also works for an individual missing key.
        /// Returns false without changing state when none of the cultures matches.
        /// </summary>
        public bool SetPreferredCulture(IEnumerable<string> preferredCultures,
            IReadOnlyDictionary<string, ResourceId[]> tablesByCulture,
            LocalizationFallback? fallback = null, NumberFormatInfo? numberFormat = null)
        {
            BclCompat.ThrowIfNull(tablesByCulture);
            var available = new Dictionary<string, (string Culture, ResourceId[] Tables)>(StringComparer.Ordinal);
            foreach (var (culture, tableIds) in tablesByCulture)
            {
                BclCompat.ThrowIfNull(tableIds);
                string tag = LocalizationFallback.NormalizeRequired(culture, nameof(tablesByCulture));
                if (!available.TryAdd(tag, (culture, tableIds)))
                    throw new ArgumentException($"Duplicate localization culture '{culture}'.", nameof(tablesByCulture));
            }

            string selectedCulture = null;
            var visited = new HashSet<ResourceId>();
            var tables = new List<ResourceId>();
            var tableTags = new List<string>();
            var candidates = new List<string>();
            foreach (string candidate in (fallback ?? LocalizationFallback.Default).GetCandidates(preferredCultures))
            {
                if (available.TryGetValue(candidate, out var current) && current.Tables.Length != 0)
                {
                    selectedCulture ??= current.Culture;
                    foreach (ResourceId id in current.Tables)
                    {
                        if (!visited.Add(id)) continue;
                        tables.Add(id);
                        tableTags.Add(candidate);
                    }
                }
                // Engine UI follows the language actually selected for the game,
                // not more preferred OS languages that the game doesn't support.
                if (selectedCulture != null) candidates.Add(candidate);
            }

            if (selectedCulture == null) return false;
            SetCultureCore(selectedCulture, [.. tables], numberFormat, [.. tableTags], [.. candidates]);
            return true;
        }

        /// <summary>Sets the game language, its string tables, and optional number formatting rules that also work in globalization-invariant mode.</summary>
        public void SetCulture(string culture, ResourceId[] tableIds, NumberFormatInfo numberFormat) =>
            SetCultureCore(culture, tableIds, numberFormat, null, null);

        private void SetCultureCore(string culture, ResourceId[] tableIds, NumberFormatInfo numberFormat,
            string[] tableTags, string[] candidates)
        {
            BclCompat.ThrowIfNullOrWhiteSpace(culture);
            NumberFormatInfo nextNumberFormat = numberFormat == null ? GetNumberFormat(culture) : NumberFormatInfo.ReadOnly(numberFormat);
            var languages = candidates ?? LocalizationFallback.Default.GetCandidates([culture]);
            var current = resources.Selection;
            var selection = new ResourceSelection(languages, current.Scale, current.Quality);
            List<ResourceLease<LocalizationTable>> next = new();
            bool committed = false;
            try
            {
                resources.Select(selection, () =>
                {
                    // Explicit tables have priority over per-key fallback to a neutral file.
                    foreach (ResourceId id in tableIds)
                        next.Add(resources.Get<LocalizationTable>(id).Load());
                    foreach (ResourceId id in tableIds)
                    {
                        var descriptor = resources.Describe(id);
                        if (descriptor.Selected?.Variant.Locale != null &&
                            descriptor.Variants.Any(file => file.Variant == ResourceVariant.Default))
                            next.Add(resources.GetExact<LocalizationTable>(id).Load());
                    }
                }, () =>
                {
                    var old = tables;
                    tables = next.ToArray();
                    Culture = culture;
                    this.numberFormat = nextNumberFormat;
                    tableCultures = tableTags;
                    EngineTextCandidates = languages;
                    ClearEngineEditorMenus();
                    Revision = unchecked(Revision + 1);
                    committed = true;
                    foreach (var lease in old) lease.Dispose();
                });
            }
            catch
            {
                if (!committed)
                    foreach (var lease in next) lease.Dispose();
                throw;
            }
            Changed?.Invoke();
        }

        private static NumberFormatInfo GetNumberFormat(string culture)
        {
            try
            {
                return CultureInfo.GetCultureInfo(culture).NumberFormat;
            }
            catch (CultureNotFoundException)
            {
                return NumberFormatInfo.InvariantInfo;
            }
        }

        public string Translate(string? key)
        {
            if (key == null)
            {
                return "";
            }

            string lookup = key.Length > 2 && key[0] == '[' && key[^1] == ']' ? key[1..^1] : key;
            foreach (ResourceLease<LocalizationTable> table in this.tables)
            {
                if (table.Value.Strings.TryGetValue(lookup, out string value))
                {
                    return value;
                }
            }

            return key;
        }

        internal string ResolveEditorMenuText(int index, IReadOnlyList<string> candidates)
        {
            string key = EditorMenuTranslations.Keys[index];
            // SetCulture's explicit, untagged table ordering has always been
            // authoritative; only the newer automatic API tags individual tables.
            if (tableCultures == null)
                foreach (var table in tables)
                    if (table.Value.Strings.TryGetValue(key, out string text) && !string.IsNullOrWhiteSpace(text))
                        return text;
            foreach (string language in candidates)
            {
                if (tableCultures != null)
                    for (int i = 0; i < tableCultures.Length; i++)
                        if (tableCultures[i] == language && tables[i].Value.Strings.TryGetValue(key, out string text) &&
                            !string.IsNullOrWhiteSpace(text)) return text;
                if (BuiltIn(language) is { } translated) return translated;
            }
            return BuiltIn("en") ?? EditorMenuTranslations.LegacyFallback(index);

            string BuiltIn(string language)
            {
                if (!engineEditorMenus.TryGetValue(language, out var lease))
                {
                    if (resources.TryGet<LocalizationTable>(EditorMenuTranslations.ResourceIdFor(language), out var reference))
                        lease = reference.Load();
                    engineEditorMenus.Add(language, lease);
                }
                return lease?.Value.Strings.TryGetValue(key, out string builtIn) == true &&
                    !string.IsNullOrWhiteSpace(builtIn) ? builtIn : null;
            }
        }

        private void ClearEngineEditorMenus()
        {
            foreach (var lease in engineEditorMenus.Values) lease?.Dispose();
            engineEditorMenus.Clear();
        }

        public void Dispose()
        {
            foreach (ResourceLease<LocalizationTable> lease in this.tables)
            {
                lease.Dispose();
            }

            this.tables = [];
            ClearEngineEditorMenus();
            tableCultures = null;
            EngineTextCandidates = [];
            Revision = unchecked(Revision + 1);
        }
    }
}
