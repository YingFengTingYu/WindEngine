namespace WindEngine.Resources;

public sealed class ResourceLoadContext
{
    internal Assets.AssetPackage Package { get; init; }
    public ResourceManager Resources { get; }
    public ResourceDescriptor Descriptor { get; }
    internal List<IDisposable> Dependencies { get; private set; }

    internal ResourceLoadContext(ResourceManager resources, ResourceDescriptor descriptor)
    {
        Resources = resources;
        Descriptor = descriptor;
    }

    public ResourceId Resolve(string address) => ResourceId.Resolve(Descriptor.Id.Package, address);

    public T Require<T>(ResourceId id)
        where T : class
    {
        ResourceLease<T> lease = Resources.Get<T>(id).Load();
        (Dependencies ??= new()).Add(lease);
        return lease.Value;
    }
}
