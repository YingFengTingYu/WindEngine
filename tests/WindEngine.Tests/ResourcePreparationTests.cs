using WindEngine.App;
using WindEngine.Assets.Storage;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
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
        using var manager = new ResourceManager();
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
        if (opens != 1 || closes != 1 || page.Entry.Leases != 0)
            throw new Exception("Fault caused duplicate I/O or leaked a lease.");
        using (var retry = page.BeginPreload())
            if (!retry.Advance(Timeout) || page.Value.Width != 256 || opens != 2 || closes != 2)
                throw new Exception("A failed preparation poisoned a later read.");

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
            cancel.Cancel();
            PumpUntil(loop, loading);
            if (!loading.IsCanceled || shared.IsCompleted) throw new Exception("Cancelled the wrong subscriber.");
            loop.Dispose();
            if (!shared.IsCanceled) throw new Exception("Shutdown left a waiter behind.");
        }
        finally { release.Set(); }
        manager.Unmount("demo");
        if (opens != 3 || closes != 3 || page.Entry.Leases != 0)
            throw new Exception("Shutdown left a stream or lease behind.");
        Expect<InvalidOperationException>(() => page.Load());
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
