using WindEngine.Mod;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

internal static class ResultHookCases
{
    internal static void Run()
    {
        var rules = new AsyncRules();
        var game = typeof(AsyncRules).Assembly;
        using var lua = new ModSession(game);
        using var js = new ModSession(game)
        {
            GameApi = (target, name, _) => name == "notify" && target == rules ? ++rules.Notifications :
                throw new InvalidOperationException("Unexpected game call")
        };
        lua.Reload(new LuaModBackend(), ModPackage.FromText("completion.lua", """
            hook("async.award", function(points) return proceed() + points end)
            hook("async.value", function(points) return proceed() + points end)
            """));
        void Install(int multiplier) => js.Reload(new JavaScriptModBackend(), ModPackage.FromText("completion.js", $$"""
            hook("async.award", points => proceed() * {{multiplier}});
            hook("async.done", () => { proceed(); game("notify"); });
            hook("async.valueDone", () => { proceed(); game("notify"); });
            """));
        Install(3);
        var pending = rules.Award(10);
        Check(!pending.IsCompleted);
        Install(4);
        rules.Completion.SetResult(5);
        Check(pending.GetAwaiter().GetResult() == (10 + 5 + 2 + 10) * 4);
        Check(rules.Award(2).Result == (2 + 5 + 2 + 2) * 4);

        rules.Completion = new();
        var removed = rules.Award(1);
        js.Dispose();
        rules.Completion.SetResult(3);
        Check(removed.Result == 1 + 3 + 2 + 1);
        Check(rules.Value(5).Result == 16); // The method changed its local argument from 5 to 11.
        rules.Completion = new();
        var fault = rules.Award(7);
        var reason = new FormatException("game failed");
        rules.Completion.SetException(reason);
        try { _ = fault.GetAwaiter().GetResult(); throw new InvalidOperationException("Missing original fault"); }
        catch (FormatException e) when (ReferenceEquals(e, reason)) { }
        rules.Completion = new();
        Task multiple = rules.Done();
        rules.Completion.SetException([reason, new IOException("second fault")]);
        try { multiple.GetAwaiter().GetResult(); }
        catch (FormatException e) when (ReferenceEquals(e, reason)) { }
        Check(multiple.Exception?.InnerExceptions.Count == 2);
        rules.Completion = new();
        var canceled = rules.Award(7);
        var token = new CancellationToken(canceled: true);
        rules.Completion.SetCanceled(token);
        try { _ = canceled.GetAwaiter().GetResult(); throw new InvalidOperationException("Missing cancellation"); }
        catch (OperationCanceledException e) when (e.CancellationToken == token) { }

        int gameThread = Environment.CurrentManagedThreadId;
        using var observer = new ModSession(game)
        {
            GameApi = (target, _, _) => ReferenceEquals(rules, target) && Environment.CurrentManagedThreadId == gameThread
                ? ++rules.Notifications : throw new InvalidOperationException("Notification ran outside the game thread")
        };
        observer.Reload(new JavaScriptModBackend(), ModPackage.FromText("done.js", """
            hook("async.done", () => { proceed(); game("notify"); });
            hook("async.valueDone", () => { proceed(); game("notify"); });
            """));
        var previous = SynchronizationContext.Current;
        var loop = new TestLoop();
        SynchronizationContext.SetSynchronizationContext(loop);
        try
        {
            rules.Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var done = rules.Done();
            var valueDone = rules.ValueDone();
            Check(rules.Notifications == 0);
            // A worker supplies the host result. Both mod callbacks must run on the game loop.
            Task.Run(() => rules.Completion.SetResult(1)).GetAwaiter().GetResult();
            loop.Finish(Task.WhenAll(done, valueDone.AsTask()));
            Check(rules.Notifications == 2);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        Console.WriteLine("Async result hooks passed for Task and ValueTask, three languages, reload, unload, faults and cancellation.");
    }

    private static void Check(bool passed)
    {
        if (!passed) throw new InvalidOperationException("Async result hook assertion failed.");
    }

    private sealed class TestLoop : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> queue = new();
        public override void Post(SendOrPostCallback callback, object? state) => queue.Add(() => callback(state));
        internal void Finish(Task operation)
        {
            while (!operation.IsCompleted)
            {
                if (!queue.TryTake(out var callback, TimeSpan.FromSeconds(5))) throw new TimeoutException();
                callback();
            }
            operation.GetAwaiter().GetResult();
        }
    }

    private sealed class AsyncRules
    {
        internal TaskCompletionSource<int> Completion = new();
        internal int Notifications;

        [ModResultHook("async.award")]
        internal async Task<int> Award(int points) => points + await Completion.Task;

        [ModResultHook("async.value")]
        internal ValueTask<int> Value(int points)
        {
            Increment(ref points);
            return new ValueTask<int>(points);
        }

        private static void Increment(ref int points) => points += 6;

        [ModResultHook("async.done")]
        internal Task Done() => Completion.Task;

        [ModResultHook("async.valueDone")]
        internal ValueTask ValueDone() => new(Completion.Task);
    }
}
