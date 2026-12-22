#nullable enable annotations
namespace WindEngine.Resources;

public sealed partial class ResourceManager
{
    private readonly Dictionary<string, VariantIndex> variantSets = new(StringComparer.Ordinal);
    private readonly HashSet<ResourceEntry> previousVersions = [];
    internal readonly HashSet<ResourceBindings.ISlot> LiveSlots = [];
    private bool selecting;
    public ResourceSelection Selection { get; private set; } = new();
    internal long SelectionRevision { get; private set; }
    private IEnumerable<ResourceEntry> AllEntries => previousVersions.Count == 0 ? entries.Values : entries.Values.Concat(previousVersions);

    /// <summary>Inspect the chosen physical descriptor without acquiring the resource.</summary>
    public ResourceMatch Match(ResourceId id)
    {
        CheckThread();
        var match = variantSets.TryGetValue(id.Package, out var index) ? index.Match(id, Selection) : new ResourceMatch(id, id, null);
        ResourceId physical = match.PhysicalId;
        if (redirects != null && (redirects.TryGetValue(physical, out var replacement) || redirects.TryGetValue(id, out replacement)))
            physical = replacement;
        return match with { PhysicalId = physical };
    }

    internal ResourceId Redirect(ResourceId id) => Match(id).PhysicalId;
    internal ResourceEntry ResolveEntry(ResourceId id) => entries[Redirect(id)];

    /// <summary>Load a named physical descriptor without locale or player redirects.</summary>
    public ResourceRef<T> GetExact<T>(ResourceId id) where T : class
    {
        CheckThread();
        var entry = entries[id];
        ValidateType<T>(entry);
        return new(this, entry);
    }

    internal IEnumerable<ResourceId> GroupIds(ResourceDescriptor item)
    {
        var id = item.Id;
        if (!variantSets.TryGetValue(id.Package, out var index))
        {
            yield return Redirect(id);
            yield break;
        }
        foreach (string name in index.LogicalFor(id.Name))
        {
            var target = Redirect(new ResourceId(id.Package, name));
            if (entries.ContainsKey(target)) yield return target;
        }
    }

    public void SetDisplay(float scale, string? quality = null) =>
        Select(new ResourceSelection(Selection.Cultures, scale, quality));

    public void Select(ResourceSelection selection) => Select(selection, null, null);

    // Stage all affected composites and live handles together. Existing leases retain their exact
    // entries, including an old dependency tree, until the last holder releases them.
    internal void Select(ResourceSelection selection, Action? prepare, Action? commit)
    {
        CheckActive();
        EnsureMutable();
        BclCompat.ThrowIfNull(selection);
        if (selecting) throw new InvalidOperationException("A resource selection is already in progress.");
        selecting = true;
        var previous = Selection;
        var stores = new List<ResourceManager> { this };
        stores.AddRange(views.Where(v => !v.retired));
        var changed = new List<(ResourceManager Store, ResourceEntry Entry)>();
        var affected = new List<ResourceManager>();
        var pending = new List<ResourceBindings.ISlot>();
        try
        {
            try
            {
                foreach (var store in stores)
                {
                    store.Selection = selection;
                    if (store.StageChanges(previous, changed)) affected.Add(store);
                }
                prepare?.Invoke();
                foreach (var store in affected)
                {
                    foreach (var slot in store.LiveSlots)
                    {
                        slot.Prepare(store);
                        pending.Add(slot);
                    }
                }
            }
            catch (Exception error)
            {
                var cleanup = new DisposalBatch();
                foreach (var slot in pending) cleanup.Run(slot.ReleasePending);
                foreach (var store in stores) store.Selection = previous;
                foreach (var (store, entry) in changed) store.entries[entry.Descriptor.Id] = entry;
                throw DisposalBatch.Preserve(error, () => cleanup.ThrowIfFailed("Variant rollback failed."));
            }

            foreach (var (store, entry) in changed) store.previousVersions.Add(entry);
            foreach (var store in affected) store.SelectionRevision++;
            foreach (var slot in pending) slot.Swap();
            var release = new DisposalBatch();
            if (commit != null) release.Run(commit);
            foreach (var slot in pending) release.Run(slot.ReleasePending);
            try { release.ThrowIfFailed("Resource selection committed, but cleanup failed."); }
            catch (AggregateException error) { throw new ResourceBindingCleanupException(error); }
        }
        finally { selecting = false; }
    }

    private bool StageChanges(ResourceSelection previous, List<(ResourceManager, ResourceEntry)> changed)
    {
        HashSet<ResourceId> dirty = [];
        foreach (var (package, index) in variantSets)
            foreach (string name in index.LogicalNames)
            {
                ResourceId id = new(package, name);
                if (index.Match(id, previous).PhysicalId != index.Match(id, Selection).PhysicalId) dirty.Add(id);
            }
        if (dirty.Count == 0) return false;
        if (entries.Values.Any(e => e.Loading))
            throw new InvalidOperationException("Cannot switch variants inside a resource loader.");

        // Only live composites can have retained a previous version. Follow declared edges
        // transitively, including cross-package dependencies.
        var live = entries.Values.Where(e => e.Leases != 0 && e.Descriptor.Dependencies.Count > 0).ToList();
        bool advanced;
        do
        {
            advanced = false;
            for (int i = live.Count - 1; i >= 0; --i)
            {
                var entry = live[i];
                var id = entry.Descriptor.Id;
                if (!entry.Descriptor.Dependencies.Any(a =>
                {
                    var dependency = ResourceId.Resolve(id.Package, a);
                    return dirty.Contains(dependency) || dirty.Contains(Redirect(dependency));
                })) continue;
                entries[id] = new ResourceEntry(entry.Descriptor, entry.Package);
                changed.Add((this, entry));
                live.RemoveAt(i);
                dirty.Add(id);
                advanced = true;
            }
        } while (advanced);
        return true;
    }
}
