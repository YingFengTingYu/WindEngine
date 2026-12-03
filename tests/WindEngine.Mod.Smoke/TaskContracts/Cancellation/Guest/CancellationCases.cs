using WindEngine.Mod;

public static class CancellationCases
{
    private sealed class CallbackFailure(string message) : Exception(message);

    private sealed class DerivedSource : CancellationTokenSource
    {
        public int DisposeCalls { get; private set; }

        public void DisposeWithoutClosing() => base.Dispose(false);

        protected override void Dispose(bool disposing)
        {
            DisposeCalls++;
            base.Dispose(disposing);
        }
    }

    [ModCallback("task.cancellation")]
    public static int Run(int mode) => mode switch
    {
        0 => TokenState(),
        1 => CallbackOrder(),
        2 => RemoveCallbacks(),
        3 => RegisterOnDifferentTokens(),
        4 => CallbackArguments(),
        5 => AggregateFailures(),
        6 => ThrowFirstFailure(),
        7 => TryReset(),
        8 => DisposedSource(),
        9 => LinkOneOrTwo(),
        10 => LinkArrayAndSpan(),
        11 => DisconnectLinks(),
        12 => CompletionSourceCancellation(),
        13 => AsyncMethodCancellation(),
        14 => DisposeRegistrationAsync(),
        15 => NestedLinkedFailures(),
        16 => DeepLinkedSources(250),
        17 => DeepLinkedSources(5_000),
        18 => DerivedSourceLifecycle(),
        19 => CancelAsyncCallbacks(),
        20 => CancelAsyncDisposed(),
        21 => SemaphoreGrants(),
        22 => SemaphoreCancellation(),
        23 => CancelAsyncWithoutCallbacks(),
        24 => SemaphoreValidation(),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static int TokenState()
    {
        using var source = new CancellationTokenSource();
        using var another = new CancellationTokenSource();
        var token = source.Token;
        var copy = token;
        var hash = token.GetHashCode();
        var none = CancellationToken.None;
        var canceled = new CancellationToken(true);
        Check(none == default && none == new CancellationToken(false) && !none.CanBeCanceled && !none.IsCancellationRequested,
            "default and inactive tokens");
        Check(canceled.CanBeCanceled && canceled.IsCancellationRequested && canceled == new CancellationToken(true),
            "source-free canceled tokens");
        Check(copy == source.Token && token.Equals((object)copy) && token != another.Token && token != canceled,
            "token equality follows source identity");
        Check(token.CanBeCanceled && !token.IsCancellationRequested && !source.IsCancellationRequested, "initial source state");
        token.ThrowIfCancellationRequested();

        source.Cancel();
        Check(copy.IsCancellationRequested && source.IsCancellationRequested && token.GetHashCode() == hash,
            "previously copied tokens retain state and hash identity");
        try { copy.ThrowIfCancellationRequested(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { return 1; }
        throw new Exception("Expected an exception carrying the source token.");
    }

    private static int CallbackOrder()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var trace = 0;
        using var first = token.Register(() => trace = trace * 10 + 1);
        using var second = token.Register(() => trace = trace * 10 + 2);
        using var last = token.Register(() =>
        {
            Check(source.IsCancellationRequested && token.IsCancellationRequested, "cancellation is visible inside the callback");
            trace = trace * 10 + 3;
            source.Cancel();
            using var immediate = token.Register(() => trace = trace * 10 + 4);
            Check(trace == 34, "registering during cancellation invokes the callback inline");
        });

        source.Cancel();
        source.Cancel();
        return trace;
    }

    private static int RemoveCallbacks()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var trace = 0;
        using var remaining = token.Register(() => trace = trace * 10 + 1);
        using var disposed = token.Register(() => trace = trace * 10 + 2);
        using var removed = token.Register(() => trace = trace * 10 + 3);
        CancellationTokenRegistration current = default;
        current = token.Register(() =>
        {
            trace = trace * 10 + 4;
            ((IDisposable)disposed).Dispose();
            Check(removed.Unregister() && !removed.Unregister(), "unregister removes a pending callback once");
            Check(!current.Unregister(), "the executing callback cannot be unregistered");
            current.Dispose();
        });

        source.Cancel();
        Check(!disposed.Unregister() && !remaining.Unregister(), "disposed and already invoked registrations cannot be removed");
        current.Dispose();
        return trace;
    }

    private static int RegisterOnDifferentTokens()
    {
        using var source = new CancellationTokenSource();
        var trace = 0;
        using var inactive = CancellationToken.None.Register(() => trace = trace * 10 + 1);
        using var active = source.Token.Register(() => trace = trace * 10 + 4);
        using var canceled = new CancellationToken(true).Register(() => trace = trace * 10 + 6);
        Check(trace == 6 && inactive == default && canceled == default && active != default,
            "inactive registrations are empty and canceled registrations invoke inline");

        try { CancellationToken.None.Register((Action)null); }
        catch (ArgumentNullException) { source.Cancel(); return trace; }
        throw new Exception("Expected null callback validation on an inactive token.");
    }

    private static int CallbackArguments()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var state = new object();
        var trace = 0;
        using var first = token.Register((value, callbackToken) =>
        {
            Check(ReferenceEquals(value, state) && callbackToken == token, "Register delivers state and token");
            trace = trace * 10 + 1;
        }, state);
        using var second = token.Register(value =>
        {
            Check(ReferenceEquals(value, state), "Register delivers state with the synchronization context option");
            trace = trace * 10 + 2;
        }, state, useSynchronizationContext: true);
        using var last = token.UnsafeRegister((value, callbackToken) =>
        {
            Check(value == null && callbackToken == token, "UnsafeRegister delivers null state and token");
            trace = trace * 10 + 3;
        }, null);

        var copy = first;
        Check(first == copy && first != second && first.Token == token && default(CancellationTokenRegistration).Token == CancellationToken.None,
            "registration identity and associated token");
        source.Cancel();
        return trace;
    }

