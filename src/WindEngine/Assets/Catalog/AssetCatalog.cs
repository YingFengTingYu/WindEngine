#nullable enable annotations
using System.Collections;
using System.Collections.ObjectModel;
using WindEngine.Textures;

namespace WindEngine.Assets.Catalog;

/// <summary>One immutable package inventory. Builder-owned lists are copied at construction.</summary>
public sealed record AssetCatalog(int Version, string Package, IReadOnlyList<string> Startup,
    IReadOnlyList<AssetBundleInfo> Bundles, IReadOnlyList<AssetRecord> Resources)
{
    public IReadOnlyList<string> Startup { get; } = CatalogCollections.Copy(Startup);
    public IReadOnlyList<AssetBundleInfo> Bundles { get; } = CatalogCollections.Copy(Bundles);
    public IReadOnlyList<AssetRecord> Resources { get; } = CatalogCollections.Copy(Resources);
}

public sealed record AssetBundleInfo(string Name, string Hash, long Length, IReadOnlyList<string> Dependencies)
{
    public IReadOnlyList<string> Dependencies { get; } = CatalogCollections.Copy(Dependencies);
}

public sealed record AssetRecord(string Id, string Group, string Type, int Version, string Bundle, string BlobBundle,
    string Blob, IReadOnlyDictionary<string, string>? Properties, IReadOnlyList<string> Dependencies, AssetTextureInfo? Texture)
{
    public IReadOnlyDictionary<string, string>? Properties { get; } = CatalogCollections.Copy(Properties);
    public IReadOnlyList<string> Dependencies { get; } = CatalogCollections.Copy(Dependencies);
    public AssetBlob? Location { get; init; }
}

public sealed record AssetBlob(string Hash, long Offset, int StoredLength, int Length, bool Zstd)
{
    private readonly IReadOnlyDictionary<string, AssetTextureInfo>? images;
    public IReadOnlyDictionary<string, AssetTextureInfo>? Images
    {
        get => images;
        init => images = CatalogCollections.Copy(value);
    }
    internal string? BundleHash { get; init; }
}

internal static class CatalogCollections
{
    // Standard read-only wrappers can expose the mutable backing array or
    // dictionary via ICollection.SyncRoot, including the key and value views.
    private sealed class Items<T>(T[] items) : ReadOnlyCollection<T>(items), ICollection
    {
        object ICollection.SyncRoot => this;
    }

    private sealed class Entries<T> : Dictionary<string, T>, ICollection
    {
        internal Entries(IReadOnlyDictionary<string, T> items) : base(items.Count, StringComparer.Ordinal)
        {
            foreach (var item in items) Add(item.Key, item.Value);
        }

        private readonly object sync = new();
        object ICollection.SyncRoot => sync;
    }

    internal static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> items)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        return items.Count == 0 ? Array.Empty<T>() : new Items<T>(items.ToArray());
    }

    internal static IReadOnlyDictionary<string, T>? Copy<T>(IReadOnlyDictionary<string, T>? items) =>
        items == null ? null : new ReadOnlyDictionary<string, T>(new Entries<T>(items));
}
