using WindEngine.Mod;

public static class CompletionCases
{
    [ThreadStatic]
    private static bool settingResult;

    [ModCallback("task.completion")]
    public static int Run(int mode) => mode switch
    {
        0 => Success(),
        1 => Faults(),
        2 => Cancellation(),
        3 => Options(),
        4 => CopyCompletion(),
        5 => ReentrantEnumeration(),
        6 => AwaitCompletion().GetAwaiter().GetResult(),
        7 => ArgumentValidation(),
        8 => NullResult(),
        9 => ContinuationOrder(false),
        10 => ContinuationOrder(true),
        11 => new TaskCompletionSource<int>().Task.Result,
        12 => ExhaustBudget(),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static int Success()
    {
        var ordinary = new TaskCompletionSource();
        var state = new object();
        var typed = new TaskCompletionSource<Counter>(state);
        Check(ordinary.Task.Status == TaskStatus.WaitingForActivation && !ordinary.Task.IsCompleted &&
            !ordinary.Task.IsCompletedSuccessfully && !ordinary.Task.IsFaulted && !ordinary.Task.IsCanceled &&
            ordinary.Task.AsyncState == null && ordinary.Task.Exception == null, "non-generic initial task");
        Check(typed.Task.Status == TaskStatus.WaitingForActivation && !typed.Task.IsCompleted &&
            typed.Task.Exception == null && ReferenceEquals(state, typed.Task.AsyncState), "generic initial task");
        Check(ReferenceEquals(ordinary.Task, ordinary.Task) && ReferenceEquals(typed.Task, typed.Task) &&
            !ReferenceEquals(ordinary.Task, typed.Task), "stable task identity");
        object generic = typed;
        Check(generic is TaskCompletionSource<Counter> && generic is not TaskCompletionSource<int>, "closed source identity");

        ordinary.SetResult();
        var counter = new Counter { Value = 12 };
        Check(typed.TrySetResult(counter), "first TrySetResult");
        counter.Value = 90;
        var result = typed.Task.Result;
        result.Value = 70;
        Check(typed.Task.Result.Value == 12 && typed.Task.GetAwaiter().GetResult().Value == 12, "copied struct result");
        ordinary.Task.Wait();
        Check(ordinary.Task.Status == TaskStatus.RanToCompletion && ordinary.Task.IsCompletedSuccessfully &&
            typed.Task.Status == TaskStatus.RanToCompletion && typed.Task.IsCompletedSuccessfully, "successful final states");
        Check(!ordinary.TrySetResult() && !ordinary.TrySetCanceled() && !ordinary.TrySetException(new Exception()) &&
            !typed.TrySetResult(default) && !typed.TrySetCanceled() && !typed.TrySetException(new Exception()), "repeat TrySet operations");
        ExpectInvalidOperation(() => ordinary.SetResult());
        ExpectInvalidOperation(() => ordinary.SetException(new Exception()));
        ExpectInvalidOperation(() => typed.SetResult(default));
        ExpectInvalidOperation(() => typed.SetCanceled());
        return typed.Task.Result.Value;
    }

    private static int Faults()
    {
        var first = new MarkerException("first");
        var second = new InvalidOperationException("second");
        var ordinary = new TaskCompletionSource();
        ordinary.SetException(new Exception[] { first, second });
        var errors = ordinary.Task.Exception.InnerExceptions;
        Check(errors.Count == 2 && ReferenceEquals(first, errors[0]) && ReferenceEquals(second, errors[1]), "aggregate ordering and identity");
        Check(ordinary.Task.Status == TaskStatus.Faulted && ordinary.Task.IsFaulted && ordinary.Task.IsCompleted &&
            !ordinary.Task.IsCanceled && !ordinary.Task.IsCompletedSuccessfully, "faulted final state");
        try { ordinary.Task.GetAwaiter().GetResult(); throw new Exception("Expected fault"); }
        catch (MarkerException error) when (ReferenceEquals(error, first)) { }
        try { ordinary.Task.Wait(); throw new Exception("Expected aggregate fault"); }
        catch (AggregateException error) when (error.InnerExceptions.Count == 2 && ReferenceEquals(error.InnerException, first)) { }
        Check(!ordinary.TrySetException(new List<Exception> { second }) && !ordinary.TrySetResult(), "fault remains terminal");

        var typed = new TaskCompletionSource<int>();
        var canceledException = new OperationCanceledException(new CancellationToken(true));
        Check(typed.TrySetException(canceledException), "first TrySetException");
        Check(typed.Task.IsFaulted && !typed.Task.IsCanceled && ReferenceEquals(typed.Task.Exception.InnerException, canceledException),
            "cancellation exception set as a fault");
        try { _ = typed.Task.Result; throw new Exception("Expected generic aggregate fault"); }
        catch (AggregateException error) when (ReferenceEquals(error.InnerException, canceledException)) { }
        return errors.Count;
    }

    private static int Cancellation()
    {
        var token = new CancellationToken(true);
        var ordinary = new TaskCompletionSource();
        ordinary.SetCanceled(token);
        Check(ordinary.Task.Status == TaskStatus.Canceled && ordinary.Task.IsCanceled && ordinary.Task.IsCompleted &&
            !ordinary.Task.IsFaulted && !ordinary.Task.IsCompletedSuccessfully && ordinary.Task.Exception == null, "canceled final state");
        try { ordinary.Task.GetAwaiter().GetResult(); throw new Exception("Expected await cancellation"); }
        catch (TaskCanceledException error) when (error.CancellationToken == token &&
            error.GetType() == typeof(TaskCanceledException) && ReferenceEquals(error.Task, ordinary.Task))
        { }
        try { ordinary.Task.Wait(); throw new Exception("Expected aggregate cancellation"); }
        catch (AggregateException error) when (error.InnerException is TaskCanceledException inner &&
            inner.CancellationToken == token && ReferenceEquals(inner.Task, ordinary.Task))
        { }
        Check(!ordinary.TrySetCanceled(token), "repeat TrySetCanceled");
        ExpectInvalidOperation(() => ordinary.SetCanceled());

        var typed = new TaskCompletionSource<int>();
        Check(typed.TrySetCanceled(CancellationToken.None), "default token can cancel completion source");
        Check(typed.Task.IsCanceled && !typed.TrySetResult(0), "generic canceled final state");
        try { _ = typed.Task.Result; throw new Exception("Expected generic aggregate cancellation"); }
        catch (AggregateException error) when (error.InnerException is TaskCanceledException inner &&
            inner.CancellationToken == CancellationToken.None && ReferenceEquals(inner.Task, typed.Task))
        { }
        return (int)typed.Task.Status;
    }

    private static int Options()
    {
        var state = new object();
        int accepted = 0;
        for (int i = 0; i <= 128; i++)
        {
            var options = (TaskCreationOptions)i;
            try
            {
                var ordinary = new TaskCompletionSource(state, options);
                var typed = new TaskCompletionSource<int>(options);
                Check(ReferenceEquals(ordinary.Task.AsyncState, state) && typed.Task.AsyncState == null &&
                    ordinary.Task.CreationOptions == options && typed.Task.CreationOptions == options, "creation options and state");
                accepted += i + 1;
            }
            catch (ArgumentOutOfRangeException error) when (error.ParamName == "creationOptions")
            {
                try { _ = new TaskCompletionSource<int>(state, options); throw new Exception("Generic options differ"); }
                catch (ArgumentOutOfRangeException generic) when (generic.ParamName == error.ParamName) { }
            }
        }
        var untypedWithState = new TaskCompletionSource(state);
        var typedWithState = new TaskCompletionSource<int>(state, TaskCreationOptions.RunContinuationsAsynchronously);
        typedWithState.SetResult(17);
        Check(ReferenceEquals(untypedWithState.Task.AsyncState, state) && ReferenceEquals(typedWithState.Task.AsyncState, state) &&
            typedWithState.Task.CreationOptions == TaskCreationOptions.RunContinuationsAsynchronously, "state and options after completion");
        var defaults = new TaskCompletionSource(Initial<TaskCreationOptions>());
        object boxed = defaults.Task.CreationOptions;
        Check(boxed is TaskCreationOptions && (TaskCreationOptions)boxed == TaskCreationOptions.None && boxed.ToString() == "None",
            "default and boxed options");
        return accepted;
    }

    private static T Initial<T>() => default;

    private static int CopyCompletion()
    {
        var marker = new MarkerException("copy fault");
        var source = new TaskCompletionSource<int>();
        source.SetException(new List<Exception> { marker, new Exception("other") });
        var ordinary = new TaskCompletionSource();
        ordinary.SetFromTask(source.Task);
        var typed = new TaskCompletionSource<int>();
        Check(typed.TrySetFromTask(Task.FromResult(34)) && typed.Task.Result == 34, "copy typed result");
        Check(ordinary.Task.IsFaulted && ordinary.Task.Exception.InnerExceptions.Count == 2 &&
            ReferenceEquals(ordinary.Task.Exception.InnerException, marker), "copy faults to non-generic task");
        var fromErrors = new TaskCompletionSource();
        fromErrors.SetException(ordinary.Task.Exception.InnerExceptions);
        Check(fromErrors.Task.Exception.InnerExceptions.Count == 2 &&
            ReferenceEquals(fromErrors.Task.Exception.InnerException, marker), "reassign aggregate exceptions");
        Check(!ordinary.TrySetFromTask(source.Task) && !typed.TrySetFromTask(source.Task), "repeat copy attempts");
        ExpectInvalidOperation(() => typed.SetFromTask(source.Task));
        var token = new CancellationToken(true);
        var canceled = new TaskCompletionSource<int>();
        canceled.SetFromTask(Task.FromCanceled<int>(token));
        Check(canceled.Task.IsCanceled, "copy canceled state");
        try { canceled.Task.GetAwaiter().GetResult(); throw new Exception("Expected copied cancellation"); }
        catch (TaskCanceledException error) when (error.CancellationToken == token && ReferenceEquals(error.Task, canceled.Task)) { }
        return typed.Task.Result;
    }

    private static IEnumerable<Exception> CompleteDuringEnumeration(TaskCompletionSource<int> source)
    {
        yield return new InvalidOperationException("before");
        source.SetResult(56);
        yield return new Exception("after");
    }

    private static int ReentrantEnumeration()
    {
        var source = new TaskCompletionSource<int>();
        Check(!source.TrySetException(CompleteDuringEnumeration(source)), "iterator completed its source");
        return source.Task.Result;
    }

    private static IEnumerable<Exception> UnboundedExceptions()
    {
        var error = new Exception();
        while (true)
        {
            yield return error;
        }
    }

    private static int ExhaustBudget()
    {
        var source = new TaskCompletionSource();
        source.SetException(UnboundedExceptions());
        return 0;
    }

    private static async Task<int> AwaitCompletion()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var value = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = AwaitSources(ready.Task, value.Task);
        Check(!consumer.IsCompleted, "await of pending source suspends");
        ready.SetResult();
        value.SetResult(78);
        return await consumer.ConfigureAwait(false);
    }

