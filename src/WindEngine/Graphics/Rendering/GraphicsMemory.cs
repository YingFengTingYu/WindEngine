using WindEngine.Textures;

namespace WindEngine.Graphics.Rendering;

public enum TextureResidency
{
    /// <summary>Upload on load, release under pressure or after a long idle period.</summary>
    Automatic,
    /// <summary>Keep the device copy until the resource is released.</summary>
    Pinned,
    /// <summary>Defer the first upload until use. Idle pages can be reclaimed like automatic pages.</summary>
    OnDemand
}

public enum GraphicsMemoryPressure { Normal, High, OverBudget }

/// <summary>Optional device or OS budget. Usage includes allocations outside the image and buffer counters.</summary>
public readonly record struct GraphicsMemoryInfo(long BudgetBytes, long UsedBytes);

internal interface IGraphicsMemorySource
{
    GraphicsMemoryInfo QueryMemory();
}

/// <summary>Origin of the automatic budget. Only DeviceBudget represents an OS/device budget and usage pair.</summary>
public enum GraphicsBudgetSource { Fallback, DeviceBudget, AvailableMemory, DeviceCapacity, SharedMemory, SystemMemory }

internal interface IGraphicsBudgetSource
{
    GraphicsBudgetEstimate EstimateBudget(long trackedBytes);
}

internal readonly record struct GraphicsBudgetEstimate(long Bytes, GraphicsBudgetSource Source)
{
    internal const long MiB = 1L << 20;

    // Available memory already excludes resident allocations. Reconstruct the pool before reserving
    // headroom, otherwise every upload would also shrink its own budget.
    internal static GraphicsBudgetEstimate FromAvailable(long resident, long free, long capacity = 0)
    {
        if (resident < 0 || free < 0 || free > long.MaxValue - resident) return default;
        long pool = resident + free;
        if (capacity > 0) pool = Math.Min(pool, capacity);
        return new(pool - pool / 4, GraphicsBudgetSource.AvailableMemory);
    }

    internal static GraphicsBudgetEstimate FromCapacity(long capacity)
        => capacity <= 0 ? default : new(capacity / 2, GraphicsBudgetSource.DeviceCapacity);

    // On shared-memory devices the OS and the rest of the game also need RAM.
    internal static GraphicsBudgetEstimate FromSystemMemory(long bytes)
        => bytes <= 0 ? default : new(Math.Min(512 * MiB, bytes / 8), GraphicsBudgetSource.SystemMemory);

    internal static GraphicsBudgetEstimate FromSharedLimit(long limit)
        => limit <= 0 ? default : new(limit / 4, GraphicsBudgetSource.SharedMemory);

    internal static GraphicsBudgetEstimate FromHost(object host, long trackedBytes)
        => host is IGraphicsBudgetSource source ? source.EstimateBudget(trackedBytes) : default;
}

/// <summary>Per-device logical allocation estimates and a soft residency budget. Configure on the render owner.
/// The budget is shared by images, offscreen surfaces and tracked buffers. It is not a physical VRAM reading.</summary>
public sealed class GraphicsMemory
{
    private readonly LinkedList<AssetImage> pages = new();
    private IGraphicsDriver driver;
    private long textures, targets, buffers;
    private long fallbackBudget, budgetOverride, sampledUsageOffset;
    private long frame;
    private bool drawing, trimming, trimRequested;
    internal bool Detached { get; private set; }
    private int idleFrames = 3600;
    private TextureResidency defaultResidency;

    internal GraphicsMemory() { }

    internal void Attach(IGraphicsDriver graphics)
    {
        Detached = false;
        driver = graphics;
        fallbackBudget = (graphics.RenderDevice.RenderEffectBackend switch
        {
            "gxm" => 80L,
            "xna" => 32L,
            "d3d8" or "d3d9" or "opengles" or "webgl" => 128L,
            _ => 256L
        }) << 20;
        RefreshDeviceMemory();
    }

    public GraphicsMemoryInfo DeviceMemory { get; private set; }
    /// <summary>Most recent automatic choice, refreshed even while a manual override is active.</summary>
    public long AutomaticBudgetBytes { get; private set; }
    public GraphicsBudgetSource AutomaticBudgetSource { get; private set; }
    public bool HasBudgetOverride => budgetOverride > 0;

    public void RefreshDeviceMemory()
    {
        GraphicsMemoryInfo sample = default;
        try { if (driver is IGraphicsMemorySource source) sample = source.QueryMemory(); }
        catch (Exception error) when (Unavailable(error)) { }
        DeviceMemory = sample.BudgetBytes > 0 && sample.UsedBytes >= 0 ? sample : default;
        sampledUsageOffset = UsedBytes;
        GraphicsBudgetEstimate estimate = default;
        if (DeviceMemory.BudgetBytes > 0)
            estimate = new(DeviceMemory.BudgetBytes, GraphicsBudgetSource.DeviceBudget);
        else if (driver is IGraphicsBudgetSource estimator)
        {
            try { estimate = estimator.EstimateBudget(sampledUsageOffset); }
            catch (Exception error) when (Unavailable(error)) { }
        }
        AutomaticBudgetBytes = estimate.Bytes > 0 ? estimate.Bytes : fallbackBudget;
        AutomaticBudgetSource = estimate.Bytes > 0 ? estimate.Source : GraphicsBudgetSource.Fallback;
    }

