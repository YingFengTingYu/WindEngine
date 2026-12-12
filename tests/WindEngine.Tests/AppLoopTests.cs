using WindEngine.Graphics.Drawing;
using WindEngine;

internal static class AppLoopTests
{
    internal static void Continuations()
    {
        SynchronizationContext previous = SynchronizationContext.Current;
        using LoopApp app = new();
        app.Initialize();
        TaskCompletionSource<int> background = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int owner = Environment.CurrentManagedThreadId;
        Task<int> operation = app.Loop.InvokeAsync(async () =>
        {
            Assert(App.Current == app, "Invocation has no application context.");
            int value = await background.Task;
            Assert(Environment.CurrentManagedThreadId == owner, "Continuation left the loop thread.");
            Assert(SynchronizationContext.Current == app.Loop.SynchronizationContext && App.Current == app, "Continuation lost its context.");
            await Task.Yield();
            await Task.Run(() => Assert(App.Current == null, "Application context leaked to a worker."));
            return value + 1;
        });
        app.Loop.Pump();
        Task.Run(() => background.SetResult(41)).GetAwaiter().GetResult();
        app.SetActive(false);
        PumpUntil(app.Loop, () => operation.IsCompleted);
        Assert(operation.GetAwaiter().GetResult() == 42, "Async result was lost.");
        Assert(app.Draws == 0, "Pumping continuations drew a frame.");
        Assert(SynchronizationContext.Current == previous && App.Current == null, "Context leaked into the host.");

        bool received = false;
        app.Input.EventReceived += _ =>
        {
            Assert(App.Current == app, "Native input did not enter the application context.");
            received = true;
        };
        app.Input.Dispatch(InputEvent.Keyboard(InputKeyboardState.Empty));
        Assert(received, "Input was not dispatched.");
        bool inactiveRan = false;
        app.Loop.Post(() => inactiveRan = true);
        app.Tick(TimeSpan.FromSeconds(1));
        Assert(inactiveRan && app.Draws == 0, "Inactive Tick must pump without drawing.");
        app.Resize(32, 32, 32, 32);
        using LoopApp other = new();
        using (app.Loop.Enter())
        {
            using (other.Loop.Enter())
            {
                Assert(App.Current == other, "Nested context selected the wrong App.");
            }

            Assert(App.Current == app, "Nested context was not restored.");
        }
        app.Dispose();
        Assert(app.DisposeObserved && app.Loop.Lifetime.IsCancellationRequested, "Disposal context/cancellation was missing.");
    }

    internal static void Pumping()
    {
        int wakes = 0;
        using AppLoop loop = new(() => wakes++, 2);
        List<int> calls = new();
        loop.Post(() =>
        {
            calls.Add(1);
            loop.Post(() => calls.Add(4));
            Assert(loop.Pump() == 0, "Pump must not reenter itself.");
        });
        loop.Post(() => calls.Add(2));
        loop.Post(() => calls.Add(3));
        Assert(calls.Count == 0 && wakes == 1, "Post ran inline or wake was not coalesced.");
        Assert(loop.Pump() == 2 && calls.SequenceEqual([1, 2]) && wakes == 2, "Pump exceeded its callback budget.");
        loop.Pump();
        Assert(calls.SequenceEqual([1, 2, 3, 4]), "FIFO order was lost.");

        loop.Post(() => loop.Post(() => calls.Add(5)));
        Assert(loop.Pump() == 1 && calls.Count == 4, "Self-post ran inside the same snapshot.");
        loop.Pump();
        Assert(calls.Count == 5, "Self-post was not reawakened.");
        SynchronizationContext original = SynchronizationContext.Current;
        loop.Post(() => throw new InvalidOperationException("posted failure"));
        loop.Post(() => calls.Add(6));
        Throws<AggregateException>(() => loop.Pump());
        Assert(calls.Count == 6 && SynchronizationContext.Current == original, "Posted failure blocked other callbacks or leaked context.");

        bool failWake = true;
        loop.SetWakeCallback(() =>
        {
            if (failWake)
            {
                throw new InvalidOperationException("wake failure");
            }

            wakes++;
        });
        Throws<InvalidOperationException>(() => loop.Post(() => calls.Add(7)));
        failWake = false;
        loop.Post(() => calls.Add(8));
        loop.Pump();
        Assert(calls.Count == 8, "Failed wake stranded the queue.");

        for (int i = 0; i < 20_000; i++) loop.Pump();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100_000; i++) loop.Pump();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert(bytes == 0, $"Empty Pump allocated {bytes} bytes.");
        Console.WriteLine($"Empty Pump: thread {Environment.CurrentManagedThreadId}, 20000 warm / 100000 measured, {bytes} B.");

