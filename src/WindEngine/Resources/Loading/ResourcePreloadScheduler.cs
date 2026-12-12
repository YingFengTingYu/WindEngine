namespace WindEngine.Resources;

// Only the owner thread changes jobs and subscriptions. Workers only read bytes.
internal sealed class ResourcePreloadScheduler : IDisposable
{
    private const long ConcurrentBytes = 64L << 20;
    private readonly Lane[] lanes = [new(), new()];

    private sealed class Lane
    {
        internal readonly Assets.AssetDecodeBuffers Buffers = new();
        internal readonly HashSet<ResourceGroupPreload> Subscribers = [];
        internal ResourceEntry Entry;
        internal Task<ResourcePayload> Work;
        internal long Reservation;

        internal ResourcePayload Take()
        {
            try { return Work.GetAwaiter().GetResult(); }
            finally
            {
                Work = null;
                Entry = null;
                Reservation = 0;
                Subscribers.Clear();
            }
        }

        internal void Discard()
        {
            // A cancelled read can still hold a stream. Keep the slot until cleanup finishes.
            Work = Work.ContinueWith(task =>
            {
                if (task.IsCompletedSuccessfully) task.Result.Dispose();
                else _ = task.Exception;
                return (ResourcePayload)null;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private Lane Find(ResourceEntry entry)
    {
        foreach (var lane in lanes)
            if (lane.Entry == entry && lane.Subscribers.Count != 0) return lane;
        return null;
    }

    // A false result leaves the caller's lookahead cursor on this entry.
    internal bool Schedule(ResourceGroupPreload owner, ResourceEntry entry, ResourceLoaderRegistry loaders)
    {
        if (entry.Asset != null || entry.Package is not Assets.AssetPackage { WorkerSafe: true } package ||
            !loaders.TryGet(entry.Descriptor, out var loader) || loader.Preparer == null) return true;
        if (Find(entry) is { } shared)
        {
            shared.Subscribers.Add(owner);
            return true;
        }

        long reserved = 0;
        Lane free = null;
        foreach (var lane in lanes)
        {
            if (lane.Subscribers.Count == 0 && lane.Work is { IsCompleted: true }) lane.Take();
            if (lane.Work == null) free ??= lane;
            else reserved += lane.Reservation;
        }
        if (free == null) return false;
        if (loader.Preparer.Plan(package, entry.Descriptor) is not { WorkerBytes: > 0 } plan) return true;
        if (reserved != 0 && reserved + plan.WorkerBytes > ConcurrentBytes) return false;
        free.Entry = entry;
        free.Subscribers.Add(owner);
        free.Reservation = plan.WorkerBytes;
        free.Work = Task.Run(() => plan.Read(free.Buffers));
        return true;
    }

    internal Task Pending(ResourceEntry entry) => Find(entry)?.Work;

    private static bool Ready(Task work, TimeSpan remaining)
    {
        if (work.IsCompleted) return true;
        if (remaining <= TimeSpan.Zero) return false;
        try { return work.Wait((int)Math.Min(int.MaxValue, Math.Ceiling(remaining.TotalMilliseconds))); }
        catch (AggregateException) { return true; } // Take propagates the original error.
    }

    internal bool Ready(ResourceEntry entry, TimeSpan remaining) =>
        Find(entry) is not { } lane || Ready(lane.Work, remaining);

    internal Task Draining()
    {
        foreach (var lane in lanes)
            if (lane.Work != null && lane.Subscribers.Count == 0) return lane.Work;
        return null;
    }

    internal bool WaitForDiscard(TimeSpan remaining) => Draining() is not { } work || Ready(work, remaining);

    internal ResourcePayload Take(ResourceEntry entry) => Find(entry)?.Take();

    internal void Unsubscribe(ResourceGroupPreload owner)
    {
        foreach (var lane in lanes)
            if (lane.Subscribers.Remove(owner) && lane.Subscribers.Count == 0) lane.Discard();
    }

    internal void Drain(IResourcePackage package)
    {
        foreach (var lane in lanes)
            if (lane.Entry?.Package == package) lane.Take()?.Dispose();
    }

    public void Dispose()
    {
        foreach (var lane in lanes)
        {
            if (lane.Work != null) lane.Take()?.Dispose();
            lane.Buffers.Dispose();
        }
    }
}
