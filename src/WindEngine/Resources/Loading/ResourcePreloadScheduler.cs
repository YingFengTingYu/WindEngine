namespace WindEngine.Resources.Loading;

/// <summary>Per-manager worker reservations, including results waiting for publication or cancellation cleanup.</summary>
public readonly record struct ResourcePreparationStatus(long BudgetBytes, long ReservedBytes, long PeakReservedBytes,
    int PendingCount, int PeakPendingCount, long StartedCount, long OversizedCount);

// Only the owner thread changes jobs and subscriptions. Workers only read bytes.
internal sealed class ResourcePreloadScheduler
{
    internal ResourcePreloadFrame Frame { get; set; } = new();
    internal long BudgetBytes { get; set; } = 64L << 20;
    private readonly Lane[] lanes = [new(), new()];
    private long peakBytes, started, oversized;
    private int peakCount;
    internal ResourceDiagnosticsLevel Level { get; private set; }

    internal void SetLevel(ResourceDiagnosticsLevel level)
    {
        Level = level;
        started = oversized = 0;
        var current = Capture();
        peakBytes = level == ResourceDiagnosticsLevel.Off ? 0 : current.ReservedBytes;
        peakCount = level == ResourceDiagnosticsLevel.Off ? 0 : current.PendingCount;
        foreach (var lane in lanes) lane.IncludeRead = false;
    }

    internal ResourcePreparationStatus Capture()
    {
        long reserved = 0;
        int pending = 0;
        foreach (var lane in lanes)
        {
            if (lane.Work == null || lane.Subscribers.Count == 0 && lane.Work.IsCompleted) continue;
            reserved += lane.Plan.WorkerBytes;
            pending++;
        }
        return new(BudgetBytes, reserved, peakBytes, pending, peakCount, started, oversized);
    }

    private sealed class Lane
    {
        internal readonly HashSet<ResourceGroupPreload> Subscribers = [];
        internal ResourceEntry Entry;
        internal Task<ResourcePayload> Work;
        internal ResourcePreparation Plan;
        internal TimeSpan ReadTime;
        internal volatile bool IncludeRead;

        internal ResourcePayload Read()
        {
            if (!IncludeRead) return Plan.Read();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            try { return Plan.Read(); }
            finally { if (IncludeRead) ReadTime = BclCompat.GetElapsedTime(start); }
        }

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
        if (preparer == null) return true;
        if (Find(entry) is { } shared)
        {
            shared.Subscribers.Add(owner);
            return true;
        }

        long reserved = 0;
        int pending = 0;
        Lane free = null;
        foreach (var lane in lanes)
        {
            if (lane.Subscribers.Count == 0 && lane.Work is { IsCompleted: true }) lane.Reset();
            if (lane.Work == null) free ??= lane;
            else
            {
                pending++;
                reserved += lane.Plan.WorkerBytes;
            }
        }
        if (free == null || Frame.Constrained && pending != 0) return false;
        var plan = entry.Preparation ??= preparer.Plan(entry.Package, entry.Descriptor);
        if (plan is not { WorkerBytes: > 0 }) return true;
        if (reserved != 0 && plan.WorkerBytes > BudgetBytes - reserved) return false;
        free.Entry = entry;
        free.Subscribers.Add(owner);
        free.Plan = plan;
        free.IncludeRead = Level != ResourceDiagnosticsLevel.Off;
        free.Work = Level == ResourceDiagnosticsLevel.Detailed ? Task.Run(free.Read) : Task.Run(plan.Read);
        if (free.IncludeRead)
        {
            started++;
            if (plan.WorkerBytes > BudgetBytes) oversized++;
            peakBytes = Math.Max(peakBytes, reserved + plan.WorkerBytes);
            peakCount = Math.Max(peakCount, pending + 1);
        }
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

    internal ResourcePayload Take(ResourceEntry entry)
    {
        var lane = Find(entry);
        if (lane == null) return null;
        try { return lane.Work.GetAwaiter().GetResult(); }
        finally
        {
            // A completed task publishes its worker's elapsed time, including faulted reads.
            if (lane.IncludeRead && entry.Statistics is { } stats)
            {
                stats.BackgroundReadCount++;
                if (Level == ResourceDiagnosticsLevel.Detailed) stats.TotalBackgroundReadTime += lane.ReadTime;
            }
        }
    }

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
