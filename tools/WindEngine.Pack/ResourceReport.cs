using System.Security.Cryptography;
using System.Text.Json;
using WindEngine.Assets.Catalog;

namespace WindEngine.Build;

// Read back the catalog so reports reflect the actual encoding, layout and bundle
// sizes, including changes made by importers and the texture encoder.
internal sealed record ResourceReport(string Package, string[] Profiles, string TextureFormat, int MaxTextureSize,
    int Hits, int Misses, BuildMemory Compilation, TextureMemoryReport TextureMemory,
    IReadOnlyList<string> StartupBundles, IReadOnlyList<AssetBundleInfo> Bundles, ResourceReport.Entry[] Resources)
{
    internal sealed record Entry(string Id, string Type, string Group, string Source, string Bundle,
        string Cache, string[] Applied, string RequestedFormat, int? MaxSize, string Encoding,
        int? Width, int? Height, int? LogicalWidth, int? LogicalHeight, int? MipCount,
        long? TextureBytes, long? Rgba8Bytes, int? StoredBytes, IReadOnlyList<string> Dependencies,
        string Blob, string BlobBundle, string MetadataHash)
    {
        public SourceInfo[] Variants { get; init; }
    }

    internal sealed record SourceInfo(string Locale, float Scale, string Quality, string Bundle, string BlobBundle,
        string Blob, int? StoredBytes, IReadOnlyList<string> Dependencies, long? TextureBytes);

    internal static Entry DescribeRecord(AssetRecord record, string prefix = "", string source = null, string cache = null,
        string[] applied = null, string requestedFormat = null, int? maxSize = null)
    {
        var mip = record.Texture?.Mips[0];
        TextureMemoryReport.Footprint? size = record.Texture == null ? null : TextureMemoryReport.Measure(record.Texture);
        int? Size(string axis, int? fallback)
        {
            var props = record.Properties;
            string value = props?.GetValueOrDefault("logical" + axis) ??
                props?.GetValueOrDefault(axis.ToLowerInvariant()) ?? props?.GetValueOrDefault("content" + axis);
            return int.TryParse(value, out int size) ? size : fallback;
        }
        // Ignore storage offsets. Repacking an unrelated resource may move a blob.
        string metadata = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { record.Version, Sources = record.Variants.Select(v => new { v.Variant, v.Properties, v.Texture }) })));
        return new(prefix + record.Id, record.Type, record.Group, source, prefix + record.Bundle,
            cache, applied ?? [], requestedFormat, maxSize, record.Texture?.Encoding, mip?.Width, mip?.Height,
            Size("Width", mip?.Width), Size("Height", mip?.Height), record.Texture?.Mips.Count,
            size?.EstimatedBytes, size?.Rgba8Bytes, record.Location?.StoredLength, record.Dependencies,
            record.Variants.Count == 1 ? record.Blob :
                Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(record.Variants.Select(v => v.Blob)))),
            prefix + record.BlobBundle, metadata)
        {
            Variants = record.Variants.Select(v => new SourceInfo(v.Variant.Locale, v.Variant.Scale, v.Variant.Quality,
                prefix + v.Bundle, prefix + v.BlobBundle, v.Blob, v.Location?.StoredLength, v.Dependencies,
                v.Texture == null ? null : TextureMemoryReport.Measure(v.Texture).EstimatedBytes)).ToArray()
        };
    }

    internal static ResourceReport Read(string output, JsonElement root, ResourceBuildCache cache, string format, int limit,
        TextureMemoryReport memory, BuildMemory compilation)
    {
        using var input = File.OpenRead(output);
        var catalog = AssetMetadata.ReadCatalog(input);
        var items = root.GetProperty("resources").EnumerateArray().DistinctBy(item => item.GetProperty("id").GetString()).ToDictionary(item => item.GetProperty("id").GetString());
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("atlases", out var atlases))
            foreach (var atlas in atlases.EnumerateArray())
                foreach (var sprite in atlas.GetProperty("images").EnumerateArray())
                {
                    string id = sprite.GetProperty("id").GetString();
                    items.TryAdd(id, atlas);
                    sources[id] = sprite.GetProperty("source").GetString();
                }
        foreach (var record in catalog.Resources)
        {
            if (!items.TryGetValue(record.Id, out var owner)) continue;
            foreach (var source in record.Variants)
            {
                if (record.Type == "wind.tiled-image")
                    foreach (string page in source.Dependencies) items[page] = owner;
                if (source.Properties?.GetValueOrDefault("atlas") is string atlasPage) items[atlasPage] = owner;
            }
        }

        Entry Describe(AssetRecord record)
        {
            items.TryGetValue(record.Id, out var item);
            string Field(string key) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value)
                ? value.ToString() : null;
            string Option(string key) => item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("properties", out var properties) && properties.TryGetProperty(key, out var val)
                ? val.ToString() : Field(key);
            bool image = record.Type is "wind.image" or "wind.tiled-image";
            int max = int.TryParse(Option("maxSize"), out int n) ? n : Field("type") == null ? 2048 : limit;
            string[] applied = item.ValueKind == JsonValueKind.Object ? item.GetProperty("applied").Deserialize<string[]>() : [];
            return DescribeRecord(record, "", sources.GetValueOrDefault(record.Id) ?? Field("source"),
                cache.Status(record.Id), applied, image ? Option("format") ?? format : null,
                image ? Math.Min(max, limit) : null);
        }

        return new(catalog.Package, root.GetProperty("resolvedProfiles").Deserialize<string[]>(), format, limit,
            cache.Hits, cache.Misses, compilation, memory, catalog.Startup, catalog.Bundles, catalog.Resources.Select(Describe).ToArray());
    }

    internal void Print(string command, string id)
    {
        string profile = Profiles.Length == 0 ? "default" : string.Join(" -> ", Profiles);
        if (command == "bundle")
        {
            TextureMemory.Print(profile, false);
            return;
        }
        Console.WriteLine($"[{profile}] {Package}: {Resources.Length} resources, {Bundles.Count} bundles, " +
            $"{Bundles.Sum(b => b.Length)} bytes, {TextureFormat}, maxTextureSize={MaxTextureSize}");
        TextureMemory.Print(profile, true);
        if (command == "validate") return;
        var target = id == null ? null : Resources.FirstOrDefault(resource => resource.Id == id)
            ?? throw new InvalidDataException($"Unknown resource '{id}' in {Package}.");
        var dependencies = target?.Dependencies.ToHashSet(StringComparer.Ordinal);
        foreach (var item in Resources)
        {
            if (target != null && item != target && !dependencies.Contains(item.Id)) continue;
            string texture = item.Encoding == null ? "" :
                $" {item.Encoding} {item.Width}x{item.Height} mips={item.MipCount} textureBytes={item.TextureBytes}";
            if (item.LogicalWidth != null && (item.LogicalWidth != item.Width || item.LogicalHeight != item.Height))
                texture += $" logical={item.LogicalWidth}x{item.LogicalHeight}";
            Console.WriteLine($"  {item.Id} ({item.Type}) {item.Source}{texture} bundle={item.Bundle} cache={item.Cache}");
            if (target == null) continue;
            if (item.RequestedFormat != null)
                Console.WriteLine($"    requested={item.RequestedFormat} maxSize={item.MaxSize}");
            if (item.Applied.Length > 0) Console.WriteLine($"    {string.Join(" -> ", item.Applied)}");
            if (item.Dependencies.Count > 0) Console.WriteLine($"    dependencies: {string.Join(", ", item.Dependencies)}");
        }
    }
}
