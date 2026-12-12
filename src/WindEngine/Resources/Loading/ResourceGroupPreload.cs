using System.Runtime.ExceptionServices;

namespace WindEngine.Resources.Loading;

/// <summary>Pins loaded dependencies across frames. Acquire a lease before releasing the preload.</summary>
public sealed class ResourceGroupPreload : IDisposable
{
    private const int Lookahead = 8;
    private ResourceManager manager;
    private readonly IResourcePackage package;
    private readonly ResourceEntry[] order;
    private readonly ResourcePreloadScheduler scheduler;
    private readonly bool background;
    private ExceptionDispatchInfo failure;
    private HashSet<ResourceEntry> reserved;
    private int acquired, inspected;

    internal ResourceGroupPreload(ResourceManager manager, IResourcePackage package, ResourceEntry[] order,
        ResourcePreloadScheduler scheduler, bool background)
    {
        this.manager = manager;
        this.package = package;
        this.order = order;
        this.scheduler = scheduler;
        this.background = background;
    }

    internal bool UsesPackage(IResourcePackage candidate) =>
        ReferenceEquals(package, candidate) || Array.Exists(order, e => ReferenceEquals(e.Package, candidate));

    internal Task PendingPreparation => acquired < order.Length ? scheduler.Pending(order[acquired]) : null;

    internal void Pin(ResourceEntry entry)
    {
        (reserved ??= []).Add(entry);
        entry.Leases++;
    }

    private void Schedule()
    {
        if (!background) return;
        while (inspected < Math.Min(order.Length, acquired + Lookahead))
        {
            if (!manager.Schedule(this, order[inspected])) break;
            inspected++;
        }
    }

    // Zero attempts one entry without waiting for a worker. Upload itself may exceed the budget.
    public bool Advance(TimeSpan budget)
    {
        ObjectDisposedException.ThrowIf(manager == null, this);
        manager.CheckThread();
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, TimeSpan.Zero);
        try { return AdvanceCore(budget); }
        catch (Exception error)
        {
            try { Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            throw;
        }
    }

    internal void Fail(Exception error) => failure ??= ExceptionDispatchInfo.Capture(error);

    private bool AdvanceCore(TimeSpan budget)
    {
        failure?.Throw();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Schedule();
        while (acquired < order.Length)
        {
            var entry = order[acquired];
            var remaining = budget - System.Diagnostics.Stopwatch.GetElapsedTime(start);
            if (background && inspected <= acquired && scheduler.Busy() is { } busy)
            {
                if (!ResourcePreloadScheduler.Ready(busy, remaining)) return false;
                Schedule();
                continue;
            }
            // Only await this group's read. An unrelated worker's fault belongs to its subscribers.
            if (scheduler.Pending(entry) is { } pending && !ResourcePreloadScheduler.Ready(pending, remaining))
                return false;
            if (reserved?.Remove(entry) != true) manager.AcquireEntry(entry, this);
            acquired++;
            inspected = Math.Max(inspected, acquired);
            Schedule();
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) >= budget) break;
        }
        return acquired == order.Length;
    }

    public void Dispose()
    {
        if (manager == null) return;
        manager.CheckThread();
        var cleanup = new DisposalBatch();
        scheduler.Unsubscribe(this);
        if (reserved != null)
        {
            foreach (var entry in reserved) cleanup.Run(() => manager.Release(entry));
            reserved.Clear();
        }
        while (acquired > 0)
        {
            var entry = order[--acquired];
            cleanup.Run(() => manager.Release(entry));
        }
        manager.Forget(this);
        manager = null;
        cleanup.ThrowIfFailed("Failed to release asset preload.");
    }
}
