using WindEngine.Assets.Catalog;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WindEngine.Build.Codecs;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;

namespace WindEngine.Build;

// Resolve once, before discovery (including Spine pages), compiling, and generating code.
internal sealed class ResourceProfiles
{
    private readonly List<string> chain = [];
    private readonly List<(string Type, string Group, Regex Path, JsonObject Options)> rules = [];
    private readonly JsonObject profiles;
    private readonly JsonObject presets = [];
    private readonly bool trace;
    private readonly HashSet<string> textureGroups = new(StringComparer.Ordinal);
    private readonly HashSet<JsonObject> matchedRules = [];

    internal static string FindSharedFile(string manifest)
    {
        string path = Path.Combine(Path.GetDirectoryName(manifest), "wind.profiles.json");
        return File.Exists(path) ? path : null;
    }

    // Only configuration dictionaries are merged. Resource identity, source paths,
    // bundle layout and code generation always belong to the package manifest.
    private static JsonObject Read(JsonObject manifest, byte[] shared)
    {
        if (shared == null) return manifest;
        var root = JsonNode.Parse(shared).AsObject();
        CheckFields(root, "shared resource settings", "defaults", "profiles", "rules", "presets", "textureFormat", "maxTextureSize", "textureBudget");
        // A local legacy root setting has the same priority as a local default.
        if (root["defaults"] is JsonObject defaults)
            foreach (string key in new[] { "maxTextureSize", "textureFormat" })
                if (manifest[key] != null) defaults.Remove(key);
        MergeObjects(root, manifest);
        return root;
    }

    private static void MergeObjects(JsonObject target, JsonObject layer)
    {
        foreach (var (key, value) in layer)
        {
            if (value is JsonObject obj && target[key] is JsonObject existing)
                MergeObjects(existing, obj);
            else if (key == "rules" && value is JsonArray rules && target[key] is JsonArray previous)
            {
                foreach (var rule in rules) previous.Add(rule.DeepClone());
            }
            else target[key] = value?.DeepClone();
        }
    }

    internal static string[] Names(byte[] bytes, byte[] shared) =>
        Read(JsonNode.Parse(bytes).AsObject(), shared)["profiles"]?.AsObject().Select(p => p.Key).ToArray() ?? [];

    internal static JsonElement Resolve(byte[] bytes, string selected, string platform, byte[] shared = null, bool trace = false,
        bool strict = false)
    {
        var local = JsonNode.Parse(bytes).AsObject();
        var root = Read(local, shared);
        if (strict && selected == null && platform != null) selected = platform;
        VariantCompiler.Expand(root);
        var resolver = new ResourceProfiles(root, selected, platform, trace);
        foreach (var item in root["resources"].AsArray())
            resolver.Apply(item.AsObject(), false);
        if (root["atlases"] is JsonArray atlases)
            foreach (var atlas in atlases)
            {
                resolver.Apply(atlas.AsObject(), true);
                foreach (var sprite in atlas["images"].AsArray())
                    foreach (var options in resolver.Overrides(sprite.AsObject()))
                    {
                        CheckFields(options, "sprite override", "source", "logicalWidth", "logicalHeight", "cols", "rows", "offsetX", "offsetY", "animInfo");
                        foreach (var (key, value) in options) sprite[key] = value?.DeepClone();
                    }
            }
        // A shared file can legitimately budget groups from other manifests.
        // Always check local names. Strict validation checks the entire selected configuration.
        resolver.CheckBudgetGroups(strict ? root : local);
        if (strict)
        {
            foreach (var rule in resolver.rules)
                if (!resolver.matchedRules.Contains(rule.Options))
                    throw new InvalidDataException($"No resource matches {rule.Options.GetPath()}.");
            if (root["textureFormat"] is JsonValue format) CheckFormat(format);
            foreach (var (_, preset) in resolver.presets)
                if (preset["format"] is JsonValue encoding) CheckFormat(encoding);
        }
        root["resolvedProfiles"] = JsonSerializer.SerializeToNode(resolver.chain);
        return JsonSerializer.SerializeToElement(root);
    }

    internal static ResourceBuildInput ReadInput(JsonElement item, string path)
    {
        Dictionary<string, string> properties = new(StringComparer.Ordinal);
        if (item.TryGetProperty("properties", out var fields))
            foreach (var field in fields.EnumerateObject())
                properties.Add(field.Name, field.Value.GetString());
        return new(item.GetProperty("id").GetString(), item.GetProperty("group").GetString(), path, properties);
    }

    private static void CheckFormat(JsonValue value) =>
        TextureEncoders.GetFormat(TextureFormatInfo.CanonicalName(value.GetValue<string>().ToLowerInvariant()));