    private static int AggregateFailures()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var firstFailure = new CallbackFailure("first registered failure");
        var lastFailure = new CallbackFailure("last registered failure");
        var trace = 0;
        using var first = token.Register(() => { trace = trace * 10 + 1; throw firstFailure; });
        using var second = token.Register(() => trace = trace * 10 + 2);
        using var last = token.Register(() => { trace = trace * 10 + 3; throw lastFailure; });

        try { source.Cancel(throwOnFirstException: false); }
        catch (AggregateException error)
        {
            var failures = error.InnerExceptions;
            Check(failures.Count == 2 && ReferenceEquals(failures[0], lastFailure) && ReferenceEquals(failures[1], firstFailure),
                "aggregate preserves original exceptions in callback order");
            source.Cancel();
            return trace;
        }
        throw new Exception("Expected an aggregate of callback failures.");
    }

    private static int ThrowFirstFailure()
    {
        using var source = new CancellationTokenSource();
        var failure = new CallbackFailure("first invoked failure");
        var trace = 0;
        using var first = source.Token.Register(() => trace = trace * 10 + 1);
        using var last = source.Token.Register(() => { trace = trace * 10 + 3; throw failure; });

        try { source.Cancel(throwOnFirstException: true); }
        catch (CallbackFailure error) when (ReferenceEquals(error, failure))
        {
            Check(source.IsCancellationRequested, "the source remains canceled after a callback failure");
            source.Cancel();
            return trace;
        }
        throw new Exception("Expected the original callback exception.");
    }

    private static int TryReset()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var trace = 0;
        using var stale = token.Register(() => trace = trace * 10 + 1);
        Check(source.TryReset() && token == source.Token && !token.IsCancellationRequested && !stale.Unregister(),
            "reset preserves token identity and detaches old registrations");
        using var current = token.Register(() => trace = trace * 10 + 2);
        source.Cancel();
        Check(!source.TryReset() && token.IsCancellationRequested, "a canceled source cannot be reset");
        return trace;
    }

    private static int DisposedSource()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        using var old = token.Register(() => throw new Exception("Disposal must drop existing callbacks."));
        source.Dispose();
        source.Dispose();
        Check(token.CanBeCanceled && !token.IsCancellationRequested && !source.IsCancellationRequested,
            "disposing a source does not cancel it");
        Check(old.Unregister() && !old.Unregister(), "an old registration can still be unregistered once");
        using var afterDisposal = token.Register(() => throw new Exception("Disposed source cannot retain a new callback."));
        Check(afterDisposal == default, "a saved token remains usable after disposal");

        var disposedCalls = 0;
        try { _ = source.Token; }
        catch (ObjectDisposedException) { disposedCalls++; }
        try { source.Cancel(); }
        catch (ObjectDisposedException) { disposedCalls++; }
        try { source.TryReset(); }
        catch (ObjectDisposedException) { disposedCalls++; }
        Check(disposedCalls == 3, "source operations observe disposal");

        using var canceled = new CancellationTokenSource();
        var canceledToken = canceled.Token;
        canceled.Cancel();
        canceled.Dispose();
        var invoked = 0;
        using var immediate = canceledToken.Register(() => invoked++);
        Check(canceledToken.IsCancellationRequested && canceled.IsCancellationRequested && immediate == default,
            "a disposed source retains the cancellation state of its saved token");
        return invoked;
    }

    private static int LinkOneOrTwo()
    {
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        using var single = CancellationTokenSource.CreateLinkedTokenSource(first.Token);
        using var pair = CancellationTokenSource.CreateLinkedTokenSource(first.Token, second.Token);
        var trace = 0;
        using var onSingle = single.Token.Register(() => trace = trace * 10 + 1);
        using var onPair = pair.Token.Register(() => trace = trace * 10 + 2);
        Check(single.Token != first.Token && pair.Token != second.Token && !pair.IsCancellationRequested,
            "links have independent source identity and initial state");

        second.Cancel();
        Check(pair.IsCancellationRequested && !single.IsCancellationRequested && !first.IsCancellationRequested,
            "either parent can cancel a linked source without canceling the other parent");
        first.Cancel();
        Check(single.IsCancellationRequested, "single parent cancels linked source");
        using var alreadyCanceled = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None, first.Token);
        Check(alreadyCanceled.IsCancellationRequested, "a canceled parent cancels during construction");
        return trace;
    }

    private static int LinkArrayAndSpan()
    {
        using var outside = new CancellationTokenSource();
        using var inside = new CancellationTokenSource();
        var tokens = new[] { outside.Token, inside.Token, inside.Token };
        using var array = CancellationTokenSource.CreateLinkedTokenSource(tokens);
        ReadOnlySpan<CancellationToken> span = tokens;
        using var slice = CancellationTokenSource.CreateLinkedTokenSource(span.Slice(1, 2));
        var trace = 0;
        using var onArray = array.Token.Register(() => trace = trace * 10 + 2);
        using var onSlice = slice.Token.Register(() => trace = trace * 10 + 1);

        outside.Cancel();
        Check(array.IsCancellationRequested && !slice.IsCancellationRequested, "the sliced span skips its first underlying entry");
        inside.Cancel();
        Check(slice.IsCancellationRequested, "duplicate parents cancel the linked source once");

        var invalidArguments = 0;
        try { CancellationTokenSource.CreateLinkedTokenSource((CancellationToken[])null); }
        catch (ArgumentNullException) { invalidArguments++; }
        try { CancellationTokenSource.CreateLinkedTokenSource(Array.Empty<CancellationToken>()); }
        catch (ArgumentException) { invalidArguments++; }
        try { CancellationTokenSource.CreateLinkedTokenSource(default(ReadOnlySpan<CancellationToken>)); }
        catch (ArgumentException) { invalidArguments++; }
        Check(invalidArguments == 3, "linked sources reject null arrays and empty inputs");
        return trace;
    }

    private static int DisconnectLinks()
    {
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(first.Token, second.Token);
        var token = linked.Token;
        using var registration = token.Register(() => throw new Exception("Disposed link executed a callback."));
        linked.Dispose();

        first.Cancel();
        second.Cancel();
        Check(token.CanBeCanceled && !token.IsCancellationRequested && !linked.IsCancellationRequested,
            "disposed link stays disconnected after its parents cancel");

        using var parent = new CancellationTokenSource();
        using var child = CancellationTokenSource.CreateLinkedTokenSource(parent.Token);
        child.Cancel();
        Check(child.IsCancellationRequested && !parent.IsCancellationRequested, "child cancellation does not propagate upward");
        return 1;
    }

    private static int CompletionSourceCancellation()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var plain = new TaskCompletionSource();
        var typed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() =>
        {
            plain.SetCanceled(token);
            Check(typed.TrySetCanceled(token), "cancellation callback completes the typed source");
        });
        var read = ReadTypedCancellation(typed.Task, token);
        Check(!read.IsCompleted, "consumer waits for the typed completion source");

        source.Cancel();
        Check(plain.Task.IsCanceled && typed.Task.IsCanceled, "both tasks enter the canceled state");
        var plainCanceled = 0;
        try { plain.Task.GetAwaiter().GetResult(); }
        catch (TaskCanceledException error) when (error.CancellationToken == token && ReferenceEquals(error.Task, plain.Task))
        {
            plainCanceled = 1;
        }

        return plainCanceled + read.GetAwaiter().GetResult();
    }

    private static async Task<int> ReadTypedCancellation(Task<int> task, CancellationToken token)
    {
        try { await task; }
        catch (TaskCanceledException error) when (error.CancellationToken == token && ReferenceEquals(error.Task, task)) { return 1; }
        return 0;
    }

    private static int AsyncMethodCancellation()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var ready = new TaskCompletionSource();
        var operation = ThrowAfterReady(ready.Task, token);
        Check(!operation.IsCompleted, "async method reaches an incomplete await before cancellation");
        source.Cancel();
        ready.SetResult();
        try { operation.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token && operation.IsCanceled) { return 1; }
        return 0;
    }

    private static async Task ThrowAfterReady(Task ready, CancellationToken token)
    {
        await ready;
        token.ThrowIfCancellationRequested();
    }

    private static int DisposeRegistrationAsync()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var removed = token.Register(() => throw new Exception("Disposed registration executed a callback."));
        var disposal = removed.DisposeAsync();
        Check(disposal.IsCompletedSuccessfully && !removed.Unregister(), "async disposal detaches the pending registration immediately");
        disposal.GetAwaiter().GetResult();

        var invoked = 0;
        CancellationTokenRegistration current = default;
        current = token.Register(() =>
        {
            var selfDisposal = current.DisposeAsync();
            Check(selfDisposal.IsCompletedSuccessfully, "async self-disposal does not wait for the current callback");
            selfDisposal.GetAwaiter().GetResult();
            invoked++;
        });
        source.Cancel();
        return invoked;
    }

    private static int NestedLinkedFailures()
    {
        using var parent = new CancellationTokenSource();
        var parentFailure = new CallbackFailure("parent failure");
        var childFirstFailure = new CallbackFailure("first registered child failure");
        var childLastFailure = new CallbackFailure("last registered child failure");
        var trace = 0;
        using var parentFirst = parent.Token.Register(() => { trace = trace * 10 + 1; throw parentFailure; });
        using var child = CancellationTokenSource.CreateLinkedTokenSource(parent.Token);
        using var childFirst = child.Token.Register(() => { trace = trace * 10 + 2; throw childFirstFailure; });
        using var childLast = child.Token.Register(() => { trace = trace * 10 + 3; throw childLastFailure; });
        using var parentLast = parent.Token.Register(() => trace = trace * 10 + 4);

        try { parent.Cancel(); }
        catch (AggregateException error)
        {
            var outer = error.InnerExceptions;
            Check(outer.Count == 2 && ReferenceEquals(outer[1], parentFailure), "parent aggregates its own failure after the link failure");
            var inner = ((AggregateException)outer[0]).InnerExceptions;
            Check(inner.Count == 2 && ReferenceEquals(inner[0], childLastFailure) && ReferenceEquals(inner[1], childFirstFailure),
                "linked child aggregates failures in a separate group in callback order");
            return trace;
        }
        throw new Exception("Expected nested aggregates for parent and child callbacks.");
    }

    private static int DeepLinkedSources(int depth)
    {
        using var root = new CancellationTokenSource();
        var sources = new CancellationTokenSource[depth];
        var token = root.Token;
        for (int i = 0; i < sources.Length; i++)
        {
            var child = CancellationTokenSource.CreateLinkedTokenSource(token);
            sources[i] = child;
            token = child.Token;
        }

        var invoked = 0;
        using var tail = token.Register(() => invoked++);
        root.Cancel();
        root.Cancel();
        Check(token.IsCancellationRequested && invoked == 1, "root cancellation reaches the end of the chain once");
        for (int i = sources.Length - 1; i >= 0; i--)
        {
            Check(sources[i].IsCancellationRequested, "root cancellation reaches every linked source");
            sources[i].Dispose();
        }
        return depth;
    }

    private static int DerivedSourceLifecycle()
    {
        var source = new DerivedSource();
        var token = source.Token;
        var calls = 0;
        source.DisposeWithoutClosing();
        using var registration = token.Register(() => calls++);
        source.Cancel();

        ((IDisposable)(object)source).Dispose();
        source.Dispose();
        Check(calls == 1 && token.IsCancellationRequested && source.DisposeCalls == 2,
            "derived sources inherit cancellation and both disposal calls reach the override");
        try { _ = source.Token; }
        catch (ObjectDisposedException) { return calls; }
        throw new Exception("Expected the disposed derived source to reject access to Token.");
    }

    private static int CancelAsyncCallbacks()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var failure = new CallbackFailure("cancel async");
        int trace = 0;
        using var first = token.Register(() => trace = trace * 10 + 1);
        using var last = token.Register(() =>
        {
            Check(source.CancelAsync().IsCompletedSuccessfully, "reentrant CancelAsync returns completed");
            trace = trace * 10 + 2;
            throw failure;
        });
        var cancellation = source.CancelAsync();
        Check(token.IsCancellationRequested && source.CancelAsync().IsCompletedSuccessfully, "CancelAsync publishes cancellation before returning");
        try { cancellation.GetAwaiter().GetResult(); }
        catch (AggregateException error) when (error.InnerExceptions.Count == 1 && ReferenceEquals(error.InnerExceptions[0], failure))
        {
            return trace;
        }
        throw new Exception("Expected the cancellation task to retain the callback failure.");
    }

    private static int CancelAsyncDisposed()
    {
        var source = new CancellationTokenSource();
        source.Dispose();
        var cancellation = source.CancelAsync();
        Check(cancellation.IsFaulted, "CancelAsync after Dispose returns a faulted task");
        try { cancellation.GetAwaiter().GetResult(); }
        catch (ObjectDisposedException) { return 1; }
        return 0;
    }

    private static int SemaphoreGrants()
    {
        var semaphore = new SemaphoreSlim(1, 2);
        Check(semaphore.WaitAsync().IsCompletedSuccessfully && semaphore.CurrentCount == 0, "first wait takes the available permit");
        var first = semaphore.WaitAsync();
        var second = semaphore.WaitAsync();
        Check(!first.IsCompleted && !second.IsCompleted, "waits remain pending without an available permit");
        Check(semaphore.Release() == 0 && first.IsCompletedSuccessfully && !second.IsCompleted,
            "release grants the oldest waiter");
        Check(semaphore.Release(2) == 0 && second.IsCompletedSuccessfully && semaphore.CurrentCount == 1,
            "release grants the remaining waiter and makes one permit available");
        try { semaphore.Release(2); }
        catch (SemaphoreFullException) { return CheckDisposed(); }
        throw new Exception("Expected a release past the maximum to fail.");

        int CheckDisposed()
        {
            Check(semaphore.CurrentCount == 1, "invalid release leaves the count intact");
            ((IDisposable)(object)semaphore).Dispose();
            try { _ = semaphore.WaitAsync(); }
            catch (ObjectDisposedException) { return semaphore.CurrentCount; }
            throw new Exception("Expected the disposed semaphore to reject an asynchronous wait.");
        }
    }

    private static int SemaphoreCancellation()
    {
        using var semaphore = new SemaphoreSlim(1, 1);
        using var source = new CancellationTokenSource();
        using var alreadyCanceled = new CancellationTokenSource();
        alreadyCanceled.Cancel();
        Check(semaphore.WaitAsync(alreadyCanceled.Token).IsCanceled && semaphore.CurrentCount == 1,
            "pre-cancellation preserves the available permit");
        semaphore.WaitAsync().GetAwaiter().GetResult();
        var canceled = semaphore.WaitAsync(source.Token);
        var waiting = semaphore.WaitAsync();
        AwaitCancellation(source).GetAwaiter().GetResult();
        try { canceled.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == source.Token)
        {
            Check(semaphore.Release() == 0 && waiting.IsCompletedSuccessfully, "canceling one wait leaves the next wait eligible");
            return 1;
        }
        return 0;
    }

    private static async ValueTask AwaitCancellation(CancellationTokenSource source) =>
        await source.CancelAsync().ConfigureAwait(false);

    private static int CancelAsyncWithoutCallbacks()
    {
        using var source = new CancellationTokenSource();
        var registration = source.Token.Register(() => throw new Exception("A removed callback executed."));
        registration.Dispose();
        var cancellation = source.CancelAsync();
        Check(source.IsCancellationRequested && cancellation.IsCompletedSuccessfully,
            "CancelAsync completes immediately without registered callbacks");
        using var lateRegistration = source.Token.Register(() => { });
        return lateRegistration == default ? 1 : 0;
    }

    private static int SemaphoreValidation()
    {
        var count = 0;
        try { _ = new SemaphoreSlim(2, 1); }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "initialCount") { count++; }
        try { _ = new SemaphoreSlim(0, 0); }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "maxCount") { count++; }
        using var semaphore = new SemaphoreSlim(0);
        try { semaphore.Release(0); }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "releaseCount") { count++; }
        Check(semaphore.CurrentCount == 0, "invalid release leaves the permit count unchanged");

        using var source = new CancellationTokenSource();
        var granted = semaphore.WaitAsync(source.Token);
        semaphore.Release();
        granted.GetAwaiter().GetResult();
        source.Cancel();
        Check(granted.IsCompletedSuccessfully && semaphore.CurrentCount == 0, "cancellation leaves the completed grant intact");
        return count;
    }

    public static int TimedSource(int mode)
    {
        using var source = new CancellationTokenSource(1);
        return 0;
    }

    public static int CancelAfter(int mode)
    {
        using var source = new CancellationTokenSource();
        source.CancelAfter(1);
        return 0;
    }

    public static int GetWaitHandle(int mode)
    {
        using var source = new CancellationTokenSource();
        _ = source.Token.WaitHandle;
        return 0;
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
        {
            throw new Exception("Cancellation contract failed: " + description);
        }
    }
}
