using System.Runtime.ExceptionServices;

namespace WindEngine.Resources.Loading;

/// <summary>Pins loaded dependencies across frames. Acquire a lease before releasing the preload.</summary>
public sealed class ResourceGroupPreload : IDisposable
{
    private const int Lookahead = 8;
    private ResourceManager manager;
    private readonly ResourceEntry root;
    private readonly long revision;
    private readonly ResourceEntry[] order;
    private readonly ResourcePreloadScheduler scheduler;
    private readonly bool background;
    private ExceptionDispatchInfo failure;
    private HashSet<ResourceEntry> reserved;
    private int acquired, inspected, planned;
    internal string OriginStack { get; set; }
    /// <summary>Local resources prepared on the owning thread, independent of network bytes.</summary>
    public int LoadedCount => acquired;
    public int TotalCount => order.Length;
    public ResourceLoadPriority Priority { get; }
    internal CancellationToken Cancellation { get; init; }

    internal ResourceGroupPreload(ResourceManager manager, ResourceEntry root, ResourceEntry[] order,
        ResourcePreloadScheduler scheduler, bool background, ResourceLoadPriority priority)
    {
        this.manager = manager;
        this.root = root;
        revision = manager.SelectionRevision;
        this.order = order;
        this.scheduler = scheduler;
        this.background = background;
        Priority = priority;
        // A different subscriber can publish the shared worker result. Record the caller only once.
        OriginStack = manager.LeaseStack();
    }

    internal bool UsesPackage(IResourcePackage candidate) =>
        ReferenceEquals(root.Package, candidate) || Array.Exists(order, e => ReferenceEquals(e.Package, candidate));

    internal Task PendingPreparation => acquired < order.Length ? scheduler.Pending(order[acquired]) : null;

    internal void Pin(ResourceEntry entry)
    {
        if (!(reserved ??= []).Add(entry)) return;
        entry.Leases++;
        Acquired(entry);
    }

    internal void Acquired(ResourceEntry entry)
    {
        entry.PreloadLeases++;
        if (scheduler.Level == ResourceDiagnosticsLevel.Detailed)
            manager.TrackLease(entry, this, ResourceLeaseKind.Preload, root.Descriptor.Id, OriginStack);
    }

    internal void Borrow(ResourceEntry entry)
    {
        manager.AcquireEntry(entry, this);
        (reserved ??= []).Add(entry);
    }

    private void Schedule()
    {
        if (!background || scheduler.Frame.Paused(Priority)) return;
        int limit = scheduler.Frame.Constrained ? 1 : Lookahead;
        while (inspected < Math.Min(order.Length, acquired + limit))
        {
            planned = inspected + 1;
            if (reserved?.Contains(order[inspected]) != true && !manager.Schedule(this, order[inspected])) break;
            inspected++;
        }
    }

    /// <summary>Advance higher-priority preloads first, within both the call and frame budgets.
    /// Zero attempts one entry without waiting for a worker. An upload may exceed the budget.</summary>
    public bool Advance(TimeSpan budget)
    {
        BclCompat.ThrowIfDisposed(manager == null, this);
        manager.CheckThread();
        BclCompat.ThrowIfLessThan(budget, TimeSpan.Zero);
        try
        {
            Validate();
            return acquired == order.Length || scheduler.Frame.Advance(this, budget);
        }
        catch (Exception error)
        {
            try { Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            throw;
        }
    }

    internal void Fail(Exception error) => failure ??= ExceptionDispatchInfo.Capture(error);

    internal void Validate()
    {
        failure?.Throw();
        if (revision != manager.SelectionRevision) throw new OperationCanceledException("Resource selection changed while preloading.");
    }

    internal bool AdvanceCore(TimeSpan budget)
    {
        Validate();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Schedule();
        while (acquired < order.Length)
        {
            if (scheduler.Frame.Paused(Priority)) return false;
            var entry = order[acquired];
            var remaining = budget - BclCompat.GetElapsedTime(start);
            if (background && inspected <= acquired && scheduler.Busy() is { } busy)
            {
                if (!ResourcePreloadScheduler.Ready(busy, remaining)) return false;
                Schedule();
                continue;
            }
            // Only await this group's read. An unrelated worker's fault belongs to its subscribers.
            if (scheduler.Pending(entry) is { IsCompleted: false } pending)
            {
                if (!ResourcePreloadScheduler.Ready(pending, remaining)) return false;
                if (BclCompat.GetElapsedTime(start) >= budget) return false;
            }
            if (reserved?.Remove(entry) != true) manager.AcquireEntry(entry, this);
            acquired++;
            inspected = Math.Max(inspected, acquired);
            Schedule();
            if (BclCompat.GetElapsedTime(start) >= budget) break;
        }
        return acquired == order.Length;
    }

    internal void DiscardLookahead()
    {
        scheduler.Unsubscribe(this);
        // Lookahead may plan a synchronous read or hit the byte limit before a
        // worker starts. Do not let that plan retain an old device policy forever.
        for (int i = acquired; i < planned; i++)
        {
            var entry = order[i];
            if (entry.Preparation != null && scheduler.Pending(entry) == null)
                entry.Preparation = null;
        }
        inspected = planned = acquired;
    }

    public void Dispose()
    {
        if (manager == null) return;
        manager.CheckThread();
        var cleanup = new DisposalBatch();
        scheduler.Frame.Remove(this);
        DiscardLookahead();
        void Release(ResourceEntry entry)
        {
            manager.ForgetLease(entry, this);
            entry.PreloadLeases--;
            manager.Release(entry);
        }
        if (reserved != null)
        {
            foreach (var entry in reserved) cleanup.Run(() => Release(entry));
            reserved.Clear();
        }
        while (acquired > 0)
        {
            var entry = order[--acquired];
            cleanup.Run(() => Release(entry));
        }
        OriginStack = null;
        manager.Forget(this);
        manager = null;
        cleanup.ThrowIfFailed("Failed to release asset preload.");
    }
}
