using WindEngine.Resources.Loaders;
using WindEngine.Resources;

internal static class ResourcePackageTests
{
    internal static void Run()
    {
        using var manager = new ResourceManager();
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
            if (lease.Value.Bytes.Span[0] != 'B') throw new Exception("Incorrect payload.");
        }
        using (var preload = reference.BeginPreload())
        {
            if (!preload.Advance(TimeSpan.Zero) || package.Reads != 3 || package.Releases != 2)
                throw new Exception("Single-resource preload did not acquire exactly one resource.");
        }
        if (package.Releases != 3) throw new Exception("Custom package payloads were not released.");
        using var input = new MemoryStream([1, 2, 3]) { Position = 1 };
        using var copy = ResourcePayload.ReadFrom(input);
        if (!copy.Bytes.Span.SequenceEqual(new byte[] { 2, 3 }) || !input.CanRead)
            throw new Exception("ReadFrom must copy only the remaining bytes and leave the stream open.");
    }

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