        using LoopApp app = new();
        app.Loop.SetWakeCallback(() => wakes++);
        app.Initialize();
        int before = wakes;
        app.Tick(TimeSpan.FromSeconds(1.0 / 60));
        Assert(wakes > before && !app.PostedFromDraw, "Draw callback was inline or failed to request wake.");
        app.Loop.Pump();
        Assert(app.PostedFromDraw, "Draw callback was lost.");
    }

    internal static void DispatchAndShutdown()
    {
        using AppLoop loop = new();
        Task<Task<int>> submitted = Task.Factory.StartNew(() => loop.InvokeAsync(() => 7));
        Task<int> result = submitted.GetAwaiter().GetResult();
        Assert(!result.IsCompleted, "Foreign invocation ran outside the owner thread.");
        loop.Pump();
        Assert(result.Result == 7, "Foreign invocation returned the wrong value.");
        Task<int> sync = Task.Run(() => loop.Invoke(() => 9));
        PumpUntil(loop, () => sync.IsCompleted);
        Assert(sync.Result == 9, "Native synchronous bridge did not return its result.");
        using AppLoop asyncOnly = new() { SupportsSynchronousCrossThreadDispatch = false };
        Assert(asyncOnly.Invoke(() => 11) == 11, "Host capability blocked dispatch on the owner thread.");
        Task rejected = Task.Run(() => Throws<NotSupportedException>(() => asyncOnly.Invoke(() => 11)));
        PumpUntil(asyncOnly, () => rejected.IsCompleted);
        rejected.GetAwaiter().GetResult();
        Task.Run(() => Throws<NotSupportedException>(() => loop.SynchronizationContext.Send(_ => { }, null))).GetAwaiter().GetResult();
        Task.Run(() => Throws<InvalidOperationException>(() => loop.Pump())).GetAwaiter().GetResult();
        Task fault = loop.InvokeAsync((Action)(() => throw new InvalidOperationException("invocation failure")));
        loop.Pump();
        Throws<InvalidOperationException>(() => fault.GetAwaiter().GetResult());

        using CancellationTokenSource cancellation = new();
        Task canceled = loop.InvokeAsync((Action)(() => throw new Exception("Canceled callback ran.")), cancellation.Token);
        cancellation.Cancel();
        loop.Pump();
        Assert(canceled.IsCanceled, "Queued invocation did not cancel.");
        TaskCompletionSource blocker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool continued = false;
        Task running = loop.InvokeAsync(async () =>
        {
            await blocker.Task;
            continued = true;
        });
        loop.Pump();
        Task pending = loop.InvokeAsync(() => continued = true);
        AppSynchronizationContext retired = loop.SynchronizationContext;
        loop.Dispose();
        Assert(pending.IsCanceled && loop.Lifetime.IsCancellationRequested, "Shutdown left queued invocations pending.");
        Assert(SpinWait.SpinUntil(() => running.IsCompleted, TimeSpan.FromSeconds(5)) && running.IsCanceled, "Shutdown did not cancel the caller's async wait.");
        retired.Post(_ => continued = true, null);
        blocker.SetResult();
        Assert(!continued && !loop.HasPendingWork && loop.Pump() == 0, "Retired context executed work.");
        Assert(!loop.TryPost(() => { }), "TryPost accepted work after shutdown.");
        Throws<ObjectDisposedException>(() => loop.Post(() => { }));
    }

    private static void PumpUntil(AppLoop loop, Func<bool> finished)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (!finished())
        {
            Assert(Environment.TickCount64 < deadline, "Loop operation timed out.");
            loop.Pump();
            Thread.Sleep(1);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private static void Throws<T>(Action callback) where T : Exception
    {
        try { callback(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private sealed class LoopApp : App
    {
        public int Draws;
        public bool PostedFromDraw, DisposeObserved;
        public LoopApp() : base(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { }) { }
        protected override void OnInitialize() => Assert(Current == this, "Initialize context missing.");
        protected override void OnActiveChanged(bool active) => Assert(Current == this, "Activation context missing.");
        protected override void OnResize() => Assert(Current == this, "Resize context missing.");
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            Assert(Current == this, "Draw context missing.");
            Draws++;
            Loop.Post(() => PostedFromDraw = true);
        }
        protected override void OnDispose()
        {
            Assert(Current == this, "Disposal context missing.");
            DisposeObserved = true;
        }
    }
}
