namespace WindEngine.Assets;

/// <summary>The catalog contains all typed addresses. Mounting it performs no bundle I/O.</summary>
public sealed class AssetPackage : IResourcePackage
{
    private readonly IAssetStorage storage;
    private readonly Dictionary<string, AssetRecord> records;
    private readonly Dictionary<string, AssetBundleInfo> bundles;
    private readonly Dictionary<string, Dictionary<string, AssetBlob>> indexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> lengths = new(StringComparer.Ordinal);
    private readonly AssetDecodeBuffers buffers = new();
    private readonly ILookup<string, ResourceDescriptor> groups;
    internal IEnumerable<ResourceDescriptor> Group(string name) => groups[name];
    internal bool WorkerSafe => storage.WorkerSafe;
    private bool disposed;
    public string Name { get; }
    public IReadOnlyList<ResourceDescriptor> Descriptors { get; }
    public AssetCatalog Catalog { get; }

    public AssetPackage(string name, string catalogName, IAssetStorage storage)
    {
        this.storage = storage;
        using var stream = storage.OpenRead(catalogName);
        Catalog = AssetMetadata.ReadCatalog(stream);
        if (Catalog.Version != 1 || Catalog.Package != name || Catalog.Resources == null || Catalog.Bundles == null || Catalog.Startup == null)
            throw new InvalidDataException($"Invalid asset catalog for {name}.");
        Name = name;
        bundles = Catalog.Bundles.ToDictionary(b => b.Name, StringComparer.Ordinal);
        foreach (var b in bundles.Values)
        {
            ContentArchive.ValidateHash(b.Hash);
            if (!lengths.TryAdd(b.Hash, b.Length) && lengths[b.Hash] != b.Length) throw new InvalidDataException("Inconsistent physical bundle length.");
            if (b.Length < 12 || b.Dependencies == null || b.Dependencies.Any(key => !bundles.ContainsKey(key))) throw new InvalidDataException("Invalid bundle dependencies.");
        }
        if (Catalog.Startup.Any(key => !bundles.ContainsKey(key))) throw new InvalidDataException("Unknown startup bundle.");
        records = Catalog.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var descriptors = new List<ResourceDescriptor>(records.Count);
        foreach (var r in Catalog.Resources)
        {
            ContentArchive.ValidateHash(r.Blob);
            if (!bundles.ContainsKey(r.Bundle) || !bundles.ContainsKey(r.BlobBundle)) throw new InvalidDataException($"Unknown bundle for {r.Id}.");
            if (r.Location is {} location)
            {
                if (location.Length < 0 || !location.Zstd && location.StoredLength != location.Length)
                    throw new InvalidDataException("Invalid catalog blob length.");
                AssetReadStream.ValidateRange(location.Offset, location.StoredLength, bundles[r.BlobBundle].Length);
                records[r.Id] = r with { Location = location with { BundleHash = bundles[r.BlobBundle].Hash } };
            }
            descriptors.Add(new ResourceDescriptor(new ResourceId(name, r.Id), r.Type, r.Version, r.Group, r.Id, r.Properties));
        }
        Descriptors = descriptors.AsReadOnly();
        groups = descriptors.ToLookup(item => item.Group, StringComparer.Ordinal);
    }

    internal IReadOnlyList<string> Dependencies(string resource) => records[resource].Dependencies;

    public string GetBundle(string resource) => records[resource].Bundle;
    internal string GetBlobBundleFile(string resource) => bundles[records[resource].BlobBundle].Hash + ".bundle";

    public ResourcePayload Acquire(ResourceDescriptor descriptor) => Acquire(descriptor, null);

    internal ResourcePayload Acquire(ResourceDescriptor descriptor, ImageResourceLoader loader, bool borrowDecodedBytes = false)
    {
        // Region coordinates and the parent dependency are wholly described by the catalog.
        if (loader != null && descriptor.Properties.ContainsKey("atlas"))
            return new ResourcePayload(ReadOnlyMemory<byte>.Empty);
        var blob = Describe(descriptor, out var texture);
        if (descriptor.Type == VideoClipLoader.ResourceType && !blob.Zstd)
            return new ResourcePayload(ReadOnlyMemory<byte>.Empty)
            {
                OpenStream = () => new AssetReadStream(OpenBlob(blob), blob.Offset, blob.Length)
            };
        if (texture != null && loader != null)
            return ReadPrepared(loader.Plan(texture, blob.Length), loader, buffers, blob, texture);
        using var stream = OpenBlob(blob);
        return buffers.Read(stream, blob, texture, borrowDecodedBytes);
    }

    internal ResourcePayload ReadPrepared(TexturePlan plan, ImageResourceLoader loader, AssetDecodeBuffers lane,
        AssetBlob blob, AssetTextureInfo info) => AssetTextureUpload.Read(plan, loader.ConversionCache,
            lane, null, blob, info, loader.CanBorrowUpload, this);

    internal AssetBlob Describe(ResourceDescriptor descriptor, out AssetTextureInfo texture)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (descriptor.Id.Package != Name || !records.TryGetValue(descriptor.Id.Name, out var record) ||
            descriptor.Path != record.Id || descriptor.Type != record.Type || descriptor.FormatVersion != record.Version ||
            descriptor.Group != record.Group) throw new ArgumentException("Unknown asset.");
        var bundle = bundles[record.BlobBundle];
        texture = record.Texture;
        if (record.Location is {} location) return location;
        if (!indexes.TryGetValue(bundle.Name, out var index))
        {
            using var stream = storage.OpenRead(bundle.Hash + ".bundle");
            if (stream.Length != bundle.Length) throw new InvalidDataException("Incomplete bundle.");
            indexes.Add(bundle.Name, index = AssetBundle.ReadIndex(stream, bundle.Hash));
        }
        var blob = index[record.Blob];
        texture ??= blob.Images?.GetValueOrDefault(record.Id);
        return blob;
    }

    internal Stream OpenBlob(AssetBlob blob)
    {
        var stream = storage.OpenRead(blob.BundleHash + ".bundle");
        try
        {
            if (stream.Length != lengths[blob.BundleHash]) throw new InvalidDataException("Incomplete bundle.");
            AssetReadStream.ValidateRange(blob.Offset, blob.StoredLength, stream.Length);
            stream.Position = blob.Offset;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    public void Dispose()
    {
        buffers.Dispose();
        indexes.Clear();
        disposed = true;
    }
}