    private static async Task<int> AwaitSources(Task ready, Task<int> value)
    {
        await ready.ConfigureAwait(false);
        return await value;
    }

    private static int ContinuationOrder(bool asynchronous)
    {
        var options = asynchronous ? TaskCreationOptions.RunContinuationsAsynchronously : TaskCreationOptions.None;
        var awaitSource = new TaskCompletionSource(options);
        var callbackSource = new TaskCompletionSource(options);
        var awaitContinuation = ReadProducerStack(awaitSource.Task);
        var callback = new TaskCompletionSource<bool>();
        callbackSource.Task.GetAwaiter().UnsafeOnCompleted(() => callback.SetResult(settingResult));

        settingResult = true;
        try
        {
            awaitSource.SetResult();
            Check(asynchronous || awaitContinuation.IsCompletedSuccessfully, "async method resumed before SetResult returned");
            callbackSource.SetResult();
            Check(asynchronous || callback.Task.IsCompletedSuccessfully, "registered callback ran before SetResult returned");
        }
        finally
        {
            settingResult = false;
        }

        // An asynchronously scheduled CLR continuation can run on another thread before SetResult returns.
        // The thread-local flag measures whether it actually ran inside the producer call on the same thread.
        return (awaitContinuation.GetAwaiter().GetResult() ? 1 : 0) | (callback.Task.GetAwaiter().GetResult() ? 2 : 0);
    }

