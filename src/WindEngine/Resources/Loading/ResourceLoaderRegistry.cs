namespace WindEngine.Resources.Loading;

// Plan and Load run on the owner thread. Only Read may run on a worker.
// Metadata-only resources omit Read and receive no payload.
/// <summary>Read may run on a worker when WorkerBytes is positive. Load runs on the owning loop.
/// Set WorkerBytes to zero for thread-affine sources. A missing Read supplies a null payload.</summary>
#nullable enable annotations
public sealed class ResourcePreparation
{
    public long WorkerBytes { get; }
    public Func<ResourcePayload>? Read { get; }
    public Func<ResourceLoadContext, ResourcePayload?, object> Load { get; }

    public ResourcePreparation(long workerBytes, Func<ResourcePayload>? read,
        Func<ResourceLoadContext, ResourcePayload?, object> load)
    {
        if (workerBytes < 0) throw new ArgumentOutOfRangeException(nameof(workerBytes));
        if (workerBytes > 0 && read == null) throw new ArgumentNullException(nameof(read));
        WorkerBytes = workerBytes;
        Read = read;
        Load = load ?? throw new ArgumentNullException(nameof(load));
    }
}
#nullable restore annotations

/// <summary>Optional companion to IResourceLoader. Plan is called on the owning thread.</summary>
public interface IResourcePreparer
{
    ResourcePreparation Plan(IResourcePackage package, ResourceDescriptor descriptor);
}

internal sealed record ResourceLoader(Type AssetType, IResourcePreparer Preparer, ResourcePayloadUsage Usage, bool CanShareAcrossViews,
    Func<ResourceLoadContext, ResourcePayload, object> Load, Action<object> Unload);

internal sealed class ResourceLoaderRegistry
{
    private readonly Dictionary<(string, int), ResourceLoader> loaders = new();

    internal void Register<T>(IResourceLoader<T> loader) where T : class =>
        loaders.Add((loader.Type, loader.FormatVersion), new(typeof(T), loader as IResourcePreparer,
            loader.PayloadUsage, loader.CanShareAcrossViews, (context, payload) => loader.Load(context, payload), asset => loader.Unload((T)asset)));

    internal bool TryGet(ResourceDescriptor descriptor, out ResourceLoader loader) =>
        loaders.TryGetValue((descriptor.Type, descriptor.FormatVersion), out loader);

    internal ResourceLoader Get(ResourceDescriptor descriptor) =>
        TryGet(descriptor, out var loader) ? loader :
            throw new NotSupportedException($"Register a loader for {descriptor.Type} v{descriptor.FormatVersion}.");
}