    // Missing optional APIs and temporarily unavailable platform services must not break rendering.
    private static bool Unavailable(Exception error)
        => error is NotSupportedException or InvalidOperationException or UnauthorizedAccessException;

    /// <summary>Set to zero to return to the automatic device or platform budget.</summary>
    public long BudgetBytes
    {
        get => HasBudgetOverride ? budgetOverride : AutomaticBudgetBytes;
        set => budgetOverride = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Number of idle app frames before a recoverable page can be unloaded. Zero disables age-based trimming.</summary>
    public int IdleFrames
    {
        get => idleFrames;
        set => idleFrames = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public TextureResidency DefaultResidency
    {
        get => defaultResidency;
        set => defaultResidency = (uint)value <= (uint)TextureResidency.OnDemand ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public long TextureBytes => Detached ? 0 : Interlocked.CompareExchange(ref textures, 0, 0);
    public long RenderTargetBytes => Detached ? 0 : Interlocked.CompareExchange(ref targets, 0, 0);
    public long BufferBytes => Detached ? 0 : Interlocked.CompareExchange(ref buffers, 0, 0);
    public long UsedBytes => TextureBytes + RenderTargetBytes + BufferBytes;
    public int ReclaimableTextureCount => pages.Count;
    public long EvictionCount { get; private set; }
    public long RestorationCount { get; private set; }
    private long Excess
    {
        get
        {
            long used = UsedBytes;
            // Only apply the change since the OS sample, never add the same allocations twice.
            long excess = used - BudgetBytes;
            if (DeviceMemory.BudgetBytes > 0)
                excess = Math.Max(excess, DeviceMemory.UsedBytes - DeviceMemory.BudgetBytes + used - sampledUsageOffset);
            return excess;
        }
    }
    public GraphicsMemoryPressure Pressure => Excess > 0 ? GraphicsMemoryPressure.OverBudget :
        Excess >= -BudgetBytes / 10 ? GraphicsMemoryPressure.High : GraphicsMemoryPressure.Normal;

    internal void AccountImage(bool renderTarget, long change)
    {
        if (renderTarget) Interlocked.Add(ref targets, change);
        else Interlocked.Add(ref textures, change);
    }

    internal void AccountBuffer(long change) => Interlocked.Add(ref buffers, change);

    // Count the logical vertex/index streams even when a backend suballocates dynamic uploads.
    internal unsafe BufferAllocation TrackMesh(int vertices, int indices, bool skinned, int indexSize = sizeof(uint))
        => new(this, (long)vertices * (sizeof(MeshVertex3D) + (skinned ? sizeof(MeshSkinWeights) : 0)) + (long)indices * indexSize);

    internal struct BufferAllocation
    {
        private GraphicsMemory memory;
        private readonly long bytes;

        internal BufferAllocation(GraphicsMemory memory, long bytes)
        {
            this.memory = memory;
            this.bytes = bytes;
            memory.AccountBuffer(bytes);
        }

        internal void Release()
        {
            memory?.AccountBuffer(-bytes);
            memory = null;
        }
    }

    internal void Touch(AssetImage page)
    {
        var node = page.Node;
        if (node == null || page.LastUse == frame && node.List != null) return;
        if (node.List != null) pages.Remove(node);
        page.LastUse = frame;
        pages.AddLast(node);
    }

    internal void Restored() => RestorationCount++;

    internal void BeginFrame()
    {
        frame++;
        drawing = true;
    }

    internal void EndFrame()
    {
        drawing = false;
        if (frame % 120 == 0) RefreshDeviceMemory();
        bool force = trimRequested;
        trimRequested = false;
        if (force) driver?.RenderDevice.Context?.RenderTargets.Trim();
        if (pages.Count != 0 && (force || Excess > 0 || idleFrames > 0 && frame - pages.First.Value.LastUse >= idleFrames))
            Reclaim(0, force, true);
    }

    /// <summary>Drop recoverable pages. During drawing defer until submission and protect this frame's working set.</summary>
    public void Trim()
    {
        if (drawing) trimRequested = true;
        else
        {
            driver?.RenderDevice.Context?.RenderTargets.Trim();
            Reclaim(0, true, false);
        }
    }

    internal void MakeRoom(long bytes)
    {
        if (!drawing && pages.Count > 0 && Excess > -bytes) Reclaim(bytes, false, false);
    }

    private void Reclaim(long incoming, bool force, bool protectCurrent)
    {
        if (trimming || pages.Count == 0 || protectCurrent && pages.First.Value.LastUse == frame) return;
        trimming = true;
        try
        {
            driver.FlushDraws();
            long remaining = Excess + incoming;
            for (var node = pages.First; node != null;)
            {
                var page = node.Value;
                node = node.Next;
                long age = frame - page.LastUse;
                if (protectCurrent && age == 0) break;
                if (!force && remaining <= 0 && (idleFrames == 0 || age < idleFrames)) break;
                long released = page.TryEvict();
                if (released <= 0) continue;
                EvictionCount++;
                remaining -= released;
            }
        }
        finally { trimming = false; }
    }

    internal void Detach()
    {
        Detached = true;
        pages.Clear();
        drawing = trimRequested = false;
        driver = null;
        DeviceMemory = default;
        AutomaticBudgetBytes = fallbackBudget;
        AutomaticBudgetSource = GraphicsBudgetSource.Fallback;
    }
}
