using WindEngine.Input;
using WindEngine.Build;
using WindEngine.App.Services;
using WindEngine.Resources;
using WindEngine.App;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

internal static class ApplicationTests
{
    internal static void Order()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        var device = new TestAudioDevice();
        List<string> events = [];
        using var game = new Probe(new(driver, new EmptyInput(), new TestRegistry(), _ => { }) { Audio = device }, events);
        game.Input.GamepadsPolled += _ => events.Add("input");
        var step = game.Frames.Step;
        game.Resize(32, 32, 32, 32);
        game.Initialize();
        game.SetSafeAreaInsets(new(2, 3, 4, 5));
        game.SetSafeAreaInsets(new(2, 3, 4, 5));
        Check(game.SafeAreaBounds == new UiRect(2, 3, 26, 24));
        game.Loop.Post(() => events.Add("pump"));
        if (game.Tick(step * 2.5)) events.Add("present");
        Check(device.Pumps == 1 && Math.Abs(game.Frames.Interpolation - .5) < .001);
        game.SetActive(false);
        game.SetActive(false);
        game.Loop.Post(() => events.Add("paused pump"));
        game.Tick(TimeSpan.FromSeconds(10));
        Check(game.Frames.Interpolation == 0 && device.Pumps == 1);
        game.RunWhenInactive = true;
        game.Tick(step);
        game.SetActive(true);
        game.Tick(TimeSpan.Zero);
        game.RequestExit();
        game.RequestExit();
        game.Tick(step);
        game.Dispose();
        game.Dispose();
        string actual = string.Join(", ", events);
        Check(actual == "resize, init, safe area, pump, input, update 0, update 1, draw 2/1, ui, present, " +
            "pause, paused pump, update 2, draw 3/2, ui, resume, input, draw 3/3, ui, dispose", actual);
        Check(device.Sources.Count == 0 && driver.RenderDevice.Context == null);
    }

    internal static void InvalidTransitions()
    {
        var previous = SynchronizationContext.Current;
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var loop = new AppLoop();
        var host = new AppHostServices(driver, new EmptyInput(), new TestRegistry(), _ => { }) { Loop = loop };
        List<string> events = [];
        using var app = new Probe(host, events);
        Throws<InvalidOperationException>(() => new Probe(host, []));
        Throws<InvalidOperationException>(() => app.Tick(TimeSpan.Zero));
        app.Callback = name =>
        {
            if (name == "init")
            {
                Throws<InvalidOperationException>(app.Initialize);
                Throws<InvalidOperationException>(() => app.Resize(1, 1, 1, 1));
            }
            if (name == "update 0")
            {
                Check(!app.Tick(app.Frames.Step));
                loop.Post(() => throw new Exception("Ran after shutdown."));
                Check(loop.Pump() == 0);
                app.Dispose();
                Check(!app.IsDisposed && driver.RenderDevice.Context != null);
                Check(!loop.TryPost(() => throw new Exception("Accepted after stop.")));
            }
            if (name == "dispose")
            {
                app.Dispose();
                loop.Dispose();
                Throws<ObjectDisposedException>(() => app.SetActive(false));
                Throws<ObjectDisposedException>(() => app.Tick(TimeSpan.Zero));
            }
        };
        app.Initialize();
        Throws<InvalidOperationException>(app.Initialize);
        Throws<ArgumentOutOfRangeException>(() => app.Tick(TimeSpan.FromTicks(-1)));
        Task.Run(() =>
        {
            Throws<InvalidOperationException>(app.Dispose);
            Throws<InvalidOperationException>(() => app.SetActive(false));
            Throws<InvalidOperationException>(() => app.Tick(TimeSpan.Zero));
            Throws<InvalidOperationException>(() => app.RunWhenInactive = true);
        }).GetAwaiter().GetResult();
        Check(!app.Tick(app.Frames.Step * 3));
        Check(events is ["init", "update 0", "dispose"]);
        Check(app.ExitRequested && app.IsDisposed && loop.IsDisposed && !loop.HasPendingWork);
        Check(driver.RenderDevice.Context == null && SynchronizationContext.Current == previous);
        Throws<ObjectDisposedException>(app.Initialize);
        Throws<ObjectDisposedException>(() => app.Resize(32, 32, 32, 32));
        Throws<ObjectDisposedException>(app.RequestExit);
    }

    internal static void Failures()
    {
        foreach (string stage in new[] { "init", "resize", "safe area", "pause", "update 0", "draw 1/", "pump" })
        {
            using var driver = new HeadlessGraphicsDriver(new TestHost());
            List<string> events = [];
            var previous = SynchronizationContext.Current;
            using var app = new Probe(new(driver, new EmptyInput(), new TestRegistry(), _ => { }), events);
            app.Callback = name =>
            {
                if (name == stage) throw new TestFailure();
            };
            if (stage != "init") app.Initialize();
            if (stage == "pump")
            {
                app.Loop.Post(() => throw new TestFailure());
                Throws<AggregateException>(() => app.Tick(TimeSpan.Zero));
            }
            else Throws<TestFailure>(() =>
            {
                switch (stage)
                {
                    case "init": app.Initialize(); break;
                    case "resize": app.Resize(32, 32, 32, 32); break;
                    case "safe area": app.SetSafeAreaInsets(new(1, 2, 3, 4)); break;
                    case "pause": app.SetActive(false); break;
                    default: app.Tick(app.Frames.Step); break;
                }
            });
            Check(events.Last() == "dispose" && events.Count(x => x == "dispose") == 1, stage);
            Check(app.IsDisposed && app.Loop.IsDisposed && driver.RenderDevice.Context == null, stage);
            Check(SynchronizationContext.Current == previous);
        }
    }

    internal static void Construction()
    {
        foreach (string stage in new[] { "factory", "input", "derived", "null" })
        {
            using var driver = new HeadlessGraphicsDriver(new TestHost());
            using var loop = new AppLoop();
            var input = new PartialInput();
            int closed = 0;
            var host = new AppHostServices(driver, new EmptyInput(), new TestRegistry(), _ => { })
            {
                TextInput = stage == "input" ? input : null,
                Loop = loop,
                Notifications = new(NotificationDelivery.WhileRunning, () => Task.FromResult(true),
                    _ => Task.FromResult(true), () => closed++)
            };
            Task pending = loop.InvokeAsync(() => 42);
            if (stage == "null") Throws<InvalidOperationException>(() => AppHostServices.Create(_ => null, host));
            else Throws<TestFailure>(() => AppHostServices.Create(services =>
                stage == "factory" ? throw new TestFailure() : new BrokenGame(services), host));
            Check(closed == 1 && loop.IsDisposed && pending.IsCanceled && input.Listeners == 0, stage);
            Check(driver.RenderDevice.Context == null);
        }
    }

    internal static void Clocks()
    {
        var clock = new ManualClock();
        var frames = new DesktopFrameLoop(clock);
        var pacing = new FramePacingOptions(50, 10);
        frames.Reset();
        clock.Advance(7);
        Check(frames.Sample() == TimeSpan.FromMilliseconds(7));
        frames.Schedule(pacing.GetInterval(true));
        Check(frames.Remaining == TimeSpan.FromMilliseconds(13));
        clock.Advance(15);
        frames.Schedule(pacing.GetInterval(true));
        Check(frames.Remaining == TimeSpan.FromMilliseconds(18));
        clock.Advance(200);
        frames.Schedule(pacing.GetInterval(true));
        Check(frames.Remaining == TimeSpan.Zero);
        frames.Reset();
        frames.Schedule(pacing.GetInterval(false));
        Check(frames.Sample() == TimeSpan.Zero && frames.Remaining == TimeSpan.FromMilliseconds(100));
        frames.Schedule(TimeSpan.Zero);
        Check(frames.Remaining == TimeSpan.Zero);

        var display = new DisplayFrameClock();
        Check(display.Sample(2, 2.125, 60) == .125 && display.Sample(2.3, 2.375, 60) == .25);
        display.Reset();
        Check(display.Sample(60, double.NaN, 50) == .02);
        var variable = new FrameScheduler(new FrameScheduleOptions { IsFixedTimeStep = false, MaxElapsedTime = TimeSpan.FromMilliseconds(50) });
        List<TimeSpan> updates = [];
        foreach (int ms in new[] { 0, 7, 13, 77 }) variable.Advance(TimeSpan.FromMilliseconds(ms), updates.Add);
        Check(updates.Select(t => t.TotalMilliseconds).SequenceEqual([0d, 7, 13, 50]));
        Check(variable.Interpolation == 0 && variable.DroppedTime == TimeSpan.FromMilliseconds(27));
        var fixedSteps = new FrameScheduler();
        fixedSteps.Advance(fixedSteps.Step * 2, _ =>
        {
            Throws<InvalidOperationException>(() => fixedSteps.Advance(TimeSpan.Zero, updates.Add));
            fixedSteps.Reset();
        });
        Check(fixedSteps.Interpolation == 0);
        fixedSteps.Advance(fixedSteps.Step, updates.Add);
        Check(updates.Count == 5);

        using var wake = new AutoResetEvent(false);
        using var app = new Probe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { }), []);
        app.Initialize();
        int presents = 0, snapshots = 0;
        app.Loop.Post(() => { snapshots++; app.Loop.Post(() => snapshots++); });
        frames.Run(app, new(0), wake, () => false, () => true, () => { }, () =>
        {
            clock.Advance(20);
            if (app.TickAfterPump(frames.Sample())) presents++;
            Check(presents == snapshots, "Each host iteration dispatches one bounded snapshot.");
            if (presents == 2) app.Loop.Post(app.RequestExit);
        });
        Check(presents == 2 && !frames.IsRunning && !app.Tick(TimeSpan.Zero));
    }

    internal static void Presentation()
    {
        foreach (double invalid in new[] { -1, 0, .5, double.NaN, double.PositiveInfinity, 1001 })
            Throws<ArgumentOutOfRangeException>(() => RenderRate.Cap(invalid));
        Throws<ArgumentOutOfRangeException>(() => BackgroundPolicy.Limit(0));
        foreach (var (hz, limit) in new (double, double)[] {
            (60, 60), (120, 60), (120, 90), (144, 60), (60, 25), (60, 59.94), (165, 30), (60000d / 1001, 24) })
        {
            var clock = new RenderCadence();
            clock.SetRate(limit);
            Check(clock.Advance(TimeSpan.Zero));
            long previous = 0;
            int frames = 0, last = 0, twos = 0;
            for (int i = 1; i <= (int)(hz * 600); i++)
            {
                long now = (long)Math.Round(i * TimeSpan.TicksPerSecond / hz);
                if (clock.Advance(TimeSpan.FromTicks(now - previous)))
                {
                    ++frames;
                    if (i - last == 2) ++twos;
                    last = i;
                }
                previous = now;
            }
            Check(Math.Abs(frames - previous * limit / TimeSpan.TicksPerSecond) <= 1);
            if (hz == 144) Check(frames == 36000 && twos == 21600);
            Check(clock.Advance(TimeSpan.FromSeconds(1)) && clock.Missed > 0);
            Check(!clock.Advance(TimeSpan.Zero));
        }

        Check(PresentationSupport.Choose(PresentMode.Immediate, PresentModes.Synced) == PresentMode.Synced);
        Check(PresentationSupport.Choose(PresentMode.Immediate, PresentModes.Mailbox) == PresentMode.Mailbox);
        Check(PresentationSupport.Choose(PresentMode.Adaptive, PresentModes.Immediate) == PresentMode.Synced);
        Check(PresentationSupport.Choose(PresentMode.Mailbox, PresentModes.Immediate) == PresentMode.Synced);
        Check(PresentationSupport.Choose(PresentMode.Adaptive, PresentModes.Adaptive) == PresentMode.Adaptive);
        List<PresentMode> applied = [];
        var services = new AppHostServices(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { })
        {
            Presentation = PresentationHost.Desktop(new(), mode =>
            {
                applied.Add(mode);
                return PresentationSupport.Selected(PresentMode.Synced, PresentModes.Synced);
            }, () => 144)
        };
        using var game = new Probe(services, []);
        game.Initialize();
        var p = game.Presentation;
        p.Request(new(RenderRate.Cap(30), PresentMode.Immediate));
        long revision = p.Request(new(RenderRate.Cap(5), PresentMode.Mailbox));
        Check(p.PreferredCallbackRate(120) == 60 && p.PreferredCallbackRate(144) == 144);
        Check(applied.Count == 0 && p.Status.State == PresentationState.Pending);
        Check(game.Tick(TimeSpan.Zero));
        Check(applied.SequenceEqual([PresentMode.Mailbox]) && p.Status.ProcessedRevision == revision);
        Check(p.Status.State == PresentationState.Constrained && p.Status.Native.Mode == PresentMode.Synced);
        for (int i = 0; i < 1000; ++i) game.Tick(TimeSpan.FromMilliseconds(1));
        Check(p.Statistics.Draws == 6 && Math.Abs(p.Statistics.Updates - 60) <= 1 && game.Frames.DroppedTime == TimeSpan.Zero);
        game.Callback = name =>
        {
            if (name.StartsWith("draw")) p.Request(new(RenderRate.Uncapped, PresentMode.Synced, BackgroundPolicy.Limit(7)));
        };
        game.Tick(TimeSpan.FromMilliseconds(200));
        Check(p.Status.State == PresentationState.Pending && applied.Count == 1);
        game.Callback = null;
        game.Tick(TimeSpan.Zero);
        Check(applied.Count == 2 && game.RunWhenInactive);
        game.SetActive(false);
        game.Tick(TimeSpan.Zero);
        Check(p.Status.RateLimit == 7 && !game.Tick(TimeSpan.FromMilliseconds(10)));
        game.RunWhenInactive = false;
        Check(!game.Tick(TimeSpan.FromSeconds(2)));
        game.SetActive(true);
        Check(game.Tick(TimeSpan.Zero) && p.Status.Source == PacingSource.Uncapped);
        p.SurfaceChanged(true);
        Check(p.Status.State == PresentationState.Suspended);
        game.Tick(TimeSpan.Zero);
        Check(applied.Count == 3 && p.Status.SurfaceGeneration == 1);
        game.Resize(640, 360, 320, 180);
        game.Tick(TimeSpan.Zero);
        Check(applied.Count == 4 && p.Status.SurfaceGeneration == 2);
        game.SetActive(false);
        p.Request(new(RenderRate.Cap(30)));
        Check(!p.Pending && p.Status.State == PresentationState.Suspended);
        game.SetActive(true);
        Check(game.Tick(TimeSpan.Zero) && p.Status.ProcessedRevision == p.Status.Revision);

        CheckAndroidVotes();
        CheckDisplayGuard();
        DynamicRefresh();
        int starts = 0;
        double outputHz = 144, ceiling = 144;
        List<RenderRate> hints = [];
        using var callback = new VariableProbe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { })
        {
            Presentation = PresentationHost.System("Controlled", setRate: hints.Add, refresh: () => outputHz,
                beginDraw: () => starts++, ceiling: () => ceiling)
        });
        callback.Initialize();
        var system = callback.Presentation;
        system.Request(new(RenderRate.Cap(60), PresentMode.Immediate));
        Check(callback.Tick(TimeSpan.Zero) && starts == 1 && hints.Count == 1);
        Check(system.Status is { State: PresentationState.Constrained, Native.Control: PresentationControl.SystemManaged,
            RateLimit: 60, RefreshRate: 144 });
        Check(!callback.Tick(TimeSpan.FromMilliseconds(10)) && starts == 1);
        Check(callback.Tick(TimeSpan.FromMilliseconds(7)) && starts == 2 && callback.Last == TimeSpan.FromMilliseconds(17));
        Check(system.Statistics is { Draws: 2, Updates: 2, Submissions: 0 });
        outputHz = 60000d / 1001;
        system.DisplayChanged();
        callback.Tick(TimeSpan.Zero);
        Check(hints.Count == 2 && system.Status.RateLimit == outputHz);
        outputHz = 60;
        system.DisplayChanged();
        system.Request(new(RenderRate.Cap(59.94)));
        callback.Tick(TimeSpan.Zero);
        Check(system.Status.RateLimit == 59.94);
        ceiling = 30;
        system.DisplayChanged();
        callback.Tick(TimeSpan.Zero);
        Check(system.Status is { RefreshRate: 60, CallbackCeiling: 30, RateLimit: 30, State: PresentationState.Constrained });
        system.Request(new(RenderRate.Uncapped));
        callback.Tick(TimeSpan.Zero);
        Check(system.Status is { Source: PacingSource.SystemCallback, State: PresentationState.Constrained, RateLimit: null });

        int attempts = 0;
        using var retry = new Probe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { })
        {
            Presentation = PresentationHost.Desktop(new(), mode => attempts++ == 0
                ? new(PresentMode.PlatformDefault, PresentModes.None, PresentationControl.Rejected)
                : PresentationSupport.Selected(mode, PresentModes.Immediate))
        }, []);
        retry.Initialize();
        var request = new PresentationPolicy(RenderRate.Cap(141), PresentMode.Immediate);
        retry.Presentation.Request(request);
        retry.Tick(TimeSpan.Zero);
        Check(retry.Presentation.Status.State == PresentationState.Failed);
        retry.Presentation.Request(request);
        retry.Tick(TimeSpan.Zero);
        Check(attempts == 2 && retry.Presentation.Status is { State: PresentationState.Applied, RateLimit: 141,
            Native.Tearing: TearingPolicy.Allowed });
    }

    private static void CheckDisplayGuard()
    {
        double hz = 60000d / 1001;
        using var game = new Probe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { })
        {
            Presentation = PresentationHost.Desktop(new(), _ => PresentationSupport.Selected(PresentMode.Synced,
                PresentModes.Synced), () => hz, guardDisplayRate: true)
        }, []);
        game.Initialize();
        var controller = game.Presentation;
        controller.Request(new(RenderRate.FollowDisplay, PresentMode.Synced));
        Check(game.Tick(TimeSpan.Zero));
        Check(controller.Status is { Source: PacingSource.Software, Native.Control: PresentationControl.Applied }
            && controller.Status.RateLimit == hz);
        Check(!game.Tick(TimeSpan.FromMilliseconds(1)));
        // A blocking present already consumed the period. Do not add another full interval.
        Check(game.Tick(TimeSpan.FromMilliseconds(16)));
        hz = 144;
        controller.DisplayChanged();
        Check(game.Tick(TimeSpan.Zero) && controller.Status.RateLimit == 144);
        Check(game.Tick(TimeSpan.FromSeconds(1d / hz)));
        hz = 0;
        controller.DisplayChanged();
        game.Tick(TimeSpan.Zero);
        Check(controller.Status is { State: PresentationState.Constrained, RateLimit: 60, RefreshRate: null });
        controller.Request(new(RenderRate.Uncapped, PresentMode.Synced));
        Check(game.Tick(TimeSpan.Zero) && controller.Status is { Source: PacingSource.Uncapped, RateLimit: null });
    }

    private static void CheckAndroidVotes()
    {
        static float Vote(float target, params float[] modes) =>
            WindEngine.Platforms.Android.AndroidFrameRate.Vote(target, modes);
        Check(Vote(0, 120) == 0 && Vote(90) == 90);
        Check(Vote(60, 120) == 60 && Vote(90, 120) == 120 && Vote(90, 120, 90) == 90);
        Check(Vote(90, 60, 144, 120) == 120 && Vote(72, 144) == 72);
        Check(Vote(60, 119.88f) == 59.94f && Vote(120, 119.88f) == 119.88f);
        Check(Vote(90, float.NaN, 0, 60) == 60 && Vote(144, 60, 120) == 120);
    }

    private sealed class DynamicOutput : IDynamicRefresh
    {
        public bool IsForeground { get; set; }
        internal double Peak = 120;
        internal bool Available = true;
        internal readonly List<bool> Hints = [];
        public double Read(out double ceiling)
        {
            ceiling = Peak;
            return 60000d / 1001;
        }
        public bool SetBoost(bool enable)
        {
            Hints.Add(enable);
            return Available;
        }
    }

    private static void DynamicRefresh()
    {
        var output = new DynamicOutput();
        using var game = new Probe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { })
        {
            Presentation = PresentationHost.Desktop(new(), mode => PresentationSupport.Selected(mode,
                PresentModes.Synced | PresentModes.Immediate), dynamicRefresh: output)
        }, []);
        game.Initialize();
        var p = game.Presentation;
        game.Tick(TimeSpan.Zero);
        Check(output.Hints.Count == 0);
        void Request(RenderRate rate, PresentMode mode = PresentMode.Synced)
        {
            p.Request(new(rate, mode, BackgroundPolicy.Limit(15)));
            game.Tick(TimeSpan.Zero);
        }
        Request(RenderRate.Cap(120));
        Check(!p.Status.RefreshBoostRequested && output.Hints.Count == 0);
        output.IsForeground = true;
        p.VisibilityChanged();
        game.Tick(TimeSpan.Zero);
        Check(p.Status is { DynamicRefreshCeiling: 120, RefreshBoostRequested: true, RateLimit: 120,
            State: PresentationState.Applied } && p.Status.RefreshRate == 60000d / 1001);
        Request(RenderRate.FollowDisplay);
        Check(p.Status is { Source: PacingSource.Display, RateLimit: null, RefreshBoostRequested: true });
        Request(RenderRate.FollowDisplay, PresentMode.Immediate);
        Check(p.Status.RateLimit == 120 && output.Hints.SequenceEqual([true]));
        game.SetActive(false);
        Check(!p.Status.RefreshBoostRequested && output.Hints.SequenceEqual([true, false]));
        game.Tick(TimeSpan.Zero);
        Check(p.Status.RateLimit == 15);
        game.SetActive(true);
        game.Tick(TimeSpan.Zero);
        Check(p.Status.RefreshBoostRequested);
        Request(RenderRate.Cap(60));
        Check(p.Status.RateLimit == p.Status.RefreshRate && !p.Status.RefreshBoostRequested);
        Request(RenderRate.Cap(90));
        Check(p.Status.RateLimit == 90 && p.Status.RefreshBoostRequested);
        output.IsForeground = false;
        p.VisibilityChanged();
        game.Tick(TimeSpan.Zero);
        Check(!p.Status.RefreshBoostRequested && game.IsActive);
        output.IsForeground = true;
        p.VisibilityChanged();
        game.Tick(TimeSpan.Zero);
        Check(p.Status.RefreshBoostRequested);
        output.Peak = 0;
        p.DisplayChanged();
        game.Tick(TimeSpan.Zero);
        Check(p.Status is { State: PresentationState.Constrained, DynamicRefreshCeiling: null, RefreshBoostRequested: false });
        output.Peak = 120;
        output.Available = false;
        p.DisplayChanged();
        game.Tick(TimeSpan.Zero);
        Check(p.Status.State == PresentationState.Constrained && p.Status.RateLimit == p.Status.RefreshRate);
        Request(RenderRate.FollowDisplay);
        Check(p.Status is { State: PresentationState.Constrained, RefreshBoostRequested: false, DynamicRefreshCeiling: 120 });
        output.Available = true;
        Request(RenderRate.Uncapped);
        Check(p.Status.RefreshBoostRequested && p.Status.RateLimit == null);
        p.ResetTiming(true);
        Check(!p.Status.RefreshBoostRequested && p.Status.State == PresentationState.Suspended);
        game.Tick(TimeSpan.Zero);
        Check(p.Status.RefreshBoostRequested);
        game.Dispose();
        Check(!p.Status.RefreshBoostRequested && !output.Hints.Last());
    }

    internal static void Isolation()
    {
        using var a = new Probe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { }), []);
        using var b = new Probe(new(new HeadlessGraphicsDriver(new TestHost()), new EmptyInput(), new TestRegistry(), _ => { }), []);
        a.Initialize();
        b.Initialize();
        a.Resources.Mount(new TestCatalog("test", new CompiledResource[]
        {
            new("One", "one", "wind.binary", 1, new byte[] { 1 })
        }).Open());
        var asset = a.Resources.Get<BinaryResource>(new("test", "One"));
        Task<ResourceLease<BinaryResource>> loading;
        using (b.Loop.Enter()) loading = asset.LoadAsync();
        Check(!b.Loop.HasPendingWork && a.Loop.HasPendingWork);
        b.Loop.Dispose();
        Check(b.IsDisposed && !a.IsDisposed);
        for (int i = 0; i < 10 && !loading.IsCompleted; i++) a.Loop.Pump();
        using var lease = loading.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        Check(lease.Value != null);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long now;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => now;
        public void Advance(int ms) => now += ms;
    }

    private sealed class BrokenGame : Application
    {
        internal BrokenGame(AppHostServices services) : base(services) => throw new TestFailure();
        protected override void OnDraw(DrawingContext graphics, double interpolation) { }
        protected override void OnDispose() => throw new Exception("Partially constructed game received a virtual callback.");
    }

    private sealed class PartialInput : ITextInputHandler
    {
        internal int Listeners;
        public bool Enabled => false;
        public int VirtualKeyboardHeight => 0;
        public event EventHandler<TextInputReceivedEventArgs> TextInput { add => Listeners++; remove => Listeners--; }
        public event EventHandler<TextCompositionEventArgs> TextComposition { add => throw new TestFailure(); remove { } }
        public void StartTextInput(TextInputState state) { }
        public void UpdateTextInputState(TextInputState state) { }
        public void StopTextInput() { }
    }

    private sealed class TestFailure : Exception;

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }


    private sealed class Node(List<string> events) : UiNode
    {
        protected override void DrawSelf(DrawingContext g) => events.Add("ui");
    }

    private sealed class VariableProbe(AppHostServices host) : Application(host,
        new FrameScheduleOptions { IsFixedTimeStep = false })
    {
        public TimeSpan Last { get; private set; }
        protected override void OnUpdate(TimeSpan elapsed) => Last = elapsed;
        protected override void OnDraw(DrawingContext graphics, double interpolation) { }
    }

    private sealed class Probe(AppHostServices host, List<string> events) : Application(host)
    {
        internal Action<string> Callback;
        private void Record(string name)
        {
            Check(Current == this);
            events.Add(name);
            Callback?.Invoke(name);
        }
        protected override void OnInitialize()
        {
            Record("init");
            var root = new UiRoot(new Node(events) { Layout = UiLayoutSpec.Fill() }) { DrawWithManager = true };
            UI.AddRoot(root);
            root.UpdateViewport(32, 32);
        }
        protected override void OnResize() => Record("resize");
        protected override void OnSafeAreaChanged() => Record("safe area");
        protected override void OnActiveChanged(bool active) => Record(active ? "resume" : "pause");
        protected override void OnUpdate(TimeSpan step) => Record($"update {UI.Services.UpdateCount}");
        protected override void OnDraw(DrawingContext graphics, double interpolation) =>
            Record($"draw {UI.Services.UpdateCount}/{(Audio?.Device as TestAudioDevice)?.Pumps}");
        protected override void OnDispose()
        {
            Check(Loop.Lifetime.IsCancellationRequested && !Resources.IsDisposed);
            Record("dispose");
        }
    }

    private static void Check(bool value, string message = "Unexpected application state.")
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
