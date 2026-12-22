using System.Diagnostics;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Resources.Loading;

/// <summary>Relative priority between resource preloads sharing one application thread.</summary>
public enum ResourceLoadPriority { Background = -1, Normal = 0, High = 1 }

// The root manager and its views share foreground time. Worker slots and byte limits stay per manager.
internal sealed class ResourcePreloadFrame
{
    private readonly List<ResourceGroupPreload> pending = [];
    private TimeSpan spent;
    private bool advancing;
    private TaskCompletionSource<bool> nextFrame;
    private long sequence, lastHigh, lastNormal;
    internal TimeSpan Budget { get; private set; } = TimeSpan.MaxValue;
    internal bool Exhausted => spent >= Budget;
    private GraphicsMemoryPressure device, host;
    private bool trimPending;
    internal GraphicsMemoryPressure Pressure => device > host ? device : host;
    internal bool Constrained => Pressure != GraphicsMemoryPressure.Normal;
    internal bool Paused(ResourceLoadPriority priority) =>
        priority == ResourceLoadPriority.Background && Pressure == GraphicsMemoryPressure.OverBudget;

    internal void SetPressure(GraphicsMemoryPressure value, bool fromDevice)
    {
        if (value is < GraphicsMemoryPressure.Normal or > GraphicsMemoryPressure.OverBudget)
            throw new ArgumentOutOfRangeException(nameof(value));
        var previous = Pressure;
        if (fromDevice) device = value;
        else host = value;
        if (previous == Pressure) return;
        if (Constrained) ResourceManager.TrimIdleDecodeBuffers();
        if (Pressure == GraphicsMemoryPressure.OverBudget)
        {
            // A loader may signal pressure during publication. Wait until the scheduler is consistent.
            trimPending = true;
            if (!advancing) TrimBackground();
        }
        Wake();
    }

    private void TrimBackground()
    {
        trimPending = false;
        foreach (var group in pending)
            if (Paused(group.Priority)) group.DiscardLookahead();
    }

    internal void SetBudget(TimeSpan budget)
    {
        if (budget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(budget));
        Budget = budget;
        if (!Exhausted) Wake();
    }

    internal Task WaitForFrame() => (nextFrame ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    internal void BeginFrame()
    {
        if (Pressure == GraphicsMemoryPressure.OverBudget) ResourceManager.TrimIdleDecodeBuffers();
        spent = TimeSpan.Zero;
        Wake();
    }

    private void Wake()
    {
        var completion = nextFrame;
        nextFrame = null;
        completion?.TrySetResult(true);
    }

    // Loop callbacks are FIFO. A later urgent request in the same batch needs to enter
    // the queue before an earlier background callback can consume the entire frame.
    internal long Submit(ResourceLoadPriority priority)
    {
        long id = ++sequence;
        if (priority == ResourceLoadPriority.High) lastHigh = id;
        if (priority == ResourceLoadPriority.Normal) lastNormal = id;
        return id;
    }

    internal bool Overtaken(ResourceLoadPriority priority, long id) =>
        priority < ResourceLoadPriority.High && lastHigh > id ||
        priority == ResourceLoadPriority.Background && lastNormal > id;

    internal void Add(ResourceGroupPreload group)
    {
        int index = pending.Count;
        while (index > 0 && pending[index - 1].Priority < group.Priority) index--;
        pending.Insert(index, group);
    }

    internal void Remove(ResourceGroupPreload group) => pending.Remove(group);

    internal bool Advance(ResourceGroupPreload caller, TimeSpan budget)
    {
        if (advancing || Exhausted || Paused(caller.Priority)) return false;
        var available = Budget - spent;
        if (budget > available) budget = available;
        long start = Stopwatch.GetTimestamp();
        advancing = true;
        try
        {
            // Each zero-budget step publishes at most one entry across all participants.
            // A higher-priority worker still waiting for I/O leaves the owner free for ready work.
            while (AdvanceHigher(caller))
                if (BclCompat.GetElapsedTime(start) >= budget) return false;
            if (Paused(caller.Priority)) return false;

            // Check again after a single ready entry if an urgent read is still outstanding.
            bool urgentRead = pending.Count != 0 && pending[0].Priority > caller.Priority;
            var remaining = urgentRead ? TimeSpan.Zero : budget - BclCompat.GetElapsedTime(start);
            bool done = caller.AdvanceCore(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
            if (done) Remove(caller);
            return done;
        }
        finally
        {
            advancing = false;
            if (trimPending) TrimBackground();
            spent += BclCompat.GetElapsedTime(start);
        }
    }

    private bool AdvanceHigher(ResourceGroupPreload caller)
    {
        for (int i = 0; i < pending.Count; i++)
        {
            var group = pending[i];
            if (group.Priority <= caller.Priority) break;
            if (group.Cancellation.IsCancellationRequested) continue;
            int before = group.LoadedCount;
            try
            {
                bool done = group.AdvanceCore(TimeSpan.Zero);
                if (!done && group.LoadedCount == before) continue;
                Remove(group);
                if (!done) Add(group);
                return true;
            }
            catch (Exception error)
            {
                // Report the failure to the group that owns it, never to this caller.
                Remove(group);
                group.Fail(error);
                return true;
            }
        }
        return false;
    }
}
