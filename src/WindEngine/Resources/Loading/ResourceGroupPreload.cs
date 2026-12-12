namespace WindEngine.Resources;

/// <summary>Pins loaded dependencies across frames. Acquire a lease before releasing the preload.</summary>
public sealed class ResourceGroupPreload : IDisposable
{
    private const int Lookahead = 8;
    private ResourceManager manager;
    private readonly IResourcePackage package;
    private readonly ResourceEntry[] order;
    private readonly ResourcePreloadScheduler scheduler;
    private readonly ResourceLoaderRegistry loaders;
    private int acquired, inspected;

    internal ResourceGroupPreload(ResourceManager manager, IResourcePackage package, ResourceEntry[] order,
        ResourcePreloadScheduler scheduler, ResourceLoaderRegistry loaders)
    {
        this.manager = manager;
        this.package = package;
        this.order = order;
        this.scheduler = scheduler;
        this.loaders = loaders;
    }

    internal bool UsesPackage(IResourcePackage candidate) =>
        ReferenceEquals(package, candidate) || Array.Exists(order, e => ReferenceEquals(e.Package, candidate));

    internal Task PendingPreparation => acquired < order.Length
        ? scheduler?.Pending(order[acquired]) ?? scheduler?.Draining() : null;

    private void Schedule()
    {
        if (scheduler == null) return;
        while (inspected < Math.Min(order.Length, acquired + Lookahead))
        {
            if (!scheduler.Schedule(this, order[inspected], loaders)) break;
            inspected++;
        }
    }

    // Zero attempts one entry without waiting for a worker. Upload itself may exceed the budget.
    public bool Advance(TimeSpan budget)
    {
        ObjectDisposedException.ThrowIf(manager == null, this);
        manager.CheckThread();
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, TimeSpan.Zero);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Schedule();
        while (acquired < order.Length)
        {
            var entry = order[acquired];
            if (scheduler != null)
            {
                var remaining = budget - System.Diagnostics.Stopwatch.GetElapsedTime(start);
                if (inspected <= acquired && scheduler.Draining() != null)
                {
                    if (!scheduler.WaitForDiscard(remaining)) return false;
                    Schedule();
                    continue;
                }
                // Another reservation can hold both slots indefinitely. Only fall back to a
                // synchronous load if there is no outstanding preparation for this entry.
                if (!scheduler.Ready(entry, remaining)) return false;
            }
            manager.AcquireEntry(entry);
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
        scheduler?.Unsubscribe(this);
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
