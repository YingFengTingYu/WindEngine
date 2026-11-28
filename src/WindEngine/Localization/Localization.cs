using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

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

        public LocalizationTable Load(ResourceLoadContext context, ResourcePayload payload) => LocalizationTable.Parse(new UTF8Encoding(false, true).GetString(payload.Bytes.Span));
    }

    public sealed class Localization : IDisposable
    {
        private readonly ResourceManager resources;
        private ResourceLease<LocalizationTable>[] tables = [];
        private NumberFormatInfo numberFormat;
        public string Culture { get; private set; } = "";
        public NumberFormatInfo NumberFormat => numberFormat ?? NumberFormatInfo.CurrentInfo;

        public event Action Changed;
        public Localization(ResourceManager resources) => this.resources = resources;
        public void SetCulture(string culture, params ResourceId[] tableIds) => SetCulture(culture, tableIds, null);

        /// <summary>Sets the game language, its string tables, and optional number formatting rules that also work in globalization-invariant mode.</summary>
        public void SetCulture(string culture, ResourceId[] tableIds, NumberFormatInfo numberFormat)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(culture);
            NumberFormatInfo nextNumberFormat = numberFormat == null ? GetNumberFormat(culture) : NumberFormatInfo.ReadOnly(numberFormat);
            List<ResourceLease<LocalizationTable>> next = new();
            try
            {
                foreach (ResourceId id in tableIds)
                {
                    next.Add(this.resources.Get<LocalizationTable>(id).Load());
                }
            }
            catch
            {
                foreach (ResourceLease<LocalizationTable> lease in next)
                {
                    lease.Dispose();
                }

                throw;
            }

            ResourceLease<LocalizationTable>[] old = this.tables;
            this.tables = next.ToArray();
            Culture = culture;
            this.numberFormat = nextNumberFormat;
            foreach (ResourceLease<LocalizationTable> lease in old)
            {
                lease.Dispose();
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

        public string Translate(string key)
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

        public void Dispose()
        {
            foreach (ResourceLease<LocalizationTable> lease in this.tables)
            {
                lease.Dispose();
            }

            this.tables = [];
        }
    }
}
