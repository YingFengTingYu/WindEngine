namespace WindEngine.Resources;

// Planning runs on the application thread. A positive reservation permits worker execution.
internal readonly record struct ResourcePreparation(long WorkerBytes, Func<Assets.AssetDecodeBuffers, ResourcePayload> Read);

internal interface IResourcePreparer
{
    ResourcePreparation? Plan(Assets.AssetPackage package, ResourceDescriptor descriptor);
}

internal sealed record ResourceLoader(Type AssetType, IResourcePreparer Preparer, ResourcePayloadUsage Usage,
    Func<ResourceLoadContext, ResourcePayload, object> Load, Action<object> Unload)
{
    internal ResourcePayload Acquire(ResourceEntry entry)
    {
        if (entry.Package is not Assets.AssetPackage package) return entry.Package.Acquire(entry.Descriptor);
        var plan = Preparer?.Plan(package, entry.Descriptor);
        return plan is { } request ? package.Read(request) : package.Acquire(entry.Descriptor, Usage);
    }
}

internal sealed class ResourceLoaderRegistry
{
    private readonly Dictionary<(string, int), ResourceLoader> loaders = new();

    internal void Register<T>(IResourceLoader<T> loader) where T : class =>
        loaders.Add((loader.Type, loader.FormatVersion), new(typeof(T), loader as IResourcePreparer,
            loader.PayloadUsage, (context, payload) => loader.Load(context, payload), asset => loader.Unload((T)asset)));

    internal bool TryGet(ResourceDescriptor descriptor, out ResourceLoader loader) =>
        loaders.TryGetValue((descriptor.Type, descriptor.FormatVersion), out loader);

    internal ResourceLoader Get(ResourceDescriptor descriptor) =>
        TryGet(descriptor, out var loader) ? loader :
            throw new NotSupportedException($"Register a loader for {descriptor.Type} v{descriptor.FormatVersion}.");
}
