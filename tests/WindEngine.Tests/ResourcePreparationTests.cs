using WindEngine.App;
using WindEngine.Assets.Storage;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
using WindEngine.Resources.Loading;
using WindEngine.Build;
using WindEngine;

internal static class ResourcePreparationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static void Run()
    {
        int owner = Environment.CurrentManagedThreadId, opens = 0, closes = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var packed = new TestCatalog("demo", [TestCatalog.Image("Page", "group", 256, 256, new byte[256 * 256 * 4])]);
        var fault = new IOException("Failed bundle read");
        var storage = new LooseAssetStorage(name =>
        {
            if (!name.EndsWith(".bundle", StringComparison.Ordinal)) return packed.OpenRead(name);
            if (Environment.CurrentManagedThreadId == owner) throw new Exception("Unexpected synchronous retry.");
            int attempt = Interlocked.Increment(ref opens);
            using var source = packed.OpenRead(name);
            var bytes = new byte[source.Length];
            source.ReadExactly(bytes);
            entered.Set();
            if (!release.Wait(Timeout)) throw new TimeoutException();
            return new TrackedStream(bytes, () => Interlocked.Increment(ref closes), attempt == 1 ? fault : null);
        }) { WorkerSafe = true };
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var manager = new ResourceManager { DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed };
        manager.Register(new ImageResourceLoader(render));
        manager.MountAssetCatalog("demo", "demo.catalog", storage);
        var page = manager.Get<Image>(new("demo", "Page"));
        using var first = page.BeginPreload();
        using var second = page.BeginPreload();
        using var cancelled = page.BeginPreload();
        try
        {
            if (first.Advance(TimeSpan.Zero) || !entered.Wait(Timeout) || second.Advance(TimeSpan.Zero) || cancelled.Advance(TimeSpan.Zero))
                throw new Exception("A worker crossed the read barrier.");
            Task.Run(() => Expect<InvalidOperationException>(cancelled.Dispose)).GetAwaiter().GetResult();
            cancelled.Dispose();
        }
        finally { release.Set(); }
        foreach (var handle in new[] { first, second })
        {
            try { handle.Advance(Timeout); throw new Exception("Fault not delivered."); }
            catch (IOException error) when (error == fault) { }
        }
        if (manager.CaptureResidency("demo").Single().Statistics is not
            { FailedLoadCount: 1, LoadCount: 0, BackgroundReadCount: 1 } || manager.CapturePreparation().PendingCount != 0)
            throw new Exception("A shared worker failure must be counted exactly once.");
        if (opens != 1 || closes != 1 || page.Entry.Leases != 0)
            throw new Exception("Fault caused duplicate I/O or leaked a lease.");
        using (var retry = page.BeginPreload())
            if (!retry.Advance(Timeout) || page.Value.Width != 256 || opens != 2 || closes != 2)
                throw new Exception("A failed preparation poisoned a later read.");

        var history = manager.CaptureResidency("demo").Single().Statistics;
        if (history is not { FailedLoadCount: 1, LoadCount: 1, UnloadCount: 1, BackgroundReadCount: 2 } ||
            history.TotalBackgroundReadTime <= TimeSpan.Zero || history.TotalLoadTime != history.LastLoadTime)
            throw new Exception("The retry lost the earlier failure or worker timing.");
        entered.Reset();
        release.Reset();
        using var loop = new AppLoop();
        using var cancel = new CancellationTokenSource();
        Task<ResourceLease<Image>> loading, shared;
        using (loop.Enter())
        {
            loading = page.LoadAsync(cancel.Token);
            shared = page.LoadAsync();
        }
        try
        {
            loop.Pump();
            if (!entered.Wait(Timeout)) throw new TimeoutException();
            manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Off;
            var active = manager.CapturePreparation();
            if (active.PendingCount != 1 || active.ReservedBytes <= 0 || active.StartedCount != 0)
                throw new Exception("Diagnostics reset must preserve active reservations.");
            manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed;
            cancel.Cancel();
            PumpUntil(loop, loading);
            if (!loading.IsCanceled || shared.IsCompleted) throw new Exception("Cancelled the wrong subscriber.");
            loop.Dispose();
            if (!shared.IsCanceled) throw new Exception("Shutdown left a waiter behind.");
        }
        finally
        {
            var pending = manager.CapturePreparation();
            release.Set();
            if (pending.PendingCount != 1 || pending.ReservedBytes <= 0)
                throw new Exception("A cancelled running read must stay charged through cleanup.");
        }
        manager.Unmount("demo");
        if (manager.CapturePreparation() is not { PendingCount: 0, ReservedBytes: 0, StartedCount: 0 })
            throw new Exception("Unmount did not drain preparation reservations.");
        if (opens != 3 || closes != 3 || page.Entry.Leases != 0)
            throw new Exception("Shutdown left a stream or lease behind.");
        Expect<InvalidOperationException>(() => page.Load());
        Expect<InvalidOperationException>(() => page.CaptureResidency());
    }

    public static void IdleBuffers()
    {
        ResourceManager.TrimIdleDecodeBuffers();
        using var active = AssetDecodeBuffers.Allocate(5, 256, borrow: true);
        active.WritableBytes.Fill(37);
        using (AssetDecodeBuffers.Allocate(7, 512, borrow: true)) { }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (ResourceManager.IdleDecodeBufferBytes != 512 || AssetDecodeBuffers.TrimExpired(now) != 0)
            throw new Exception("A freshly returned buffer must be available for reuse.");
        if (AssetDecodeBuffers.TrimExpired(now + 60L * System.Diagnostics.Stopwatch.Frequency) != 512 ||
            ResourceManager.IdleDecodeBufferBytes != 0 || ResourceManager.TrimIdleDecodeBuffers() != 0 ||
            active.Bytes.Length != 5 || active.Bytes.Span[4] != 37)
            throw new Exception("Only idle buffers past the time limit may be reclaimed.");
        active.Dispose();
        if (ResourceManager.TrimIdleDecodeBuffers() != 256 || ResourceManager.IdleDecodeBufferBytes != 0)
            throw new Exception("Explicit pool trimming must account for capacity.");
    }

    public static void Budget()
    {
        const int bytes = 256 * 256 * 4;
        var packed = new TestCatalog("demo", [
            TestCatalog.Image("A", "scene", 256, 256, new byte[bytes]),
            TestCatalog.Image("B", "scene", 256, 256, new byte[bytes])
        ], compress: false);
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        foreach (long budget in new long[] { bytes - 1, bytes, bytes * 2 })
        {
            var storage = new LooseAssetStorage(packed.OpenRead) { WorkerSafe = true };
            using var manager = new ResourceManager();
            if (manager.BackgroundPreparationBudgetBytes != 64L << 20) throw new Exception("Default budget changed.");
            Expect<ArgumentOutOfRangeException>(() => manager.BackgroundPreparationBudgetBytes = 0);
            manager.BackgroundPreparationBudgetBytes = budget;
            manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Basic;
            manager.Register(new ImageResourceLoader(render));
            manager.MountAssetCatalog("demo", "demo.catalog", storage);
            var root = manager.Get<Image>(new("demo", "A"));
            using var view = manager.CreateView();
            if (view.CapturePreparation().BudgetBytes != budget) throw new Exception("View lost its initial budget.");
            using var group = root.BeginGroupPreload();
            if (!group.Advance(Timeout)) throw new TimeoutException();
            var stats = manager.CapturePreparation();
            int peak = budget >= 2 * bytes ? 2 : 1;
            if (stats.PeakPendingCount != peak || stats.PeakReservedBytes != peak * bytes ||
                stats.OversizedCount != (budget < bytes ? 2 : 0) || stats.StartedCount != 2 ||
                stats.PendingCount != 0 || stats.ReservedBytes != 0)
                throw new Exception($"Invalid worker accounting {stats}.");
            var loaded = manager.CaptureResidency("demo");
            if (loaded.Any(x => x.PreloadLeaseCount != 1 || x.LeaseCount != 1 ||
                x.Statistics is not { BackgroundReadCount: 1, SynchronousReadCount: 0 } ||
                x.Statistics.TotalBackgroundReadTime != default || x.Statistics.TotalLoadTime != default))
                throw new Exception("Incomplete preload snapshot.");
            using var shared = view.Get<Image>(root.Id).BeginGroupPreload();
            if (shared.Advance(TimeSpan.Zero)) throw new Exception("Advanced past the first member.");
            group.Dispose();
            if (!shared.Advance(Timeout) || view.CapturePreparation().StartedCount != 0 ||
                view.CaptureResidency("demo").Any(x => !x.IsShared || x.ResidentTextureBytes != 0 || x.PreloadLeaseCount != 1) ||
                manager.CaptureResidency("demo").Any(x => x.PreloadLeaseCount != 0 || x.LeaseCount != 1 || x.Statistics.ReuseCount != 1))
                throw new Exception("An unchanged view re-read a live texture or lost the lookahead pin.");
            shared.Dispose();
            if (manager.CaptureResidency("demo").Any(x => x.IsLoaded || x.Statistics.UnloadCount != 1) ||
                loaded.Any(x => x.Statistics.UnloadCount != 0))
                throw new Exception("Last view release leaked resources or changed a prior snapshot.");
            manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Off;
            using var untracked = root.BeginGroupPreload();
            if (!untracked.Advance(Timeout) || root.Entry.Statistics != null || !root.CaptureResidency().IsLoaded ||
                manager.CapturePreparation() is not { StartedCount: 0, PeakPendingCount: 0, ReservedBytes: 0 })
                throw new Exception("Off must keep the preload queue working without cumulative metrics.");
        }
    }

    private static void PumpUntil(AppLoop loop, Task work)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!work.IsCompleted)
        {
            if (watch.Elapsed > Timeout) throw new TimeoutException();
            loop.Pump();
            Thread.Yield();
        }
    }

    public static void PriorityAndFrames()
    {
        var catalog = new TestCatalog("demo", new CompiledResource[]
        {
            new("A", "level", "wind.binary", 1, new byte[] { 1 }),
            new("B", "level", "wind.binary", 1, new byte[] { 2 }),
            new("C", "menu", "wind.binary", 1, new byte[] { 3 })
        });
        using (var manager = new ResourceManager { BackgroundPreparation = false })
        {
            manager.Register(new BinaryResourceLoader());
            manager.Mount(catalog.Open());
            using var view = manager.CreateView();
            var a = manager.Get<BinaryResource>(new("demo", "A"));
            var c = view.Get<BinaryResource>(new("demo", "C"));
            if (manager.PreloadFrameBudget != TimeSpan.MaxValue) throw new Exception("Default frame cap changed.");
            Expect<ArgumentOutOfRangeException>(() => manager.PreloadFrameBudget = TimeSpan.Zero);
            Expect<ArgumentOutOfRangeException>(() => a.BeginPreload((ResourceLoadPriority)99));
            manager.PreloadFrameBudget = TimeSpan.FromTicks(1);
            using var low = a.BeginGroupPreload(ResourceLoadPriority.Background);
            using var high = c.BeginPreload(ResourceLoadPriority.High);
            if (low.Advance(TimeSpan.Zero) || high.LoadedCount != 1 || low.LoadedCount != 0 || !high.Advance(Timeout))
                throw new Exception("A later high priority view must win the first slot.");
            if (low.Advance(Timeout) || low.LoadedCount != 0) throw new Exception("View did not charge the root frame.");
            manager.BeginPreloadFrame();
            if (low.Advance(Timeout) || low.LoadedCount != 1 || low.Advance(TimeSpan.Zero))
                throw new Exception("Per-call time or a zero budget bypassed the global frame limit.");
            manager.BeginPreloadFrame();
            if (!low.Advance(Timeout)) throw new Exception("New frame failed to resume the group.");
        }

        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        app.Initialize();
        app.Resize(32, 32, 32, 32);
        app.Resources.Mount(catalog.Open());
        app.Resources.BackgroundPreparation = false;
        app.Resources.PreloadFrameBudget = TimeSpan.FromTicks(1);
        Expect<InvalidOperationException>(app.Resources.BeginPreloadFrame);
        var background = app.Resources.Get<BinaryResource>(new("demo", "A"));
        var urgent = app.Resources.Get<BinaryResource>(new("demo", "C"));
        var deferred = background.LoadAsync(ResourceLoadPriority.Background, default);
        var immediate = urgent.LoadAsync(ResourceLoadPriority.High, default);
        PumpUntil(app.Loop, immediate);
        using var first = immediate.GetAwaiter().GetResult();
        using var cancel = new CancellationTokenSource();
        var cancelled = app.Resources.Get<BinaryResource>(new("demo", "B")).LoadAsync(cancel.Token);
        for (int i = 0; i < 5; i++) app.Loop.Pump();
        if (deferred.IsCompleted || background.CaptureResidency().IsLoaded || cancelled.IsCompleted)
            throw new Exception("An extra pump incorrectly replenished the frame.");
        cancel.Cancel();
        PumpUntil(app.Loop, cancelled);
        if (!cancelled.IsCanceled) throw new Exception("Budget wait ignored cancellation.");
        app.Tick(TimeSpan.FromMilliseconds(16));
        PumpUntil(app.Loop, deferred);
        using var second = deferred.GetAwaiter().GetResult();
        if (second.Value.Bytes.Span[0] != 1) throw new Exception("Incorrect asynchronous lease.");
    }

    public static void LeaseGroups()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        app.Initialize();
        app.Resources.Mount(new TestCatalog("demo", [
            new("A", "level", "wind.binary", 1, new byte[] { 1 }),
            new("B", "level", "wind.binary", 1, new byte[] { 2 })
        ]).Open());
        var a = app.Resources.Get<BinaryResource>(new("demo", "A"));
        var b = app.Resources.Get<BinaryResource>(new("demo", "B"));
        using var left = new ResourceLeaseGroup();
        using var right = new ResourceLeaseGroup();
        var task = left.LoadAsync(a, ResourceLoadPriority.High);
        PumpUntil(app.Loop, task);
        var value = task.GetAwaiter().GetResult();
        if (value != left.Load(a) || left.Own(a.Load()) != value || left.Count != 1 || a.CaptureResidency().LeaseCount != 1)
            throw new Exception("Duplicate resource lease.");
        if (right.Load(a) != value || a.CaptureResidency().LeaseCount != 2) throw new Exception("Missing shared lease.");
        var abandoned = left.LoadAsync(b);
        left.Dispose();
        left.Dispose();
        PumpUntil(app.Loop, abandoned);
        if (!abandoned.IsCanceled || b.CaptureResidency().IsLoaded || a.CaptureResidency().LeaseCount != 1)
            throw new Exception("Group disposal leaked pending work or invalidated another group.");
        Expect<ObjectDisposedException>(() => left.Load(a));
        right.Dispose();
        if (a.CaptureResidency().IsLoaded) throw new Exception("Last group did not release its lease.");
    }

    public static void MemoryPressure()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        app.Initialize();
        app.Resize(32, 32, 32, 32);
        var manager = app.Resources;
        manager.Mount(new TestCatalog("demo", [
            new("A", "level", "wind.binary", 1, new byte[] { 1 }),
            new("B", "level", "wind.binary", 1, new byte[] { 2 })
        ]).Open());
        using var view = manager.CreateView();
        var a = view.Get<BinaryResource>(new("demo", "A"));
        var b = manager.Get<BinaryResource>(new("demo", "B"));
        using var held = AssetDecodeBuffers.Allocate(5, 256, borrow: true);
        held.WritableBytes.Fill(42);
        using (AssetDecodeBuffers.Allocate(7, 512, borrow: true)) { }
        manager.SetMemoryPressure(GraphicsMemoryPressure.High);
        if (ResourceManager.IdleDecodeBufferBytes != 0 || held.Bytes.Span[0] != 42)
            throw new Exception("Trimming affected borrowed memory.");
        using var target = app.Render.BorrowRenderTarget(16, 16);
        app.Render.Memory.BudgetBytes = 10;
        app.Tick(TimeSpan.FromMilliseconds(16));
        if (manager.MemoryPressure != GraphicsMemoryPressure.OverBudget) throw new Exception("Device pressure ignored.");
        using var low = a.BeginPreload(ResourceLoadPriority.Background);
        if (low.Advance(Timeout) || low.LoadedCount != 0) throw new Exception("Background view was not suspended.");
        var deferred = a.LoadAsync(ResourceLoadPriority.Background, default);
        using var cancel = new CancellationTokenSource();
        var stopped = a.LoadAsync(ResourceLoadPriority.Background, cancel.Token);
        var urgent = b.LoadAsync(ResourceLoadPriority.High, default);
        PumpUntil(app.Loop, urgent);
        using var active = urgent.GetAwaiter().GetResult();
        cancel.Cancel();
        PumpUntil(app.Loop, stopped);
        if (!stopped.IsCanceled || deferred.IsCompleted || a.CaptureResidency().IsLoaded)
            throw new Exception("Suspended request ran or missed cancellation.");
        manager.SetMemoryPressure(GraphicsMemoryPressure.OverBudget);
        app.Render.Memory.BudgetBytes = 1L << 30;
        app.Tick(TimeSpan.FromMilliseconds(16));
        if (low.Advance(Timeout)) throw new Exception("Device recovery overrode the host pressure.");
        manager.SetMemoryPressure(GraphicsMemoryPressure.Normal);
        PumpUntil(app.Loop, deferred);
        using var resumed = deferred.GetAwaiter().GetResult();
        if (!low.Advance(Timeout) || resumed.Value.Bytes.Span[0] != 1 || active.Value.Bytes.Span[0] != 2)
            throw new Exception("Pressure recovery lost an active lease.");
    }

    public static void PriorityWorkers()
    {
        const int bytes = 256 * 256 * 4;
        var packed = new TestCatalog("demo", [
            TestCatalog.Image("A", "level", 256, 256, new byte[bytes]),
            TestCatalog.Image("B", "menu", 256, 256, new byte[bytes])
        ], compress: false);
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var manager = new ResourceManager { BackgroundPreparationBudgetBytes = bytes };
        manager.Register(new ImageResourceLoader(render));
        manager.MountAssetCatalog("demo", "demo.catalog", new LooseAssetStorage(packed.OpenRead) { WorkerSafe = true });
        using var low = manager.Get<Image>(new("demo", "A")).BeginPreload(ResourceLoadPriority.Background);
        using var high = manager.Get<Image>(new("demo", "B")).BeginPreload(ResourceLoadPriority.High);
        low.Advance(TimeSpan.Zero);
        if ((high.PendingPreparation == null && high.LoadedCount == 0) || low.PendingPreparation != null)
            throw new Exception("A low priority worker took the only available reservation.");
        if (!high.Advance(Timeout) || !low.Advance(Timeout)) throw new TimeoutException();
    }

    public static void PriorityFailure()
    {
        using var manager = new ResourceManager { BackgroundPreparation = false };
        var package = new TransientPackage();
        manager.Mount(package);
        manager.Register(package);
        using var view = manager.CreateView();
        using var low = manager.Get<object>(new("demo", "value")).BeginPreload(ResourceLoadPriority.Background);
        using var high = view.Get<object>(new("demo", "value")).BeginPreload(ResourceLoadPriority.High);
        package.DuringLoad = () => throw new IOException("priority failure");
        if (low.Advance(TimeSpan.Zero)) throw new Exception("Skipped a failing urgent request.");
        package.DuringLoad = null;
        if (!low.Advance(TimeSpan.Zero)) throw new Exception("Failure blocked unrelated work.");
        Expect<IOException>(() => high.Advance(TimeSpan.Zero));
        low.Dispose();
        if (package.Releases != 2 || package.Unloads != 1) throw new Exception("Leaked a failed priority request.");
    }

    public static void Lifetime()
    {
        using var manager = new ResourceManager();
        using var loop = new AppLoop();
        using var scope = loop.Enter();
        using var cancel = new CancellationTokenSource();
        var package = new TransientPackage();
        manager.Mount(package);
        manager.Register(package);
        var value = manager.Get<object>(new("demo", "value"));
        if (value.Bundle != "main") throw new Exception("Lost declared bundle.");
        using (value.Load())
        {
            if (value.Entry.Payload != null || package.Releases != 1) throw new Exception("Retained transient bytes.");
            Expect<ObjectDisposedException>(() => package.Last.OpenRead());
        }
        package.Last.Dispose();
        if (package.Releases != 1 || package.Unloads != 1) throw new Exception("Double release.");
        package.FailRelease = true;
        Expect<IOException>(() => value.Load());
        if (package.Releases != 2 || package.Unloads != 2 || value.Entry.Leases != 0)
            throw new Exception("Failure while releasing a transient input leaked the decoded object.");
        package.FailRelease = false;
        package.DuringLoad = cancel.Cancel;
        var task = value.LoadAsync(cancel.Token);
        PumpUntil(loop, task);
        if (!task.IsCanceled || value.Entry.Leases != 0 || package.Releases != 3 || package.Unloads != 3)
            throw new Exception("Cancellation during the final load orphaned a lease.");

        int released = 0;
        using var streamed = ResourcePayload.FromStreamFactory(() => new MemoryStream([1, 2]), () => released++);
        using var left = streamed.OpenRead();
        using var right = streamed.OpenRead();
        streamed.Dispose();
        Expect<ObjectDisposedException>(() => streamed.OpenRead());
        if (left.ReadByte() != 1 || right.ReadByte() != 1 || released != 1)
            throw new Exception("Streamed cursors must stay independent and caller-owned.");

        var cursor = new TrackedStream([1], () => package.Closed++, null);
        Expect<InvalidDataException>(() => new AssetReadStream(cursor, 1, 2));
        if (package.Closed != 1) throw new Exception("A failed range check leaked the owned cursor.");
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private sealed class TrackedStream(byte[] bytes, Action close, IOException error) : MemoryStream(bytes, writable: false)
    {
        public override int Read(Span<byte> buffer) => error != null ? throw error : base.Read(buffer);
        protected override void Dispose(bool disposing)
        {
            if (disposing) close();
            base.Dispose(disposing);
        }
    }

    private sealed class TransientPackage : IResourcePackage, IResourceLoader<object>
    {
        internal int Releases, Unloads, Closed;
        internal ResourcePayload Last;
        internal bool FailRelease;
        internal Action DuringLoad;
        public string Name => "demo";
        public string Type => "test.transient";
        public int FormatVersion => 1;
        public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
            [new(new("demo", "value"), "test.transient", 1, "group", "path", bundle: "main")];

        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage)
        {
            if (usage != PayloadUsage) throw new Exception("Loader usage was ignored.");
            return Last = new(new byte[] { 17 }, () =>
            {
                Releases++;
                if (FailRelease) throw new IOException();
            });
        }

        public object Load(ResourceLoadContext context, ResourcePayload payload)
        {
            using var one = payload.OpenRead();
            using var two = payload.OpenRead();
            if (one.ReadByte() != 17 || two.ReadByte() != 17) throw new Exception("Shared stream position.");
            DuringLoad?.Invoke();
            return new object();
        }

        public void Unload(object asset) => Unloads++;
        public void Dispose() { }
    }
}
