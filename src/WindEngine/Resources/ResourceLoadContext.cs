#nullable enable annotations
namespace WindEngine.Resources;

public sealed class ResourceLoadContext
{
    public ResourceManager Resources { get; }
    public ResourceDescriptor Descriptor { get; }
    internal List<IDisposable> Dependencies { get; private set; }

    internal ResourceLoadContext(ResourceManager resources, ResourceDescriptor descriptor)
    {
        Resources = resources;
        Descriptor = descriptor;
    }

    public ResourceId Resolve(string address) => Resources.Dependency(Descriptor, address);

    public T Require<T>(string address) where T : class => Require<T>(Resolve(address));

    public T Require<T>(ResourceId id)
        where T : class
    {
        Resources.CheckDependency(Descriptor, id);
        ResourceLease<T> lease = Resources.Load(Resources.Get<T>(id), Descriptor.Id);
        (Dependencies ??= new()).Add(lease);
        return lease.Value;
    }
}
