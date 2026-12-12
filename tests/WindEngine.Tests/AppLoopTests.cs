using WindEngine.Input;
using WindEngine.App;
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
            Assert(Application.Current == app, "Invocation has no application context.");
            int value = await background.Task;
            Assert(Environment.CurrentManagedThreadId == owner, "Continuation left the loop thread.");
            Assert(SynchronizationContext.Current == app.Loop.SynchronizationContext && Application.Current == app, "Continuation lost its context.");
            await Task.Yield();
            await Task.Run(() => Assert(Application.Current == null, "Application context leaked to a worker."));
            return value + 1;
        });
        app.Loop.Pump();
        Task.Run(() => background.SetResult(41)).GetAwaiter().GetResult();
        app.SetActive(false);
        PumpUntil(app.Loop, () => operation.IsCompleted);
        Assert(operation.GetAwaiter().GetResult() == 42, "Async result was lost.");
        Assert(app.Draws == 0, "Pumping continuations drew a frame.");
        Assert(SynchronizationContext.Current == previous && Application.Current == null, "Context leaked into the host.");

        bool received = false;
        app.Input.EventReceived += _ =>
        {
            Assert(Application.Current == app, "Native input did not enter the application context.");
            received = true;
        };
        app.Input.Dispatch(InputEvent.Keyboard(InputKeyboardState.Empty));
        Assert(!received, "Inactive input reached the application.");
        app.SetActive(true);
        app.Input.Dispatch(InputEvent.Keyboard(InputKeyboardState.Empty));
        Assert(received, "Input was not dispatched.");
        app.SetActive(false);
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
                Assert(Application.Current == other, "Nested context selected the wrong App.");
            }

            Assert(Application.Current == app, "Nested context was not restored.");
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

    internal static void Races()
    {
        var previous = SynchronizationContext.Current;
        using var loop = new AppLoop();
        bool observed = false;
        loop.Post(() => SynchronizationContext.SetSynchronizationContext(null));
        loop.Post(() => observed = SynchronizationContext.Current == loop.SynchronizationContext);
        loop.Pump();
        Assert(observed && SynchronizationContext.Current == previous, "A callback contaminated its neighbor.");
        loop.SetWakeCallback(() =>
        {
            var query = Task.Run(() => loop.HasPendingWork);
            Assert(query.Wait(TimeSpan.FromSeconds(3)) && query.Result, "Wake held the work queue lock.");
            Assert(loop.Pump() == 0, "A wake callback reentered the pump.");
        });
        var token = new CancellationTokenSource();
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task waiting = loop.InvokeAsync(() => never.Task, token.Token);
        loop.Pump();
        token.Cancel();
        Assert(waiting.IsCanceled, "Caller cancellation stranded a started async wait.");
        never.SetResult();
        token.Dispose();

        using var closing = new AppLoop();
        Task bridge = Task.Run(() => Throws<OperationCanceledException>(() => closing.Invoke(() => 1)));
        Assert(SpinWait.SpinUntil(() => closing.HasPendingWork, 3000), "Bridge did not submit its request.");
        closing.Lifetime.Register(() =>
        {
            closing.Dispose();
            throw new IOException("cancellation failure");
        });
        Throws<AggregateException>(closing.Dispose);
        Assert(bridge.Wait(3000) && closing.IsDisposed, "Shutdown did not release a synchronous caller.");
        closing.Dispose();

        for (int i = 0; i < 32; i++)
        {
            using var race = new AppLoop(maxCallbacksPerPump: 8);
            using var start = new ManualResetEventSlim();
            using var cancel = new CancellationTokenSource();
            List<Task> accepted = [];
            var producer = Task.Run(() =>
            {
                accepted.Add(race.InvokeAsync(() => 0, cancel.Token));
                start.Set();
                for (int j = 0; j < 64; j++)
                {
                    try { accepted.Add(race.InvokeAsync(() => 1, cancel.Token)); }
                    catch (ObjectDisposedException) { break; }
                }
            });
            Assert(start.Wait(3000), "Producer stalled.");
            Task canceler = Task.Run(cancel.Cancel);
            race.Pump();
            race.Dispose();
            Assert(Task.WaitAll([producer, canceler], 3000), "Producer deadlocked during cancellation.");
            Assert(!race.HasPendingWork && accepted.All(t => t.IsCanceled || t.IsCompletedSuccessfully),
                "A cancellation or stop race stranded an invocation.");
        }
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

    private sealed class LoopApp : Application
    {
        public int Draws;
        public bool PostedFromDraw, DisposeObserved;
        public LoopApp() : base(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { })) { }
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
