#nullable enable annotations
using WindEngine.Resources.Loading;

namespace WindEngine.Resources;

public sealed class ResourceRef<T>
    where T : class
{
    internal ResourceManager Manager { get; }
    private readonly ResourceEntry anchor;
    private readonly ResourceId? logical;
    internal ResourceEntry Entry => logical is { } name && anchor.Mounted ? Manager.ResolveEntry(name) : anchor;

    internal ResourceRef(ResourceManager manager, ResourceEntry entry, ResourceId? logical = null)
    {
        Manager = manager;
        anchor = entry;
        this.logical = logical;
    }

    public ResourceId LogicalId => logical ?? anchor.Descriptor.Id;
    /// <summary>Keep a live lease that follows the resource selection.</summary>
    public ResourceHandle<T> Bind() => new(null, LogicalId, Load(), Manager, exact: logical == null);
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
