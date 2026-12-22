using WindEngine.Video;
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Bundles;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZstdSharp;
using WindEngine.Resources;
using WindEngine.Textures;

namespace WindEngine.Build;

// Keep only one compiled asset and its compressed bytes in memory while building large catalogs.
internal sealed class AssetBundleBuilder : IDisposable
{
    private sealed record Blob(string Hash, int Length, int StoredLength, bool Zstd)
    {
        public SortedSet<string> Owners { get; } = new(StringComparer.Ordinal);
        public string Bundle { get; set; }
    }

    private readonly string scratch = Directory.CreateTempSubdirectory("wind-bundle-").FullName;
    private readonly Dictionary<string, Blob> blobs = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, AssetRecord> resources = new(StringComparer.Ordinal);
    private readonly List<(Regex Pattern, string Replacement)> rules = new();
    private readonly string[] startup;
    private readonly bool compress;
    private readonly string package;
    private readonly HashSet<string> imports;
    private readonly Compressor compressor = new(9);

    public AssetBundleBuilder(JsonElement manifest)
    {
        package = manifest.GetProperty("package").GetString();
        compress = !manifest.TryGetProperty("compress", out var compression) || compression.GetBoolean();
        imports = manifest.TryGetProperty("imports", out var external) ? external.EnumerateArray().Select(x => x.GetString()).ToHashSet(StringComparer.Ordinal) : [];
        startup = ["main"];
        if (manifest.TryGetProperty("bundles", out var config))
        {
            startup = config.GetProperty("startup").EnumerateArray().Select(x => x.GetString()).ToArray();
            foreach (var rule in config.GetProperty("rules").EnumerateArray())
                rules.Add((new Regex(rule.GetProperty("match").GetString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking), rule.GetProperty("name").GetString()));
        }
    }

    public int ResourceCount => resources.Count;
    internal IEnumerable<AssetRecord> Records => resources.Values;
    internal IReadOnlyList<string> Startup => startup;
    internal void DeclareImport(string address) => imports.Add(address);

