using WindEngine.Resources.Loaders;
using WindEngine.Resources;

internal static class ResourcePackageTests
{
    internal static void Run()
    {
        using var manager = new ResourceManager { DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed };
        var package = new MemoryPackage();
        manager.Mount(package);
        manager.Register(new BinaryResourceLoader());
        if (manager.TryGet<BinaryResource>(new("demo", "absent"), out _))
            throw new Exception("Unexpected resource in custom package.");
        var reference = manager.Get<BinaryResource>(new("demo", "A"));
        using (var preload = reference.BeginGroupPreload())
        {
            if (preload.Advance(TimeSpan.Zero) || !preload.Advance(TimeSpan.Zero))
                throw new Exception("Group preload must advance one member at a time.");
            using var lease = manager.Load<BinaryResource>("demo", "B");
            var members = manager.CaptureResidency("demo");
            if (package.Reads != 2 || members[0].LeaseCount != 1 || members[1].LeaseCount != 2 || members[2].IsLoaded)
                throw new Exception("Incorrect group membership or lease count.");
            if (members[1] is not { Group: "scene", Bundle: "scene", PreloadLeaseCount: 1, RetainedPayloadBytes: 1,
                Statistics: { LoadCount: 1, ReuseCount: 1 } } || members[2].Statistics.LoadCount != 0)
                throw new Exception("Incorrect retained payload or attribution.");
            if (lease.Value.Bytes.Span[0] != 'B') throw new Exception("Incorrect payload.");
        }
        using (var preload = reference.BeginPreload())
        {
            if (!preload.Advance(TimeSpan.Zero) || package.Reads != 3 || package.Releases != 2)
                throw new Exception("Single-resource preload did not acquire exactly one resource.");
        }
        if (package.Releases != 3) throw new Exception("Custom package payloads were not released.");
        var released = reference.CaptureResidency();
        if (released != manager.CaptureResidency("demo")[0] || released.Statistics.SynchronousReadCount != 2 ||
            released.Statistics.TotalSynchronousReadTime > released.Statistics.TotalLoadTime)
            throw new Exception("Single-resource timing does not match the package.");
        if (released is not { IsLoaded: false, RetainedPayloadBytes: 0, PreloadLeaseCount: 0,
            Statistics: { LoadCount: 2, UnloadCount: 2 } } ||
            released.Statistics.MaxLoadTime > released.Statistics.TotalLoadTime)
            throw new Exception("Unloaded entries must keep timing history and clear bytes.");
        using var input = new MemoryStream([1, 2, 3]) { Position = 1 };
        using var copy = ResourcePayload.ReadFrom(input);
        if (!copy.Bytes.Span.SequenceEqual(new byte[] { 2, 3 }) || !input.CanRead)
            throw new Exception("ReadFrom must copy only the remaining bytes and leave the stream open.");
    }

    internal static void Diagnostics()
    {
        using var manager = new ResourceManager { DiagnosticsLevel = ResourceDiagnosticsLevel.Off, TraceLeaseStacks = true };
        var package = new MemoryPackage();
        manager.Mount(package);
        manager.Register(new BinaryResourceLoader());
        using var view = manager.CreateView();
        var item = manager.Get<BinaryResource>(new("demo", "A"));
        using (var first = item.Load())
        {
            var state = item.CaptureResidency();
            if (item.Entry.Statistics != null || manager.CaptureLeases().Length != 0 ||
                state is not { LeaseCount: 1, IsLoaded: true, RetainedPayloadBytes: 1 })
                throw new Exception("Off must keep ownership and payload data without profiling.");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
                if (!ReferenceEquals(item.CaptureResidency().Statistics, state.Statistics))
                    throw new Exception("Off allocated a new statistics snapshot.");
            if (GC.GetAllocatedBytesForCurrentThread() != before) throw new Exception("Off snapshot allocated.");
        }

        manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Basic;
        using (var loaded = item.Load())
        using (var reused = item.Load())
        {
            var basic = item.CaptureResidency().Statistics;
            if (basic is not { LoadCount: 1, ReuseCount: 1, SynchronousReadCount: 1 } ||
                basic.LastLoadTime != default || basic.TotalSynchronousReadTime != default ||
                view.DiagnosticsLevel != ResourceDiagnosticsLevel.Basic || manager.CaptureLeases().Length != 0)
                throw new Exception("Basic must count without timers or stack traces.");
        }

        manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed;
        manager.TraceLeaseStacks = false;
        using (var direct = item.Load())
        {
            if (manager.CaptureLeases() is not [{ Kind: ResourceLeaseKind.Direct, StackTrace: null }])
                throw new Exception("Unexpected default stack capture.");
            manager.TraceLeaseStacks = true;
            using (var borrowed = view.Get<BinaryResource>(item.Id).Load())
            {
                if (!manager.CaptureLeases().Any(x => x.Kind == ResourceLeaseKind.View && x.Id == item.Id) ||
                    view.CaptureLeases() is not [{ Kind: ResourceLeaseKind.Direct, IsAbandoned: false, StackTrace.Length: > 0 }])
                    throw new Exception("Missing view lease origin.");
            }
            using (var group = item.BeginGroupPreload())
            {
                if (!group.Advance(TimeSpan.FromSeconds(1))) throw new TimeoutException();
                var pins = manager.CaptureLeases().Where(x => x.Kind == ResourceLeaseKind.Preload).ToArray();
                if (pins.Length != 2 || pins.Any(x => x.Owner != item.Id || string.IsNullOrEmpty(x.StackTrace)))
                    throw new Exception("Missing preload attribution.");
            }
            if (manager.CaptureLeases().Length != 1 || view.CaptureLeases().Length != 0)
                throw new Exception("Released pins survived in the tracker.");
            manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Off;
            if (manager.CaptureLeases().Length != 0 || item.Entry.Statistics != null ||
                direct.Value.Bytes.Length != 1 || view.DiagnosticsLevel != ResourceDiagnosticsLevel.Off)
                throw new Exception("Disabling diagnostics must clear history without unloading.");
        }
        try { manager.DiagnosticsLevel = (ResourceDiagnosticsLevel)37; throw new Exception("Accepted invalid level."); }
        catch (ArgumentOutOfRangeException) { }

        view.Dispose();
        manager.DiagnosticsLevel = ResourceDiagnosticsLevel.Detailed;
        Abandon(item);
        GC.Collect();
        if (manager.CaptureLeases() is not [{ IsAbandoned: true }] || item.CaptureResidency().LeaseCount != 1)
            throw new Exception("Tracker retained a lost lease or silently unloaded it.");
        manager.Shutdown();
        if (package.Reads != package.Releases) throw new Exception("Shutdown leaked a tracked payload.");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Abandon(ResourceRef<BinaryResource> item) => _ = item.Load();

    private sealed class MemoryPackage : IResourcePackage
    {
        public string Name => "demo";
        public int Reads, Releases;
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
        [
            new(new("demo", "A"), "wind.binary", 1, "scene", "A"),
            new(new("demo", "B"), "wind.binary", 1, "scene", "B"),
            new(new("demo", "C"), "wind.binary", 1, "other", "C")
        ];

        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained)
        {
            Reads++;
            return new(new byte[] { (byte)descriptor.Path[0] }, () => Releases++);
        }

        public void Dispose() { }
    }
}
