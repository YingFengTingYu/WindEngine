namespace WindEngine.Resources.Loading;

// Plan and Load run on the owner thread. Only Read may run on a worker.
// Metadata-only resources omit Read and receive no payload.
internal sealed record ResourcePreparation(long WorkerBytes, Func<ResourcePayload> Read,
    Func<ResourceLoadContext, ResourcePayload, object> Load);

internal interface IResourcePreparer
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
