using System.Text.Json;
using System.Text.Json.Nodes;
using WindEngine.Resources;

namespace WindEngine.Build;

// Expand alternate files before profile resolution. Each file is a normal compiler input,
// with independent cache keys, texture rules and dependencies. Aliases add no data.
internal static class VariantCompiler
{
    internal static void Expand(JsonObject root)
    {
        var links = root["variants"]?.AsArray() ?? new JsonArray();
        var resources = root["resources"].AsArray();
        foreach (var entry in resources.ToArray()) ExpandEntry(entry.AsObject(), resources);
        if (root["atlases"] is JsonArray atlases)
        {
            foreach (var atlas in atlases.ToArray())
            {
                var images = atlas["images"].AsArray();
                var pages = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
                foreach (var item in images.ToArray()) ExpandEntry(item.AsObject(), images, atlas.AsObject(), pages);
            }
        }
        if (root["variants"] == null && links.Count != 0) root["variants"] = links;

        void ExpandEntry(JsonObject entry, JsonArray entries, JsonObject atlas = null, Dictionary<string, JsonArray> pages = null)
        {
            if (entry["variants"] == null) return;
            string id = entry["id"].GetValue<string>();
            JsonArray variants = entry["variants"].AsArray();
            entry.Remove("variants");
            foreach (var node in variants)
            {
                var link = node.DeepClone().AsObject();
                if (link.ContainsKey("id") || (link["source"] == null) == (link["resource"] == null))
                    throw new InvalidDataException($"Variant of {id} requires exactly one source or resource.");
                link["id"] = id;
                if (link["source"] != null)
                {
                    var copy = entry.DeepClone().AsObject();
                    string suffix = Suffix(link);
                    string physical = id + "__variant_" + suffix;
                    copy["id"] = physical;
                    copy["source"] = link["source"].DeepClone();
                    copy["generateCode"] = false;
                    if (copy["overrides"] is JsonObject overrides)
                        foreach (var (_, options) in overrides) options.AsObject().Remove("source");
                    link.Remove("source");
                    link["resource"] = physical;
                    if (atlas == null) entries.Add(copy);
                    else
                    {
                        if (!pages.TryGetValue(suffix, out var sprites))
                        {
                            var page = atlas.DeepClone().AsObject();
                            page["id"] = atlas["id"].GetValue<string>() + "__variant_" + suffix;
                            pages.Add(suffix, sprites = new JsonArray());
                            page["images"] = sprites;
                            root["atlases"].AsArray().Add(page);
                        }
                        sprites.Add(copy);
                    }
                }
                links.Add(link);
            }
        }
    }

    private static string Suffix(JsonObject rule)
    {
        var key = new ResourceVariant("key", rule["locale"]?.GetValue<string>(), rule["scale"]?.GetValue<float>() ?? 1,
            rule["quality"]?.GetValue<string>()).Normalize();
        string bundle = rule["bundle"]?.GetValue<string>();
        string label = FormattableString.Invariant($"{key.Locale}|{key.Scale:R}|{key.Quality}|{bundle}");
        return Convert.ToHexStringLower(System.Text.Encoding.UTF8.GetBytes(label));
    }

    internal static VariantIndex Attach(JsonElement root, SortedDictionary<string, WindEngine.Assets.Catalog.AssetRecord> records)
    {
        if (root.TryGetProperty("variants", out var variants))
        {
            foreach (var rule in variants.EnumerateArray())
            {
                foreach (var field in rule.EnumerateObject())
                    if (field.Name is not ("id" or "resource" or "quality" or "locale" or "scale" or "bundle"))
                        throw new InvalidDataException($"Unknown variant field {field.Name}.");
                string Text(string name) => rule.TryGetProperty(name, out var value) ? value.GetString() : null;
                string target = rule.GetProperty("resource").GetString();
                if (!records.TryGetValue(target, out var record))
                    throw new InvalidDataException($"Unknown variant resource {target}.");
                var properties = new Dictionary<string, string>(record.Properties ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                var key = new ResourceVariant(rule.GetProperty("id").GetString(), Text("locale"),
                    rule.TryGetProperty("scale", out var scale) ? scale.GetSingle() : 1, Text("quality"));
                key.AddTo(properties);
                records[target] = new(record.Id, record.Group, record.Type, record.Version, record.Bundle, record.BlobBundle,
                    record.Blob, properties, record.Dependencies, record.Texture);
            }
        }
        return new VariantIndex(records.Values);
    }
}
