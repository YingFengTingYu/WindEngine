using WindEngine.Graphics.Imaging;

namespace WindEngine.Graphics.Rendering;

public readonly record struct RenderTargetPoolStatistics(long Hits, long Misses, long Evictions,
    int InUse, int Idle, long InUseBytes, long IdleBytes);

/// <summary>Exclusive temporary storage. Finish drawing and sampling before disposing this lease.
/// Contents are undefined on arrival. Clear or overwrite before sampling. Never dispose Image yourself.</summary>
public sealed class RenderTargetLease : IDisposable
{
    private readonly RenderTargetPool owner;
    private readonly long generation;
    private DeviceImage? image;
    internal RenderTargetLease(RenderTargetPool owner, DeviceImage image)
    {
        this.owner = owner;
        generation = owner.Generation;
        this.image = image;
    }
    /// <summary>True if the device was reset since acquisition. Redraw before sampling again.</summary>
    public bool WasReset => generation != owner.Generation;

    public DeviceImage Image => image is { IsDisposed: false } ? image :
        throw new ObjectDisposedException(nameof(RenderTargetLease));

    public void Dispose()
    {
        if (image == null) return;
        owner.Return(image, WasReset);
        image = null;
    }
}

/// <summary>Render-thread cache of exact-size, single-color targets belonging to one context.</summary>
public sealed class RenderTargetPool
{
    private readonly RenderContext context;
    private readonly List<(DeviceImage Image, long Frame)> idle = new();
    private readonly HashSet<DeviceImage> live = new();
    private long frame, hits, misses, evictions, idleBytes, activeBytes;
    private long limit = 64L << 20;
    private int age = 120;
    private bool resetting;
    internal long Generation { get; private set; }

    internal RenderTargetPool(RenderContext context) => this.context = context;

    /// <summary>Soft limit on reusable storage. Set to zero to disable retention.</summary>
    public long MaxIdleBytes
    {
        get => limit;
        set
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            limit = value;
            TrimExcess(false);
        }
    }

    /// <summary>Frames of inactivity before eviction. Zero disables age-based eviction.</summary>
    public int IdleFrames
    {
        get => age;
        set => age = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public RenderTargetPoolStatistics Statistics => new(hits, misses, evictions, live.Count, idle.Count, activeBytes, idleBytes);

    internal RenderTargetLease Borrow(int width, int height, bool enableMsaa)
    {
        BclCompat.ThrowIfDisposed(context.IsDisposed, context);
        if (resetting) throw new InvalidOperationException("Cannot borrow a render target during device reset.");
        int samples = enableMsaa ? IMultisampleRenderTargetDriver.SampleCount : 1;
        for (int i = idle.Count - 1; i >= 0; i--)
        {
            var (image, lastUse) = idle[i];
            if (image.Width != width || image.Height != height || image.RequestedSampleCount != samples) continue;
            // Order last reads before the next write, including deferred batches in the same frame.
            if (lastUse == frame) context.FlushDraws();
            idle.RemoveAt(i);
            idleBytes -= image.StorageBytes;
            hits++;
            return Acquire(image);
        }
        misses++;
        return Acquire(context.CreateSceneRenderTarget(width, height, enableMsaa));
    }

    private RenderTargetLease Acquire(DeviceImage image)
    {
        live.Add(image);
        activeBytes += image.StorageBytes;
        return new(this, image);
    }

    internal bool IsBorrowed(DeviceImage image) => live.Contains(image);

    // Reset may be retried. Do not submit a deferred batch to the lost device.
    internal void BeginDeviceReset()
    {
        if (resetting) return;
        resetting = true;
        Generation++;
        Trim();
    }

    internal void EndDeviceReset() => resetting = false;

    internal void Return(DeviceImage image, bool wasReset)
    {
        if (context.IsDisposed || !live.Contains(image)) return;
        if (image.HasLock || image.DrawingScopes != 0 || context.RenderDevice.CurrentTargets.ContainsTarget(image))
            throw new InvalidOperationException("Finish drawing and unlock the render target before returning it.");
        live.Remove(image);
        if (wasReset)
        {
            // The native handle may already be null between attempts. Always unregister the image.
            activeBytes = live.Sum(target => target.StorageBytes);
            evictions++;
            image.Dispose();
            return;
        }
        if (image.IsDisposed)
        {
            activeBytes = live.Sum(target => target.StorageBytes);
            return;
        }
        activeBytes -= image.StorageBytes;
        idle.Add((image, frame));
        idleBytes += image.StorageBytes;
        TrimExcess(false);
    }

    internal void EndFrame()
    {
        frame++;
        TrimExcess(context.Memory.Pressure != GraphicsMemoryPressure.Normal);
    }

    public void Trim() => TrimExcess(true);

    private void TrimExcess(bool all)
    {
        int count = 0;
        while (count < idle.Count)
        {
            var (image, lastUse) = idle[count];
            if (!all && idleBytes <= limit && (age == 0 || frame - lastUse < age)) break;
            if (!resetting && lastUse == frame) context.FlushDraws();
            idleBytes -= image.StorageBytes;
            image.Dispose();
            evictions++;
            count++;
        }
        if (count > 0) idle.RemoveRange(0, count);
    }

    internal void Clear()
    {
        var cleanup = new DisposalBatch();
        foreach (var item in idle) cleanup.Dispose(item.Image);
        foreach (var image in live) cleanup.Dispose(image);
        idle.Clear();
        live.Clear();
        idleBytes = activeBytes = 0;
        cleanup.ThrowIfFailed("Render target pool cleanup failed.");
    }
}