    private void CheckBudgetGroups(JsonObject manifest)
    {
        Check(manifest);
        Check(manifest["defaults"]);
        foreach (string name in chain) Check(manifest["profiles"]?[name]);

        void Check(JsonNode layer)
        {
            if (layer?["textureBudget"]?["groupsMiB"] is not JsonObject groups) return;
            foreach (var (group, _) in groups)
                if (!textureGroups.Contains(group))
                    throw new InvalidDataException($"Unknown texture group '{group}' in {groups.GetPath()}. " +
                        $"Available groups: {string.Join(", ", textureGroups.Order(StringComparer.Ordinal))}.");
        }
    }

    private ResourceProfiles(JsonObject root, string selected, string platform, bool trace)
    {
        this.trace = trace;
        profiles = root["profiles"]?.AsObject() ?? [];
        if (selected == null && platform != null && profiles.ContainsKey(platform)) selected = platform;

        // Validate dormant profiles too. A typo should fail on the author's machine.
        var validated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, node) in profiles)
        {
            if (!Regex.IsMatch(name, @"\A[a-zA-Z0-9_-]+\z"))
                throw new InvalidDataException($"Invalid resource profile name '{name}'.");
            CheckFields(node.AsObject(), name, "inherits", "textureFormat", "maxTextureSize", "rules", "presets", "textureBudget");
            var path = new List<string>();
            for (string current = name; current != null && !validated.Contains(current); current = Parent(current))
            {
                if (!profiles.ContainsKey(current))
                    throw new InvalidDataException($"Unknown parent resource profile '{current}' in {name}.");
                if (path.Contains(current))
                    throw new InvalidDataException($"Resource profile cycle: {string.Join(" -> ", path)} -> {current}.");
                path.Add(current);
            }
            validated.UnionWith(path);
        }
        if (selected != null && !profiles.ContainsKey(selected))
            throw new InvalidDataException($"Unknown resource profile '{selected}'.");
        for (string current = selected; current != null; current = Parent(current))
            chain.Add(current);
        chain.Reverse();
        string Parent(string name) => profiles[name]["inherits"]?.GetValue<string>();

        AddPresets(root["presets"]);
        AddRules(root["rules"]);
        if (root["defaults"] != null)
        {
            var defaults = root["defaults"].AsObject();
            CheckFields(defaults, "defaults", "textureFormat", "maxTextureSize", "rules", "presets", "textureBudget");
            ApplyDefaults(defaults);
        }
        foreach (string name in chain) ApplyDefaults(profiles[name].AsObject());
        if (root["textureBudget"] is { } budget)
        {
            CheckFields(budget.AsObject(), "textureBudget", "totalMiB", "startupMiB", "groupsMiB");
            foreach (var (key, value) in budget.AsObject())
            {
                if (key == "groupsMiB")
                {
                    foreach (var (group, amount) in value.AsObject()) ValidateAmount(group, amount);
                }
                else ValidateAmount(key, value);
            }
        }
        int limit = root["maxTextureSize"]?.GetValue<int>() ?? 4096;
        if (limit < 4 || limit > TextureLayout.MaxSide || !System.Numerics.BitOperations.IsPow2(limit))
            throw new InvalidDataException($"maxTextureSize must be a power of two between 4 and {TextureLayout.MaxSide}.");

        static void ValidateAmount(string key, JsonNode amount)
        {
            if (string.IsNullOrWhiteSpace(key) || amount is not JsonValue value || !value.TryGetValue<int>(out int n) || n <= 0)
                throw new InvalidDataException($"Expected a positive integer MiB value for textureBudget '{key}'.");
        }

        void ApplyDefaults(JsonObject layer)
        {
            foreach (string key in new[] { "textureFormat", "maxTextureSize" })
                if (layer[key] != null) root[key] = layer[key].DeepClone();
            if (layer["textureBudget"] != null)
            {
                root["textureBudget"] ??= new JsonObject();
                MergeObjects(root["textureBudget"].AsObject(), layer["textureBudget"].AsObject());
            }
            AddPresets(layer["presets"]);
            AddRules(layer["rules"]);
        }
    }

    private static void CheckFields(JsonObject layer, string context, params string[] allowed)
    {
        foreach (var (key, value) in layer)
            if (!allowed.Contains(key) || value == null)
                throw new InvalidDataException($"Invalid '{key}' in {context}.");
    }

    private void AddPresets(JsonNode definitions)
    {
        if (definitions == null) return;
        foreach (var (name, options) in definitions.AsObject())
        {
            if (string.IsNullOrWhiteSpace(name) || options is not JsonObject preset)
                throw new InvalidDataException($"Invalid texture preset '{name}'.");
            CheckFields(preset, $"texture preset '{name}'", "format", "maxSize", "oversize", "mipmaps", "padding");
        }
        MergeObjects(presets, definitions.AsObject());
    }

    private void AddRules(JsonNode list)
    {
        if (list == null) return;
        foreach (var node in list.AsArray())
        {
            var rule = node.AsObject();
            CheckFields(rule, "resource rule", "type", "group", "match", "properties", "format", "mipmaps", "maxSize", "oversize", "padding", "preset");
            string path = rule["match"]?.GetValue<string>();
            rules.Add((rule["type"]?.GetValue<string>(), rule["group"]?.GetValue<string>(),
                path == null ? null : new Regex(path, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant), rule));
        }
    }

    private IEnumerable<JsonObject> Overrides(JsonObject item)
    {
        if (item["overrides"] == null) yield break;
        var overrides = item["overrides"].AsObject();
        foreach (var entry in overrides)
            if (!profiles.ContainsKey(entry.Key))
                throw new InvalidDataException($"Unknown profile '{entry.Key}' in overrides for {item["id"]}.");
        foreach (string name in chain)
            if (overrides[name] != null) yield return overrides[name].AsObject();
    }

    private void Apply(JsonObject item, bool atlas)
    {
        string type = atlas ? "wind.atlas" : item["type"].GetValue<string>();
        string group = item["group"].GetValue<string>();
        string path = item["source"]?.GetValue<string>().Replace('\\', '/');
        bool texture = type is "wind.image" or "wind.tiled-image" or "wind.atlas";
        if (texture) textureGroups.Add(group);
        var props = new JsonObject();
        var options = new JsonObject();
        JsonArray applied = trace ? [] : null;
        foreach (var rule in rules)
        {
            if (rule.Type != null && rule.Type != type || rule.Group != null && rule.Group != group ||
                rule.Path != null && (path == null || !rule.Path.IsMatch(path))) continue;
            matchedRules.Add(rule.Options);
            applied?.Add(rule.Options.GetPath());
            Merge(rule.Options);
        }
        applied?.Add(item.GetPath());
        Merge(item);
        foreach (var layer in Overrides(item))
        {
            if (atlas) CheckFields(layer, "atlas override", "format", "maxSize", "padding", "mipmaps", "preset");
            else CheckFields(layer, "resource override", "source", "properties", "format", "maxSize", "mipmaps", "oversize", "preset",
                "logicalWidth", "logicalHeight", "cols", "rows", "offsetX", "offsetY", "animInfo");
            if (layer["source"] != null) item["source"] = layer["source"].DeepClone();
            applied?.Add(layer.GetPath());
            Merge(layer);
        }
        if (atlas)
        {
            foreach (var (key, value) in options) item[key] = value.DeepClone();
        }
        else if (props.Count > 0) item["properties"] = props;
        if (trace) item["applied"] = applied;

        void Merge(JsonObject layer)
        {
            if (texture && layer["preset"] != null)
            {
                string name = layer["preset"].GetValue<string>();
                if (presets[name] is not JsonObject preset)
                    throw new InvalidDataException($"Unknown texture preset '{name}' on {item["id"]}.");
                applied?.Add("preset " + name);
                Merge(preset);
            }
            if (!atlas && layer["properties"] != null)
                foreach (var (key, value) in layer["properties"].AsObject())
                {
                    if (key == "animInfo") throw new InvalidDataException($"Use a top-level animInfo object for {item["id"]}.");
                    props[key] = Scalar(value);
                }
            if (layer.TryGetPropertyValue("animInfo", out var animation))
            {
                if (type != "wind.image" || animation is not JsonObject)
                    throw new InvalidDataException($"Expected an animInfo object on an image: {item["id"]}.");
                props["animInfo"] = animation.ToJsonString();
            }
            if (!texture) return;
            foreach (var (key, value) in layer)
            {
                if (type == "wind.image" && ImageLayout.IsField(key))
                {
                    props[key] = Scalar(value);
                    continue;
                }
                if (type == "wind.image" && (key == "invScale" || key == "layout" && value is JsonObject legacy && legacy.ContainsKey("invScale")))
                    throw new InvalidDataException($"Use logicalWidth and logicalHeight for {item["id"]}.");
                if (key is not ("format" or "maxSize" or "padding" or "mipmaps" or "oversize")) continue;
                if (atlas && key != "oversize") options[key] = value.DeepClone();
                else if (!atlas && key != "padding") props[key] = Scalar(value);
            }
        }
    }

    private static string Scalar(JsonNode node) => node is JsonValue ? node.ToString() :
        throw new InvalidDataException("Resource properties must be strings, numbers or booleans.");
}