    private static async Task<bool> ReadProducerStack(Task task)
    {
        await task.ConfigureAwait(false);
        return settingResult;
    }

    private static int ArgumentValidation()
    {
        var ordinary = new TaskCompletionSource();
        var typed = new TaskCompletionSource<int>();
        ExpectArgument(() => ordinary.SetException((Exception)null), "exception", true);
        ExpectArgument(() => typed.TrySetException((IEnumerable<Exception>)null), "exceptions", true);
        ExpectArgument(() => ordinary.TrySetException(new Exception[0]), "exceptions", false);
        ExpectArgument(() => typed.SetException(new Exception[] { new Exception(), null }), "exceptions", false);
        ExpectArgument(() => ordinary.TrySetFromTask(null), "completedTask", true);
        ExpectArgument(() => typed.SetFromTask(typed.Task), "completedTask", false);
        Check(!ordinary.Task.IsCompleted && !typed.Task.IsCompleted, "failed validation preserves state");

        ordinary.SetResult();
        typed.SetResult(90);
        ExpectArgument(() => ordinary.TrySetException((Exception)null), "exception", true);
        ExpectArgument(() => typed.SetException(new Exception[0]), "exceptions", false);
        ExpectArgument(() => typed.TrySetFromTask(new TaskCompletionSource<int>().Task), "completedTask", false);
        return typed.Task.Result;
    }

    private static int NullResult()
    {
        var typed = new TaskCompletionSource<string>();
        typed.SetResult(null);
        var from = new TaskCompletionSource<string>();
        from.SetFromTask(typed.Task);
        Check(from.Task.IsCompletedSuccessfully && from.Task.Result == null, "copy null result");
        return (int)from.Task.Status;
    }

    private static void ExpectArgument(Action action, string parameter, bool expectNull)
    {
        try { action(); }
        catch (ArgumentException error) when (error.ParamName == parameter && (error is ArgumentNullException) == expectNull) { return; }
        throw new Exception("Expected argument error");
    }

    private static void ExpectInvalidOperation(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected invalid operation");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
        {
            throw new Exception(description);
        }
    }

    private struct Counter
    {
        public int Value;
    }

    private sealed class MarkerException(string message) : Exception(message);
}
