namespace WindEngine.Resources;

/// <summary>Per-mount counters. Snapshots never retain a resource, its payload or a load exception.</summary>
public sealed record ResourceLoadStatistics
{
    internal static readonly ResourceLoadStatistics Empty = new(ResourceDiagnosticsLevel.Off);
    private readonly bool timed;

    internal ResourceLoadStatistics(ResourceDiagnosticsLevel level) => timed = level == ResourceDiagnosticsLevel.Detailed;
    internal long? Start() => timed ? System.Diagnostics.Stopwatch.GetTimestamp() : null;

    /// <summary>Successful transitions from unloaded to loaded, including borrowed leaves.</summary>
    public long LoadCount { get; internal set; }
    public long UnloadCount { get; internal set; }
    public long FailedLoadCount { get; internal set; }
    /// <summary>Acquisitions of an already loaded entry. Joining a pending read is not a hit.</summary>
    public long ReuseCount { get; internal set; }

    /// <summary>Time spent on the owner thread on the last successful load, including synchronous dependencies and waits.</summary>
    public TimeSpan LastLoadTime { get; internal set; }
    public TimeSpan TotalLoadTime { get; internal set; }
    public TimeSpan MaxLoadTime { get; internal set; }

    /// <summary>Package acquisition or prepared reads run on the owner, including faults.</summary>
    public long SynchronousReadCount { get; internal set; }
    public TimeSpan TotalSynchronousReadTime { get; internal set; }

    /// <summary>Worker reads consumed by the owner, including faults. A shared read counts once.</summary>
    public long BackgroundReadCount { get; internal set; }
    public TimeSpan TotalBackgroundReadTime { get; internal set; }

    /// <summary>Device copy changes on the owning page. The initial on-demand upload is counted separately.</summary>
    public long TextureEvictionCount { get; internal set; }
    public long TextureRestorationCount { get; internal set; }
    public TimeSpan TotalTextureRestorationTime { get; internal set; }
    public TimeSpan TotalDeferredUploadTime { get; internal set; }

    internal void Loaded(long? start)
    {
        LoadCount++;
        if (!start.HasValue) return;
        LastLoadTime = BclCompat.GetElapsedTime(start.Value);
        TotalLoadTime += LastLoadTime;
        if (LastLoadTime > MaxLoadTime) MaxLoadTime = LastLoadTime;
    }
}
