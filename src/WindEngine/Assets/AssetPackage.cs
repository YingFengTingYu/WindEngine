#nullable enable annotations
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Assets.Bundles;
using WindEngine.Resources;
using WindEngine.Textures;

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
    private readonly object streamGate = new();
    private int openingStreams;
    private readonly ILookup<string, ResourceDescriptor> groups;
    IEnumerable<ResourceDescriptor> IResourcePackage.Group(string name) => groups[name];
    public bool WorkerSafe => storage.WorkerSafe;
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
            AssetMetadata.ValidateHash(b.Hash);
            if (!lengths.TryAdd(b.Hash, b.Length) && lengths[b.Hash] != b.Length) throw new InvalidDataException("Inconsistent physical bundle length.");
            if (b.Length < 12 || b.Dependencies == null || b.Dependencies.Any(key => !bundles.ContainsKey(key))) throw new InvalidDataException("Invalid bundle dependencies.");
        }
        if (Catalog.Startup.Any(key => !bundles.ContainsKey(key))) throw new InvalidDataException("Unknown startup bundle.");
        records = Catalog.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var descriptors = new List<ResourceDescriptor>(records.Count);
        foreach (var r in Catalog.Resources)
        {
            var sources = new List<ResourceSource>(r.Variants.Count);
            foreach (var source in r.Variants)
            {
                AssetMetadata.ValidateHash(source.Blob);
                if (!bundles.ContainsKey(source.Bundle) || !bundles.ContainsKey(source.BlobBundle))
                    throw new InvalidDataException($"Unknown bundle for {r.Id}.");
                if (source.Location is {} location)
                {
                    if (location.Length < 0 || !location.Zstd && location.StoredLength != location.Length)
                        throw new InvalidDataException("Invalid catalog blob length.");
                    AssetReadStream.ValidateRange(location.Offset, location.StoredLength, bundles[source.BlobBundle].Length);
                }
                sources.Add(new(source.Variant, r.Id, source.Bundle, source.Properties, source.Dependencies));
            }
            descriptors.Add(new ResourceDescriptor(new ResourceId(name, r.Id), r.Type, r.Version, r.Group, sources));
        }
        Descriptors = descriptors.AsReadOnly();
        groups = descriptors.ToLookup(item => item.Group, StringComparer.Ordinal);
    }

    public string GetBundle(string resource) => GetBundle(resource, new ResourceSelection());
    public string GetBundle(string resource, ResourceSelection selection) =>
        records[resource].Select(selection)?.Bundle ?? throw new KeyNotFoundException($"No matching source for {resource}.");
    internal string GetBlobBundleFile(string resource) => bundles[records[resource].BlobBundle].Hash + ".bundle";

    public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained)
    {
        var blob = Describe(descriptor, out _);
        if (usage == ResourcePayloadUsage.Streamed && !blob.Zstd)
            return ResourcePayload.FromStreamFactory(() => new AssetReadStream(OpenBlob(blob), blob.Offset, blob.Length));
        return Read(blob, usage == ResourcePayloadUsage.Transient);
    }

    // Describe on the owner thread (older catalogs may need the bundle index).
    // The storage cursor pins its own version after OpenRead. Unmount must only
    // drain outstanding opens, never the lifetime of a playing stream.
    internal Func<Stream> PrepareStream(ResourceDescriptor descriptor)
    {
        if (!WorkerSafe) throw new InvalidOperationException("Storage requires the application thread.");
        var blob = Describe(descriptor, out _);
        return () =>
        {
            lock (streamGate)
            {
                BclCompat.ThrowIfDisposed(disposed, this);
                openingStreams++;
            }
            try
            {
                if (!blob.Zstd) return new AssetReadStream(OpenBlob(blob), blob.Offset, blob.Length);
                // Non-borrowed storage is a dedicated managed array.
                using var payload = Read(blob, borrow: false);
                return new IO.ReadOnlyMemoryStream(payload.Bytes);
            }
            finally
            {
                lock (streamGate)
                    if (--openingStreams == 0) Monitor.PulseAll(streamGate);
            }
        };
    }

    internal ResourcePayload Read(AssetBlob blob, bool borrow, int capacity = 0, bool resident = false)
    {
        ResourcePayload payload = null;
        try
        {
            using var stream = OpenBlob(blob);
            payload = resident ? buffers.ReadResident(stream, blob) : buffers.Read(stream, blob, borrow, capacity);
            return payload;
        }
        catch
        {
            // A host cursor can fail on close after the buffer has already been rented.
            payload?.Dispose();
            throw;
        }
    }

    internal AssetBlob Describe(ResourceDescriptor descriptor, out AssetTextureInfo texture)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (descriptor.Id.Package != Name || !records.TryGetValue(descriptor.Id.Name, out var record) ||
            descriptor.Path != record.Id || descriptor.Type != record.Type || descriptor.FormatVersion != record.Version ||
            descriptor.Group != record.Group) throw new ArgumentException("Unknown asset.");
        var source = record.Variants.First(v => v.Variant == descriptor.Selected?.Variant);
        var bundle = bundles[source.BlobBundle];
        texture = source.Texture;
        if (source.Location is {} location) return location with { BundleHash = bundle.Hash };
        if (!indexes.TryGetValue(bundle.Name, out var index))
        {
            using var stream = storage.OpenRead(bundle.Hash + ".bundle");
            if (stream.Length != bundle.Length) throw new InvalidDataException("Incomplete bundle.");
            indexes.Add(bundle.Name, index = AssetBundle.ReadIndex(stream, bundle.Hash));
        }
        var blob = index[source.Blob];
        texture ??= blob.Images?.GetValueOrDefault(record.Id);
        return blob;
    }

    private Stream OpenBlob(AssetBlob blob)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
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
        lock (streamGate)
        {
            disposed = true;
            while (openingStreams != 0) Monitor.Wait(streamGate);
        }
        buffers.Dispose();
        indexes.Clear();
    }
}