    public void Add(CompiledResource item, VariantInput variant = null)
    {
        _ = new ResourceId(package, item.Id);
        string owner = "main";
        foreach (var rule in rules)
        {
            Match match = rule.Pattern.Match(item.Group);
            if (match.Success) { owner = match.Result(rule.Replacement); break; }
        }
        if (variant?.Bundle != null)
        {
            if (string.IsNullOrWhiteSpace(variant.Bundle)) throw new InvalidDataException($"Empty bundle for {item.Id}.");
            owner = variant.Bundle;
        }
        var key = variant?.Key ?? ResourceVariant.Default;
        if (resources.TryGetValue(item.Id, out var existing) && (existing.Type != item.Type ||
            existing.Version != item.FormatVersion || existing.Group != item.Group ||
            existing.Variants.Any(v => v.Variant == key)))
            throw new InvalidDataException($"Duplicate or incompatible asset {item.Id} {key}.");
        string hash = Convert.ToHexStringLower(SHA256.HashData(item.Data.Span));
        if (!blobs.TryGetValue(hash, out var blob))
        {
            ReadOnlySpan<byte> stored = item.Data.Span;
            if (compress && item.Type != VideoClipLoader.ResourceType && stored.Length > 128)
            {
                var candidate = compressor.Wrap(stored);
                if (candidate.Length < stored.Length) stored = candidate;
            }
            using (var output = File.Create(Path.Combine(scratch, hash))) output.Write(stored);
            blobs.Add(hash, blob = new Blob(hash, item.Data.Length, stored.Length, stored.Length != item.Data.Length));
        }
        // A video sharing an earlier, compressed blob still needs a seekable on-disk range.
        if (blob.Zstd && item.Type == VideoClipLoader.ResourceType)
        {
            using (var output = File.Create(Path.Combine(scratch, hash))) output.Write(item.Data.Span);
            blobs[hash] = blob = blob with { Zstd = false, StoredLength = blob.Length };
        }
        blob.Owners.Add(owner);
        var image = item.Image;
        var props = item.Properties == null || item.Properties.Count == 0 ? null :
            item.Properties.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value);
        var source = new AssetVariant(key, owner, "", hash, props,
            item.Dependencies?.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray() ?? [],
            image == null ? null : new(image.Encoding, image.Alpha, image.ColorSpace,
                image.Mips.Select(m => new AssetMip(m.Width, m.Height, m.Offset, m.Length, m.RowPitch)).ToArray()));
        resources[item.Id] = new(item.Id, item.Group, item.Type, item.FormatVersion,
            existing == null ? [source] : [.. existing.Variants, source]);
    }

    public void Write(string path)
    {
        var directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        var locations = new Dictionary<string, AssetBlob>(StringComparer.Ordinal);
        var sets = new SortedDictionary<string, List<Blob>>(StringComparer.Ordinal);
        var sources = resources.Values.SelectMany(r => r.Variants);
        foreach (var source in sources) sets.TryAdd(source.Bundle, []);
        foreach (var blob in blobs.Values.OrderBy(b => b.Hash, StringComparer.Ordinal))
        {
            blob.Bundle = blob.Owners.Count == 1 ? blob.Owners.Min : "shared-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", blob.Owners))));
            if (!sets.TryGetValue(blob.Bundle, out var list)) sets.Add(blob.Bundle, list = []);
            list.Add(blob);
        }
        foreach (string name in startup)
            if (!sets.ContainsKey(name)) throw new InvalidDataException($"Unknown startup bundle '{name}'.");
        var dependencies = sets.Keys.ToDictionary(key => key, key => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);
        void Visit(AssetRecord asset)
        {
            if (done.Contains(asset.Id)) return;
            if (!visiting.Add(asset.Id)) throw new InvalidDataException($"Dependency cycle at {asset.Id}.");
            foreach (var source in asset.Variants)
            {
                var deps = dependencies[source.Bundle];
                string owner = blobs[source.Blob].Bundle;
                if (owner != source.Bundle) deps.Add(owner);
                foreach (string address in source.Dependencies)
                {
                    int split = address.IndexOf(':');
                    if (split >= 0 && address[..split] != package)
                    {
                        if (!imports.Contains(address)) throw new InvalidDataException($"Undeclared import {address}.");
                        continue;
                    }
                    if (!resources.TryGetValue(address[(split + 1)..], out var child))
                        throw new InvalidDataException($"Missing {address} in {asset.Id}.");
                    foreach (var file in child.Variants)
                        if (file.Bundle != source.Bundle) deps.Add(file.Bundle);
                    Visit(child);
                }
            }
            visiting.Remove(asset.Id);
            done.Add(asset.Id);
        }
        foreach (var r in resources.Values) Visit(r);
        var images = resources.Values.SelectMany(r => r.Variants.Where(s => s.Texture != null)
            .Select(s => (r.Id, s.Blob, s.Texture))).ToLookup(r => r.Blob, StringComparer.Ordinal);
        List<AssetBundleInfo> bundles = [];
        foreach (var (name, contents) in sets)
        {
            long offset = 0;
            var index = contents.Select(b =>
            {
                var entry = new AssetBlob(b.Hash, offset, b.StoredLength, b.Length, b.Zstd)
                {
                    Images = images.Contains(b.Hash) ? images[b.Hash].DistinctBy(r => r.Id).ToDictionary(r => r.Id, r => r.Texture, StringComparer.Ordinal) : null
                };
                offset += b.StoredLength;
                return entry;
            }).ToArray();
            string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                AssetBundle.WriteHeader(stream, index);
                long start = stream.Position;
                foreach (var entry in index) locations.Add(entry.Hash, entry with { Offset = start + entry.Offset, Images = null });
                foreach (var b in contents)
                {
                    using var data = File.OpenRead(Path.Combine(scratch, b.Hash));
                    data.CopyTo(stream);
                }
                long length = stream.Length;
                stream.Position = 0;
                string hash = Convert.ToHexStringLower(SHA256.HashData(stream));
                stream.Dispose();
                string target = Path.Combine(directory, hash + ".bundle");
                // This also repairs a missing or damaged build output on a rebuild.
                File.Move(temp, target, true);
                bundles.Add(new(name, hash, length, dependencies[name].ToArray()));
            }
            finally { File.Delete(temp); }
        }
        AssetCatalog catalog = new(1, package, startup, bundles, resources.Values.Select(r =>
            new AssetRecord(r.Id, r.Group, r.Type, r.Version, r.Variants.Select(s =>
                s with { BlobBundle = blobs[s.Blob].Bundle, Location = locations[s.Blob] }).ToArray())).ToArray());
        BuildFiles.WriteAtomically(path + ".files", Encoding.UTF8.GetBytes(string.Join("\n", bundles.Select(b => b.Hash + ".bundle").Distinct(StringComparer.Ordinal)) + "\n"));
        BuildFiles.WriteAtomically(path, AssetMetadata.WriteCatalog(catalog));
    }

    public void Dispose()
    {
        compressor.Dispose();
        Directory.Delete(scratch, recursive: true);
    }
}
