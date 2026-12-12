namespace WindEngine.Resources.Loading;

// Only the owner thread changes jobs and subscriptions. Workers only read bytes.
internal sealed class ResourcePreloadScheduler
{
    private const long ConcurrentBytes = 64L << 20;
    private readonly Lane[] lanes = [new(), new()];

    private sealed class Lane
    {
        internal readonly HashSet<ResourceGroupPreload> Subscribers = [];
        internal ResourceEntry Entry;
        internal Task<ResourcePayload> Work;
        internal ResourcePreparation Plan;

        internal void Reset()
        {
            Work = null;
            Entry = null;
            Plan = null;
            Subscribers.Clear();
        }

        internal void Discard()
        {
            Entry.Preparation = null;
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
    internal bool Schedule(ResourceGroupPreload owner, ResourceEntry entry, IResourcePreparer preparer)
    {
        if (entry.Asset != null || preparer == null) return true;
        if (Find(entry) is { } shared)
        {
            shared.Subscribers.Add(owner);
            return true;
        }

        long reserved = 0;
        Lane free = null;
        foreach (var lane in lanes)
        {
            if (lane.Subscribers.Count == 0 && lane.Work is { IsCompleted: true }) lane.Reset();
            if (lane.Work == null) free ??= lane;
            else reserved += lane.Plan.WorkerBytes;
        }
        if (free == null) return false;
        var plan = entry.Preparation ??= preparer.Plan(entry.Package, entry.Descriptor);
        if (plan is not { WorkerBytes: > 0 }) return true;
        if (reserved != 0 && reserved + plan.WorkerBytes > ConcurrentBytes) return false;
        free.Entry = entry;
        free.Subscribers.Add(owner);
        free.Plan = plan;
        free.Work = Task.Run(plan.Read);
        return true;
    }

    internal Task Pending(ResourceEntry entry) => Find(entry)?.Work;

    internal static bool Ready(Task work, TimeSpan remaining)
    {
        if (work.IsCompleted) return true;
        if (remaining <= TimeSpan.Zero) return false;
        try { return work.Wait((int)Math.Min(int.MaxValue, Math.Ceiling(remaining.TotalMilliseconds))); }
        catch (AggregateException) { return true; } // Take propagates the original error.
    }

    // Never block a zero-budget pump on storage simply because both slots are occupied.
    // Completed work owned by a paused group cannot prevent another group making progress.
    internal Task Busy()
    {
        foreach (var lane in lanes)
            if (lane.Work != null && lane.Subscribers.Count == 0) return lane.Work;
        foreach (var lane in lanes)
            if (lane.Work is { IsCompleted: false }) return lane.Work;
        return null;
    }

    internal ResourcePayload Take(ResourceEntry entry) => Find(entry)?.Work.GetAwaiter().GetResult();

    // Publish once on the owner thread, including failures during upload. A slower subscriber
    // keeps its own pin even if the first group releases immediately after Advance.
    internal void Complete(ResourceEntry entry, ResourceGroupPreload caller, Exception failure)
    {
        if (Find(entry) is not { } lane) return;
        foreach (var group in lane.Subscribers)
        {
            if (group == caller) continue;
            if (failure != null) group.Fail(failure);
            else group.Pin(entry);
        }
        lane.Reset();
    }

    internal void Unsubscribe(ResourceGroupPreload owner)
    {
        foreach (var lane in lanes)
            if (lane.Subscribers.Remove(owner) && lane.Subscribers.Count == 0) lane.Discard();
    }

    internal void Drain(IResourcePackage package)
    {
        foreach (var lane in lanes)
        {
            if (lane.Entry?.Package != package) continue;
            // Unmount requires every subscriber to have detached. Wait for the discard
            // continuation, not just the read, before retiring the package's decoder.
            try { lane.Work.GetAwaiter().GetResult(); }
            finally { lane.Reset(); }
        }
    }
}
