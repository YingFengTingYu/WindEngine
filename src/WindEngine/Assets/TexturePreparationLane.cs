namespace WindEngine.Assets;

// Scheduled only for a staged group. A lane holds at most one stream and one prepared
// texture until the owning thread consumes it; cross-group work shares the same limit.
internal sealed class TexturePreparationLane : IDisposable
{
    private readonly AssetDecodeBuffers buffers = new();
    internal ResourceGroupPreload Owner { get; private set; }
    internal int Index { get; private set; }
    internal long ReservedBytes { get; private set; }
    private const long ConcurrentBytes = 64L << 20;
    private Task<ResourcePayload> pending;
    private AssetPackage sourcePackage;

    internal bool FinishDiscard(TimeSpan remaining)
    {
        if (Owner != null || pending == null || !Ready(remaining)) return false;
        pending = null;
        sourcePackage = null;
        ReservedBytes = 0;
        return true;
    }
    internal bool Busy => pending != null && (Owner != null || !pending.IsCompleted);
    internal static bool Eligible(AssetPackage package, ResourceDescriptor descriptor, out AssetBlob blob, out AssetTextureInfo info)
    {
        info = null; blob = null;
        if (!package.WorkerSafe) return false;
        blob = package.Describe(descriptor, out info);
        return info != null && (blob.Length >= 128 * 1024 || info.Encoding != "rgba8888");
    }

    internal bool Start(ResourceGroupPreload owner, int index, AssetPackage package, ResourceDescriptor descriptor, ImageResourceLoader loader,
        long alreadyReserved, out bool deferred)
    {
        deferred = false;
        if (!Eligible(package, descriptor, out var blob, out var info)) return false;
        var plan = loader.Plan(info, blob.Length);
        long bytes = plan.Capacity + (blob.Zstd ? (long)blob.StoredLength : 0);
        if (plan.CacheEncoding != null)
        {
            bytes += blob.Length;
            var first = info.Mips[0];
            long blocks = (long)((first.Width + 3) / 4) * ((first.Height + 3) / 4) * 16;
            if (info.Encoding == "etc1s")
                bytes += blocks + (2 << 20); // Unpacked selectors and shared entropy tables, including alpha.
            if (info.Encoding == "uastc" && plan.CacheEncoding is not ("astc4x4" or "bc7" or "etc2-rgba" or "bc3"))
            {
                bytes += blocks;
                if (plan.CacheEncoding != "rgba4444") bytes += 4L * first.Width * first.Height;
            }
        }
        if (alreadyReserved != 0 && alreadyReserved + bytes > ConcurrentBytes)
        {
            deferred = true;
            return false;
        }
        pending = Task.Run(() => package.ReadPrepared(plan, loader, buffers, blob, info));
        sourcePackage = package;
        Owner = owner; Index = index; ReservedBytes = bytes;
        return true;
    }

    internal Task Completion => pending;

    internal bool Ready(TimeSpan remaining)
    {
        if (pending == null || pending.IsCompleted) return true;
        if (remaining <= TimeSpan.Zero) return false;
        try { return pending.Wait(remaining.TotalMilliseconds >= int.MaxValue ? int.MaxValue : (int)Math.Ceiling(remaining.TotalMilliseconds)); }
        catch (AggregateException) { return true; } // Take unwraps the original failure.
    }

    internal ResourcePayload Take()
    {
        try { return pending.GetAwaiter().GetResult(); }
        finally { pending = null; sourcePackage = null; Owner = null; ReservedBytes = 0; }
    }

    internal void Discard()
    {
        if (Owner == null || pending == null) return;
        Owner = null;
        pending = pending.ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully) task.Result.Dispose();
            else _ = task.Exception;
            return (ResourcePayload)null;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal void FinishPackage(IResourcePackage package)
    {
        if (sourcePackage != null && ReferenceEquals(sourcePackage, package)) DrainDiscard();
    }

    private void DrainDiscard()
    {
        if (pending == null) return;
        // Discard's continuation only releases CPU storage. It never dispatches to the render thread.
        pending.GetAwaiter().GetResult();
        pending = null;
        sourcePackage = null;
        ReservedBytes = 0;
    }

    public void Dispose()
    {
        Discard();
        try { DrainDiscard(); }
        finally { buffers.Dispose(); }
    }
}
