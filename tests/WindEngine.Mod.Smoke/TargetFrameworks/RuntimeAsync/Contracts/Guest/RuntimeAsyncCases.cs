using System.Runtime.CompilerServices;
using WindEngine.Mod;

public static class RuntimeAsyncCases
{
    private static TaskCompletionSource ready = null!;
    private static TaskCompletionSource<int> source = null!;
    private static Task<int> work = null!;
    private static Task canceledWork = null!;
    private static InvalidOperationException marker = null!;
    private static CancellationToken token;
    private static Action? continuation;
    private static ManualGate firstGate = null!;
    private static ManualGate secondGate = null!;
    private static int phase;
    private static int trace;

    [ModCallback("runtime-async.begin")]
    public static int Begin(int scenario)
    {
        var mode = (Scenario)scenario;
        trace = 0;
        phase = 0;
        continuation = null;
        ready = new TaskCompletionSource();
        source = new TaskCompletionSource<int>();
        marker = new InvalidOperationException("fixture fault");
        if (mode is Scenario.Cancellation or Scenario.CancelingCleanup)
        {
            using var cancellation = new CancellationTokenSource();
            token = cancellation.Token;
            cancellation.Cancel();
        }

        if (mode == Scenario.Cancellation)
        {
            canceledWork = AwaitCancellation();
            return trace * 10 + (canceledWork.IsCompleted ? 1 : 0);
        }

        if (mode is Scenario.CallbackIdentity or Scenario.SuccessfulCleanup or Scenario.CancelingCleanup)
        {
            firstGate = new ManualGate();
            secondGate = new ManualGate(mode == Scenario.CancelingCleanup);
        }

        work = mode switch
        {
            Scenario.NestedValueTasks => NestedValueTasks(),
            Scenario.FiltersAndFinally => FiltersAndFinally(),
            Scenario.AsynchronousFault => AsynchronousFault(),
            Scenario.SynchronousSuccess => SynchronousSuccess(),
            Scenario.SynchronousFault => SynchronousFault(true),
            Scenario.SafeAwaiter => AwaitSafe(),
            Scenario.CriticalAwaiter => AwaitCritical(),
            Scenario.PendingValueTask => PendingValueTask(),
            Scenario.CallbackIdentity => CallbackIdentity(),
            Scenario.CompletedIdentity => CompletedIdentity(),
            Scenario.SuccessfulCleanup or Scenario.CancelingCleanup => CleanupAfterFailure(),
            Scenario.SharedSource => SharedSource(),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        return trace * 10 + (work.IsCompleted ? 1 : 0);
    }

    [ModCallback("runtime-async.complete")]
    public static void Complete(int scenario)
    {
        phase++;
        switch ((Scenario)scenario)
        {
            case Scenario.NestedValueTasks:
                source.SetResult(17);
                ready.SetResult();
                break;
            case Scenario.FiltersAndFinally:
            case Scenario.AsynchronousFault:
                source.SetException(marker);
                break;
            case Scenario.Cancellation:
                ready.SetCanceled(token);
                break;
            case Scenario.SafeAwaiter:
            case Scenario.CriticalAwaiter:
                var resume = continuation ?? throw new InvalidOperationException("Awaiter did not register a continuation.");
                continuation = null;
                resume();
                break;
            case Scenario.PendingValueTask:
            case Scenario.SharedSource:
                source.SetResult(17);
                break;
            case Scenario.CallbackIdentity:
                if (phase == 1)
                {
                    firstGate.Resume();
                }
                else
                {
                    var first = firstGate.Callback;
                    var second = secondGate.Callback;
                    if (!ReferenceEquals(first, second) || !ReferenceEquals(first.Target, work) || !ReferenceEquals(second.Target, work))
                    {
                        throw new InvalidOperationException("Expected both awaiters to receive the same callback targeting their task.");
                    }

                    secondGate.Resume();
                }
                break;
            case Scenario.SuccessfulCleanup:
            case Scenario.CancelingCleanup:
                if (phase == 1)
                {
                    source.SetException(marker);
                }
                else if (phase == 2)
                {
                    firstGate.Resume();
                }
                else
                {
                    secondGate.Resume();
                }
                break;
        }
    }

    [ModCallback("runtime-async.observe")]
    public static string Observe(int scenario)
    {
        int value = 0;
        switch ((Scenario)scenario)
        {
            case Scenario.Cancellation:
            case Scenario.CancelingCleanup:
                Task task = (Scenario)scenario == Scenario.Cancellation ? canceledWork : work;
                try { task.GetAwaiter().GetResult(); }
                catch (OperationCanceledException error) when (error.CancellationToken == token && task.IsCanceled)
                {
                    return $"{trace}:{value}";
                }
                throw new InvalidOperationException("Expected the canceled task to preserve the token.");
            case Scenario.AsynchronousFault:
            case Scenario.SynchronousFault:
            case Scenario.SuccessfulCleanup:
                try { _ = work.GetAwaiter().GetResult(); }
                catch (InvalidOperationException error) when (ReferenceEquals(error, marker) && work.IsFaulted)
                {
                    return $"{trace}:{value}";
                }
                throw new InvalidOperationException("Expected the faulted task to preserve the exception object.");
            default:
                value = work.GetAwaiter().GetResult();
                return $"{trace}:{value}";
        }
    }

    [ModCallback("runtime-async.depth")]
    public static int Depth(int probe, int count)
    {
        var task = (DepthProbe)probe switch
        {
            DepthProbe.Recursion => RecursiveDepth(count),
            DepthProbe.InlineContinuation => InlineDepth(count),
            _ => throw new ArgumentOutOfRangeException(nameof(probe))
        };
        return task.GetAwaiter().GetResult();
    }

    private static async Task<int> NestedValueTasks()
    {
        Mark(1);
        var carried = await CarryThroughAwait(new Carry<int>(9, 3)).ConfigureAwait(false);
        Mark(6);
        return carried.Payload + carried.Sum + await Task.FromResult(5).ConfigureAwait(false);
    }

    private static async ValueTask<Carry<T>> CarryThroughAwait<T>(Carry<T> seed)
    {
        var local = seed;
        Mark(2);
        await Pause();
        Mark(4);
        var amount = await new ValueTask<int>(source.Task).ConfigureAwait(false);
        Mark(5);
        return new Carry<T>(local.Payload, local.Sum + amount);
    }

    private static async ValueTask Pause()
    {
        Mark(3);
        await new ValueTask(ready.Task).ConfigureAwait(false);
        await Task.Yield();
    }

    private static async Task<int> FiltersAndFinally()
    {
        try
        {
            try { throw marker; }
            catch (InvalidOperationException error) when (Filter(error, 1, true)) { Mark(2); }
            finally { Mark(3); }

            try { return await source.Task; }
            catch (InvalidOperationException error) when (Filter(error, 4, false)) { return -1; }
            catch (InvalidOperationException error) when (Filter(error, 5, true)) { Mark(6); return 31; }
            finally { Mark(7); }
        }
        finally { Mark(8); }
    }

    private static async Task<int> AsynchronousFault()
    {
        Mark(1);
        try { return await source.Task.ConfigureAwait(false); }
        finally { Mark(2); }
    }

    private static async Task AwaitCancellation()
    {
        Mark(1);
        try { await ready.Task; }
        finally { Mark(2); }
    }

    private static async Task<int> SynchronousSuccess()
    {
        Mark(1);
        await Task.CompletedTask.ConfigureAwait(false);
        var value = await new ValueTask<int>(21);
        Mark(2);
        return value;
    }

    private static async Task<int> SynchronousFault(bool fail)
    {
        Mark(1);
        try
        {
            if (fail)
            {
                throw marker;
            }
            return await source.Task;
        }
        finally { Mark(2); }
    }

    private static async Task<int> AwaitSafe()
    {
        Mark(1);
        var value = await new SafeAwaiter(29);
        Mark(3);
        return value;
    }

    private static async Task<int> AwaitCritical()
    {
        Mark(1);
        var value = await new CriticalAwaiter();
        Mark(5);
        return value;
    }

    private static async Task<int> PendingValueTask()
    {
        Mark(1);
        var value = await new ValueTask<int>(source.Task);
        Mark(2);
        return value * 2;
    }

    private static async Task<int> CallbackIdentity()
    {
        Mark(1);
        await firstGate;
        Mark(2);
        await secondGate;
        Mark(3);
        return 37;
    }

    private static Task<int> CompletedIdentity()
    {
        var cached = Task.FromResult(5);
        var completed = CachedTask();
        if (!ReferenceEquals(CompletedTask(), Task.CompletedTask) || !ReferenceEquals(completed, cached) ||
            !ReferenceEquals(CompletedValueTask().AsTask(), Task.CompletedTask) || !ReferenceEquals(CachedValueTask().AsTask(), cached))
        {
            throw new InvalidOperationException("Expected synchronously completed Task and ValueTask to reuse the CLR task caches.");
        }

        Mark(1);
        return completed;
    }

    private static async Task CompletedTask() => await Task.CompletedTask;
    private static async Task<int> CachedTask() => await Task.FromResult(5);
    private static async ValueTask CompletedValueTask() => await default(ValueTask);
    private static async ValueTask<int> CachedValueTask() => await new ValueTask<int>(5);

    private static async Task<int> CleanupAfterFailure()
    {
        Mark(1);
        try
        {
            try { return await source.Task; }
            catch (InvalidOperationException error) when (Filter(error, 2, true))
            {
                Mark(3);
                await firstGate;
                Mark(4);
                throw;
            }
        }
        finally
        {
            Mark(5);
            await secondGate;
            Mark(6);
        }
    }

    private static async Task<int> SharedSource()
    {
        Mark(1);
        var left = ReadSharedSource(2);
        var right = ReadSharedSource(3);
        var result = await left + await right;
        Mark(2);
        return result;
    }

    private static async Task<int> ReadSharedSource(int offset) => (await source.Task) + offset;

    private static async Task<int> RecursiveDepth(int remaining)
    {
        if (remaining == 0)
        {
            return 0;
        }

        return (await RecursiveDepth(remaining - 1)) + 1;
    }

    private static async Task<int> InlineDepth(int count)
    {
        int result = 0;
        for (int iteration = 0; iteration < count; iteration++)
        {
            result += await new InlineAwaiter();
        }

        return result;
    }

    private static void Mark(int digit) => trace = trace * 10 + digit;

    private static bool Filter(Exception error, int digit, bool accept)
    {
        Mark(digit);
        return accept && ReferenceEquals(error, marker);
    }

    private readonly struct Carry<T>(T payload, int sum)
    {
        internal readonly T Payload = payload;
        internal readonly int Sum = sum;
    }

    private struct SafeAwaiter(int value) : INotifyCompletion
    {
        public SafeAwaiter GetAwaiter() => this;
        public bool IsCompleted => false;
        public int GetResult() => value;

        void INotifyCompletion.OnCompleted(Action resume)
        {
            value = 100;
            Mark(2);
            continuation = resume;
        }
    }

    private sealed class CriticalAwaiter : ICriticalNotifyCompletion
    {
        public CriticalAwaiter GetAwaiter() => this;
        public bool IsCompleted => false;
        public int GetResult() => 41;

        void INotifyCompletion.OnCompleted(Action resume) => throw new InvalidOperationException("Expected UnsafeOnCompleted.");

        void ICriticalNotifyCompletion.UnsafeOnCompleted(Action resume)
        {
            Mark(4);
            continuation = resume;
        }
    }

    private sealed class ManualGate(bool cancel = false) : INotifyCompletion
    {
        private readonly TaskCompletionSource<Action> registered = new();

        internal Action Callback => registered.Task.GetAwaiter().GetResult();
        internal void Resume() => Callback();

        public ManualGate GetAwaiter() => this;
        public bool IsCompleted => false;
        public void GetResult()
        {
            if (cancel)
            {
                token.ThrowIfCancellationRequested();
            }
        }

        void INotifyCompletion.OnCompleted(Action resume) => registered.SetResult(resume);
    }

    private readonly struct InlineAwaiter : ICriticalNotifyCompletion
    {
        public InlineAwaiter GetAwaiter() => this;
        public bool IsCompleted => false;
        public int GetResult() => 1;

        void INotifyCompletion.OnCompleted(Action resume) => throw new InvalidOperationException("Expected UnsafeOnCompleted.");
        void ICriticalNotifyCompletion.UnsafeOnCompleted(Action resume) => resume();
    }
}
