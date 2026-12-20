#nullable enable annotations
using WindEngine.Resources.Loading;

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
    public string Bundle => Entry.Descriptor.Bundle;
    /// <summary>Borrowed until the last lease is released. Retain a lease when storing the asset.</summary>
    public T Value => Manager.Value<T>(Entry);

    /// <summary>Inspect this entry only, without loading it or retaining its asset.</summary>
    public ResourceResidency CaptureResidency()
    {
        Manager.CheckThread();
        if (!Entry.Mounted) throw new InvalidOperationException($"Package unmounted: {Id}");
        return ResourceResidency.Capture(Entry);
    }

    public ResourceLease<T> Load() => Manager.Load(this);
    public Task<ResourceLease<T>> LoadAsync(CancellationToken cancellation = default) => Manager.LoadAsync(this, cancellation);
    public ResourceGroupPreload BeginGroupPreload() => Manager.BeginPreload(this, wholeGroup: true);
    public ResourceGroupPreload BeginPreload() => Manager.BeginPreload(this, wholeGroup: false);
}
