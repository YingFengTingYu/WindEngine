using System.Collections;
using System.Runtime.CompilerServices;
using WindEngine.Mod;

public static class CombinatorCases
{
    private enum Mark : ushort { One = 1, Two = 2 }
    private struct Score { public Mark Mark; public int Value; }
    private sealed class GuestFailure(string message) : Exception(message);

    [ModCallback("task.combinators")]
    public static int Run(int mode) => mode switch
    {
        0 => Completed(),
        1 => AllResults(),
        2 => FirstCompletion(),
        3 => Faults(),
        4 => Cancellation(),
        5 => Validation(),
        6 => InputCopies(),
        7 => PendingJoins(),
        8 => WaitingForMissingProducer(),
        9 => EndlessCombinations(),
        10 => AsyncSourceJoins(),
        11 => FaultTraces(),
        12 => CopyingCollections(),
        13 => DetachRepeatedLoser(),
        14 => DeepJoinChain(),
        15 => Task.WhenAll(EndlessInputs()).GetAwaiter().GetResult().Length,
        16 => DeepSourceChain(),
        _ => 0
    };

    private static int Completed()
    {
        int seen = 0;
        var one = Task.FromResult(1);
        var two = Task.FromResult(2);
        if (ReferenceEquals(Task.WhenAll(Array.Empty<Task>()), Task.CompletedTask))
        {
            seen |= 1;
        }

        if (ReferenceEquals(Task.WhenAll(new Task[] { one }), one))
        {
            seen |= 2;
        }

        if (Task.WhenAll(Array.Empty<Task<int>>()).Result.Length == 0)
        {
            seen |= 4;
        }

        if (Task.WhenAll(one, two).Result[1] == 2)
        {
            seen |= 8;
        }

        if (ReferenceEquals(Task.WhenAny(new[] { one }).Result, one))
        {
            seen |= 16;
        }

        if (ReferenceEquals(Task.WhenAny((Task)two, one).Result, two))
        {
            seen |= 32;
        }

        return seen;
    }

    private static int AllResults()
    {
        int seen = 0;
        var first = AsyncTaskMethodBuilder<Score>.Create();
        var second = AsyncTaskMethodBuilder<Score>.Create();
        var task = Task.WhenAll(new[] { first.Task, second.Task, first.Task });
        if (!task.IsCompleted)
        {
            seen |= 1;
        }

        var score = new Score { Value = 20, Mark = Mark.Two };
        second.SetResult(score);
        if (!task.IsCompleted)
        {
            seen |= 2;
        }

        score.Value = 10;
        score.Mark = Mark.One;
        first.SetResult(score);
        score.Value = -1;
        if (task.IsCompletedSuccessfully && task.Status == TaskStatus.RanToCompletion)
        {
            seen |= 4;
        }

        var values = task.Result;
        if (values.Length == 3 && values[0].Value == 10 && values[0].Mark == Mark.One &&
            values[1].Value == 20 && values[1].Mark == Mark.Two && values[2].Value == 10)
        {
            seen |= 8;
        }

        values[0].Value = 42;
        if (values[2].Value == 10 && first.Task.Result.Value == 10)
        {
            seen |= 16;
        }

        if (ReferenceEquals(task.GetAwaiter().GetResult(), values) && values[0].Value == 42)
        {
            seen |= 32;
        }

        return seen;
    }

    private static int FirstCompletion()
    {
        int seen = 0;
        var first = AsyncTaskMethodBuilder<int>.Create();
        var second = AsyncTaskMethodBuilder<int>.Create();
        var race = Task.WhenAny(first.Task, second.Task);
        var duplicateRace = Task.WhenAny(new[] { first.Task, first.Task, second.Task });
        if (!race.IsCompleted && !duplicateRace.IsCompleted)
        {
            seen |= 1;
        }

        var error = new GuestFailure("second");
        second.SetException(error);
        if (race.IsCompletedSuccessfully && ReferenceEquals(race.Result, second.Task) && race.Result.IsFaulted)
        {
            seen |= 2;
        }

        if (duplicateRace.IsCompletedSuccessfully && ReferenceEquals(duplicateRace.Result, second.Task))
        {
            seen |= 4;
        }

        if (!first.Task.IsCompleted)
        {
            seen |= 8;
        }

        if (ReferenceEquals(Task.WhenAny(first.Task, second.Task).Result, second.Task))
        {
            seen |= 16;
        }

        first.SetResult(10);
        if (ReferenceEquals(Task.WhenAny(new[] { first.Task, second.Task, first.Task }).Result, first.Task))
        {
            seen |= 32;
        }

        return seen;
    }

