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

    public T Require<T>(string address) where T : class => Acquire<T>(Resolve(address));

    public T Require<T>(ResourceId id)
        where T : class
    {
        return Acquire<T>(Resources.Redirect(id));
    }

    private T Acquire<T>(ResourceId id) where T : class
    {
        Resources.CheckDependency(Descriptor, id);
        ResourceLease<T> lease = Resources.Load(new ResourceRef<T>(Resources, Resources.CurrentEntry(id)), Descriptor.Id);
        (Dependencies ??= new()).Add(lease);
        return lease.Value;
    }
}
