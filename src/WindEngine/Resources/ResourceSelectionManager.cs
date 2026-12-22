#nullable enable annotations
namespace WindEngine.Resources;

public sealed partial class ResourceManager
{
    private readonly HashSet<ResourceId> variable = [];
    private readonly HashSet<ResourceId> pages = [];
    private readonly Dictionary<(ResourceId, ResourceVariant), ResourceEntry> exactEntries = [];
    private readonly HashSet<ResourceEntry> previousVersions = [];
    internal readonly HashSet<ResourceBindings.ISlot> LiveSlots = [];
    private bool selecting;
    public ResourceSelection Selection { get; private set; } = new();
    internal long SelectionRevision { get; private set; }
    private IEnumerable<ResourceEntry> AllEntries => entries.Values.Concat(previousVersions).Concat(exactEntries.Values);

    /// <summary>Inspect the current source without loading any data.</summary>
    public ResourceMatch Match(ResourceId id)
    {
        CheckThread();
        var target = Redirect(id);
        var source = Describe(target).Selected;
        var key = Describe(id).Selected?.Variant;
        var reason = Selection.Explain(key);
        if (target != id) reason |= ResourceFallback.Override;
        return new(id, key, source?.Bundle, reason, target == id ? null : target);
    }

    internal ResourceId Redirect(ResourceId id)
    {
        if (conditional != null && conditional.TryGetValue(id, out var options))
        {
            var key = entries[id].Descriptor.Selected?.Variant;
            foreach (var rule in options)
                if (rule.Variant == null || rule.Variant == key) return rule.Source;
        }
        return redirects != null && redirects.TryGetValue(id, out var target) ? target : id;
    }

    internal ResourceEntry ResolveEntry(ResourceId id) => entries[Redirect(id)];

    /// <summary>Read the neutral source, bypassing player overrides.</summary>
    public ResourceRef<T> GetExact<T>(ResourceId id) where T : class => GetExact<T>(id, ResourceVariant.Default);

    public ResourceRef<T> GetExact<T>(ResourceId id, ResourceVariant variant) where T : class
    {
        CheckThread();
        var entry = entries[id];
        ValidateType<T>(entry);
        var key = variant.Normalize();
        if (!entry.Descriptor.Variable && key == ResourceVariant.Default) return new(this, entry);
        if (!exactEntries.TryGetValue((id, key), out var exact))
        {
            var source = entry.Descriptor.Variants.FirstOrDefault(v => v.Variant == key)
                ?? throw new KeyNotFoundException($"No such variant for {id}: {key}.");
            exact = new ResourceEntry(entry.Descriptor.WithSource(source), entry.Package);
            exactEntries.Add((id, key), exact);
        }
        return new(this, exact);
    }

    internal IEnumerable<ResourceId> GroupIds(ResourceDescriptor item)
    {
        if (pages.Contains(item.Id)) yield break;
        var target = Redirect(item.Id);
        if (entries[target].Descriptor.Selected != null) yield return target;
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
                    if (store.StageChanges(changed)) affected.Add(store);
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

            foreach (var (store, entry) in changed)
                if (entry.Leases > 0) store.previousVersions.Add(entry);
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

    private bool StageChanges(List<(ResourceManager, ResourceEntry)> changed)
    {
        HashSet<ResourceId> dirty = [];
        foreach (var id in variable)
        {
            var entry = entries[id];
            var next = entry.Descriptor.Select(Selection);
            if (ReferenceEquals(next, entry.Descriptor)) continue;
            if (entry.Loading) throw new InvalidOperationException("Cannot switch variants inside a resource loader.");
            changed.Add((this, entry));
            entries[id] = new ResourceEntry(next, entry.Package);
            dirty.Add(id);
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
