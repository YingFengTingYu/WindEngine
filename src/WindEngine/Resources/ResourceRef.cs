#nullable enable annotations
using WindEngine.Resources.Loading;

namespace WindEngine.Resources;

public sealed class ResourceRef<T>
    where T : class
{
    internal ResourceManager Manager { get; }
    private readonly ResourceEntry anchor;
    private readonly ResourceId? logical;
    internal ResourceEntry Entry
    {
        get
        {
            if (logical == null) return anchor;
            if (!anchor.Mounted || !Manager.IsMounted(anchor)) return anchor;
            return Manager.ResolveEntry(logical.Value);
        }
    }

    internal ResourceRef(ResourceManager manager, ResourceEntry entry, ResourceId? logical = null)
    {
        Manager = manager;
        anchor = entry;
        this.logical = logical;
    }

    /// <summary>Keep a live lease that follows the resource selection.</summary>
    public ResourceHandle<T> Bind() => new(null, Id, Load(), Manager, logical == null ? anchor.Descriptor.Selected?.Variant : null);
    public ResourceId Id => logical ?? anchor.Descriptor.Id;
    public string Group => Entry.Descriptor.Group;
    public string Bundle => Entry.Descriptor.Bundle;
    /// <summary>Borrowed until the last lease is released. Retain a lease when storing the asset.</summary>
    public T Value => Manager.Value<T>(Entry);

    /// <summary>Inspect this entry only, without loading it or retaining its asset.</summary>
    public ResourceResidency CaptureResidency()
    {
        Manager.CheckThread();
        if (!Entry.Mounted || !Manager.IsMounted(Entry)) throw new InvalidOperationException($"Package unmounted: {Id}");
        return ResourceResidency.Capture(Entry);
    }

    public ResourceLease<T> Load() => Manager.Load(this);
    public Task<ResourceLease<T>> LoadAsync(CancellationToken cancellation = default) => Manager.LoadAsync(this, cancellation);
    public Task<ResourceLease<T>> LoadAsync(ResourceLoadPriority priority, CancellationToken cancellation) =>
        Manager.LoadAsync(this, priority, cancellation);
    public ResourceGroupPreload BeginGroupPreload() => Manager.BeginPreload(this, wholeGroup: true);
    public ResourceGroupPreload BeginGroupPreload(ResourceLoadPriority priority) => Manager.BeginPreload(this, true, priority);
    public ResourceGroupPreload BeginPreload() => Manager.BeginPreload(this, wholeGroup: false);
    public ResourceGroupPreload BeginPreload(ResourceLoadPriority priority) => Manager.BeginPreload(this, false, priority);
}