    private static int Faults()
    {
        int seen = 0;
        var first = AsyncTaskMethodBuilder<int>.Create();
        var second = AsyncTaskMethodBuilder<int>.Create();
        var last = AsyncTaskMethodBuilder<int>.Create();
        var typed = Task.WhenAll(new[] { first.Task, second.Task, last.Task, second.Task });
        var untyped = Task.WhenAll(new Task[] { first.Task, second.Task, last.Task, second.Task });
        var a = new GuestFailure("first input");
        var b = new GuestFailure("first completion");
        second.SetException(b);
        first.SetException(a);
        if (!typed.IsCompleted && !untyped.IsCompleted)
        {
            seen |= 1;
        }

        last.SetResult(0);
        if (typed.IsFaulted && untyped.IsFaulted)
        {
            seen |= 2;
        }

        var genericErrors = typed.Exception!.InnerExceptions;
        var looseErrors = untyped.Exception!.InnerExceptions;
        if (genericErrors.Count == 3 && ReferenceEquals(genericErrors[0], a) &&
            ReferenceEquals(genericErrors[1], b) && ReferenceEquals(genericErrors[2], b))
        {
            seen |= 4;
        }

        if (looseErrors.Count == 3 && ReferenceEquals(looseErrors[0], b) &&
                    ReferenceEquals(looseErrors[1], b) && ReferenceEquals(looseErrors[2], a))
        {
            seen |= 8;
        }

        try { _ = typed.GetAwaiter().GetResult(); }
        catch (GuestFailure caught) when (ReferenceEquals(caught, a)) { seen |= 16; }
        try { untyped.Wait(); }
        catch (AggregateException caught) when (caught.InnerExceptions.Count == 3 && ReferenceEquals(caught.InnerException, b))
        {
            var nested = Task.WhenAll(new Task[] { untyped, typed }).Exception!.InnerExceptions;
            if (nested.Count == 6 && ReferenceEquals(nested[0], b) && ReferenceEquals(nested[3], a))
            {
                seen |= 32;
            }
        }
        return seen;
    }

