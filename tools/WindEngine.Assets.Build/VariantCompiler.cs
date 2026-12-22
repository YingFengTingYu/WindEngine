using System.Text.Json;
using System.Text.Json.Nodes;
using WindEngine.Resources;

namespace WindEngine.Build;

internal sealed record VariantInput(ResourceVariant Key, string Bundle)
{
    internal static VariantInput Read(JsonElement row)
    {
        string Text(string name) => row.TryGetProperty(name, out var value) ? value.GetString() : null;
        var key = new ResourceVariant(Text("locale"), row.TryGetProperty("scale", out var scale) ? scale.GetSingle() : 1,
            Text("quality")).Normalize();
        return new(key, Text("bundle"));
    }
}

// Resolve profile settings and compile each file under its declared ID. The queue carries
// the condition separately so even a custom compiler sees only the real public name.
internal static class VariantCompiler
{
    internal static void Expand(JsonObject root)
    {
        if (root.ContainsKey("variants"))
            throw new InvalidDataException("Move top-level variant mappings into each resource's variants array with source files.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var resources = new JsonArray();
        foreach (var entry in root["resources"].AsArray().ToArray())
            foreach (var file in Files(entry.AsObject())) resources.Add(file);
        root["resources"] = resources;
        if (root["atlases"] is not JsonArray atlases) return;
        var sheets = new JsonArray();
        foreach (var atlas in atlases.ToArray())
        {
            var batches = new Dictionary<VariantInput, JsonArray>();
            foreach (var image in atlas["images"].AsArray().ToArray())
                foreach (var file in Files(image.AsObject()))
                {
                    var key = VariantInput.Read(JsonSerializer.SerializeToElement(file));
                    if (!batches.TryGetValue(key, out var images)) batches.Add(key, images = new JsonArray());
                    images.Add(file);
                }
            int batch = 0;
            foreach (var (input, images) in batches)
            {
                var sheet = atlas.DeepClone().AsObject();
                sheet["images"] = images;
                // Independent pages let a sparse sprite fall back while its neighbour uses a translation.
                if (batch++ != 0) sheet["id"] = atlas["id"].GetValue<string>() + "Batch" + batch;
                sheets.Add(sheet);
            }
        }
        root["atlases"] = sheets;

        IEnumerable<JsonObject> Files(JsonObject entry)
        {
            string id = entry["id"].GetValue<string>();
            if (!ids.Add(id)) throw new InvalidDataException($"Duplicate asset {id}.");
            var variants = entry["variants"]?.AsArray();
            entry.Remove("variants");
            if (entry["source"] == null && (variants == null || variants.Count == 0))
                throw new InvalidDataException($"No file for {id}.");
            bool first = true;
            if (entry["source"] != null)
            {
                yield return entry.DeepClone().AsObject();
                first = false;
            }
            if (variants == null) yield break;
            foreach (var node in variants)
            {
                var row = node.AsObject();
                if (string.IsNullOrWhiteSpace(row["source"]?.GetValue<string>()))
                    throw new InvalidDataException($"Variant of {id} requires a source file.");
                var file = entry.DeepClone().AsObject();
                if (file["overrides"] is JsonObject overrides)
                    foreach (var (_, options) in overrides) options.AsObject().Remove("source");
                foreach (var (name, value) in row)
                {
                    if (name is not ("locale" or "scale" or "quality" or "bundle" or "source" or "properties" or
                        "overrides" or "format" or "maxSize" or "oversize" or "mipmaps" or "preset" or
                        "logicalWidth" or "logicalHeight" or "cols" or "rows" or "offsetX" or "offsetY" or "animInfo"))
                        throw new InvalidDataException($"Unexpected variant field {name} on {id}.");
                    if (name == "properties" && file[name] is JsonObject props)
                    {
                        foreach (var (k, v) in value.AsObject()) props[k] = v.DeepClone();
                    }
                    else file[name] = value.DeepClone();
                }
                if (!first) file["generateCode"] = false;
                first = false;
                yield return file;
            }
        }
    }
}
