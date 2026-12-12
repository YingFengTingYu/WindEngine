namespace WindEngine.Resources;

public sealed class ResourceRef<T>
    where T : class
{
    internal ResourceManager Manager { get; }
    internal ResourceEntry Entry { get; }

    internal ResourceRef(ResourceManager manager, ResourceEntry entry)
    {
        Manager = manager;
        Entry = entry;
    }

    public ResourceId Id => Entry.Descriptor.Id;
    public string Group => Entry.Descriptor.Group;
    public string Bundle => Entry.Package is Assets.AssetPackage package ? package.GetBundle(Id.Name) : Group;
    public T Value => Manager.Value<T>(Entry);

    public ResourceLease<T> Load() => Manager.Load(this);
    public Task<ResourceLease<T>> LoadAsync(CancellationToken cancellation = default) => Manager.LoadAsync(this, cancellation);
    public ResourceGroupPreload BeginGroupPreload() => Manager.BeginPreload(this, wholeGroup: true);
    public ResourceGroupPreload BeginPreload() => Manager.BeginPreload(this, wholeGroup: false);
}