    private static int Cancellation()
    {
        int seen = 0;
        var token = new CancellationToken(true);
        var canceled = Task.FromCanceled<int>(token);
        var success = Task.FromResult(5);
        var fault = Task.FromException<int>(new OperationCanceledException());
        var all = Task.WhenAll(new[] { canceled, success });
        if (all.IsCanceled && all.Status == TaskStatus.Canceled && all.Exception == null)
        {
            seen |= 1;
        }

        try { _ = all.GetAwaiter().GetResult(); }
        catch (TaskCanceledException error) when (error.CancellationToken == token && ReferenceEquals(error.Task, all)) { seen |= 2; }
        try { _ = all.Result; }
        catch (AggregateException error) when (error.InnerException is TaskCanceledException canceledError &&
            canceledError.CancellationToken == token && ReferenceEquals(canceledError.Task, all))
        { seen |= 4; }
        var mixed = Task.WhenAll(new Task[] { canceled, fault, success });
        if (mixed.IsFaulted && !mixed.IsCanceled && mixed.Exception!.InnerExceptions.Count == 1 &&
            ReferenceEquals(mixed.Exception.InnerException, fault.Exception!.InnerException))
        {
            seen |= 8;
        }

        var race = Task.WhenAny(canceled, success);
        if (race.IsCompletedSuccessfully && ReferenceEquals(race.Result, canceled))
        {
            seen |= 16;
        }

        var first = AsyncTaskMethodBuilder<int>.Create();
        var second = AsyncTaskMethodBuilder<int>.Create();
        var firstCancellation = new OperationCanceledException();
        var secondCancellation = new OperationCanceledException(token);
        var generic = Task.WhenAll(first.Task, second.Task);
        var untyped = Task.WhenAll(new Task[] { first.Task, second.Task });
        second.SetException(secondCancellation);
        first.SetException(firstCancellation);
        try { _ = generic.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (ReferenceEquals(error, firstCancellation))
        {
            try { untyped.GetAwaiter().GetResult(); }
            catch (OperationCanceledException other) when (ReferenceEquals(other, secondCancellation)) { seen |= 32; }
        }
        return seen;
    }

    private static int Validation()
    {
        int seen = 0;
        try { Task.WhenAll((Task[])null!); }
        catch (ArgumentNullException error) when (error.ParamName == "tasks") { seen |= 1; }
        try { Task.WhenAny(default(ReadOnlySpan<Task>)); }
        catch (ArgumentException error) when (error.ParamName == "tasks") { seen |= 2; }
        try { Task.WhenAny(new Task[] { Task.CompletedTask, null! }); }
        catch (ArgumentNullException error) when (error.ParamName == "task2") { seen |= 4; }
        try { Task.WhenAny((Task)null!, Task.CompletedTask); }
        catch (ArgumentNullException error) when (error.ParamName == "task1") { seen |= 8; }
        var bad = new Sequence();
        try { Task.WhenAny((IEnumerable<Task<int>>)bad); }
        catch (ArgumentException error) when (error.ParamName == "tasks")
        {
            if (bad.Steps == 2 && bad.Disposed)
            {
                seen |= 16;
            }
        }
        var loose = new Sequence();
        try { Task.WhenAll((IEnumerable<Task>)loose); }
        catch (ArgumentException error) when (error.ParamName == "tasks")
        {
            if (loose.Steps == 3 && loose.Disposed)
            {
                seen |= 32;
            }
        }
        return seen;
    }

    private sealed class Sequence : IEnumerable<Task<int>>
    {
        public int Steps;
        public bool Disposed;
        public IEnumerator<Task<int>> GetEnumerator()
        {
            try
            {
                Steps++;
                yield return Task.FromResult(10);
                Steps++;
                yield return null!;
                Steps++;
                yield return Task.FromResult(20);
            }
            finally { Disposed = true; }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static int InputCopies()
    {
        int seen = 0;
        var left = AsyncTaskMethodBuilder<int>.Create();
        var right = AsyncTaskMethodBuilder<int>.Create();
        var unrelated = Task.FromResult(99);
        var array = new[] { unrelated, left.Task, right.Task };
        var span = new ReadOnlySpan<Task<int>>(array).Slice(1, 2);
        var all = Task.WhenAll(span);
        var race = Task.WhenAny(span);
        if (!all.IsCompleted && !race.IsCompleted)
        {
            seen |= 1;
        }

        array[1] = unrelated;
        array[2] = unrelated;
        right.SetResult(2);
        if (race.IsCompletedSuccessfully && ReferenceEquals(race.Result, right.Task))
        {
            seen |= 2;
        }

        if (!all.IsCompleted)
        {
            seen |= 4;
        }

        left.SetResult(1);
        if (all.Result[0] == 1 && all.Result[1] == 2)
        {
            seen |= 8;
        }

        IEnumerable<Task<int>> list = new List<Task<int>> { right.Task, left.Task };
        if (Collect(list).Result[0] == 2)
        {
            seen |= 16;
        }

        if (ReferenceEquals(Task.WhenAny(list).Result, right.Task))
        {
            seen |= 32;
        }

        return seen;
    }

    private static Task<T[]> Collect<T>(IEnumerable<Task<T>> tasks) => Task.WhenAll(tasks);

    private static int PendingJoins()
    {
        var builder = AsyncTaskMethodBuilder<int>.Create();
        var first = builder.Task;
        var second = YieldValue(30);
        var combined = ReadBoth(first, second);
        builder.SetResult(33);
        return combined.GetAwaiter().GetResult();
    }

    private static async Task<int> ReadBoth(Task<int> first, Task<int> second)
    {
        var any = await Task.WhenAny(first, second).ConfigureAwait(false);
        var all = await Task.WhenAll(first, second);
        return ReferenceEquals(any, first) || ReferenceEquals(any, second) ? all[0] + all[1] : 0;
    }

    private static async Task<int> YieldValue(int value)
    {
        await Task.Yield();
        return value;
    }

    private static int WaitingForMissingProducer()
    {
        var orphan = AsyncTaskMethodBuilder<int>.Create().Task;
        return Task.WhenAll(orphan, Task.FromResult(1)).Result[0];
    }

    private static int EndlessCombinations()
    {
        var orphan = AsyncTaskMethodBuilder<int>.Create().Task;
        var done = Task.FromResult(1);
        while (Task.WhenAny(orphan, done).IsCompletedSuccessfully) { }
        return 0;
    }

    private static int AsyncSourceJoins()
    {
        var first = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = Task.WhenAll(first.Task, second.Task);
        var any = Task.WhenAny(first.Task, second.Task);
        second.SetResult(20);
        if (!ReferenceEquals(any.GetAwaiter().GetResult(), second.Task) || all.IsCompleted)
        {
            return 0;
        }

        first.SetResult(10);
        var values = all.GetAwaiter().GetResult();
        return values[0] == 10 && values[1] == 20 ? 1 : 0;
    }

    private static int FaultTraces()
    {
        var original = new GuestFailure("shared");
        var first = CaptureFirst(original);
        var second = CaptureSecond(original);
        var firstJoin = Task.WhenAll(first, second);
        var secondJoin = Task.WhenAll(second, first);
        return AwaitTrace(firstJoin, original, nameof(ThrowFirst), nameof(ThrowSecond)) &&
            AwaitTrace(secondJoin, original, nameof(ThrowSecond), nameof(ThrowFirst)) ? 1 : 0;
    }

    private static Task<int> CaptureFirst(GuestFailure error)
    {
        try { ThrowFirst(error); }
        catch (GuestFailure caught) { return Task.FromException<int>(caught); }
        throw new InvalidOperationException();
    }

    private static Task<int> CaptureSecond(GuestFailure error)
    {
        try { ThrowSecond(error); }
        catch (GuestFailure caught) { return Task.FromException<int>(caught); }
        throw new InvalidOperationException();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowFirst(GuestFailure error) => throw error;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowSecond(GuestFailure error) => throw error;

    private static bool AwaitTrace(Task task, Exception original, string present, string absent)
    {
        try { task.GetAwaiter().GetResult(); }
        catch (GuestFailure caught)
        {
            var trace = caught.StackTrace;
            return ReferenceEquals(caught, original) && trace != null && trace.Contains(present) && !trace.Contains(absent);
        }
        return false;
    }

    private static int CopyingCollections()
    {
        var first = Task.FromResult(10);
        var second = Task.FromResult(20);
        var collection = new TaskCollection(first, second);
        var all = Task.WhenAll((IEnumerable<Task<int>>)collection);
        var any = Task.WhenAny((IEnumerable<Task<int>>)collection);
        return all.Result[0] == 10 && all.Result[1] == 20 && ReferenceEquals(any.Result, first) && collection.Copies == 2 ? 1 : 0;
    }

    private sealed class TaskCollection(Task<int> first, Task<int> second) : ICollection<Task<int>>
    {
        public int Copies;
        public int Count => 2;
        public bool IsReadOnly => true;
        public void CopyTo(Task<int>[] array, int index)
        {
            Copies++;
            array[index] = first;
            array[index + 1] = second;
        }
        public IEnumerator<Task<int>> GetEnumerator() => throw new InvalidOperationException("Expected CopyTo.");
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public bool Contains(Task<int> item) => ReferenceEquals(item, first) || ReferenceEquals(item, second);
        public void Add(Task<int> item) => throw new NotSupportedException();
        public bool Remove(Task<int> item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
    }

    private static int DetachRepeatedLoser()
    {
        var loser = AsyncTaskMethodBuilder<int>.Create().Task;
        for (int i = 0; i < 4200; i++)
        {
            var source = AsyncTaskMethodBuilder<int>.Create();
            var candidate = source.Task;
            var race = Task.WhenAny(loser, candidate);
            source.SetResult(i);
            if (!ReferenceEquals(race.Result, candidate))
            {
                return 0;
            }
        }
        return 1;
    }

    private static int DeepJoinChain()
    {
        var source = AsyncTaskMethodBuilder<int>.Create();
        Task chain = source.Task;
        for (int i = 0; i < 1800; i++)
        {
            chain = Task.WhenAll(new[] { chain, Task.CompletedTask });
        }

        source.SetResult(0);
        chain.Wait();
        return chain.IsCompletedSuccessfully ? 1 : 0;
    }

    private static IEnumerable<Task<int>> EndlessInputs()
    {
        var task = Task.FromResult(1);
        while (true)
        {
            yield return task;
        }
    }

    private static int DeepSourceChain()
    {
        var sources = new TaskCompletionSource<int>[256];
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i] = new TaskCompletionSource<int>();
        }

        for (int i = 1; i < sources.Length; i++)
        {
            _ = ForwardResult(sources[i - 1].Task, sources[i]);
        }

        sources[0].SetResult(0);
        return sources[^1].Task.GetAwaiter().GetResult() == sources.Length - 1 ? 1 : 0;
    }

    private static async Task ForwardResult(Task<int> source, TaskCompletionSource<int> destination)
    {
        destination.SetResult(await source + 1);
    }
}
