namespace WindEngine.App;

/// <summary>FollowDisplay uses the current output. Uncapped removes only the engine's render limit.</summary>
public enum RenderRateKind { FollowDisplay, Capped, Uncapped }

public readonly record struct RenderRate
{
    public RenderRateKind Kind { get; }
    public double FramesPerSecond { get; }
    private RenderRate(RenderRateKind kind, double fps) => (Kind, FramesPerSecond) = (kind, fps);
    public static RenderRate FollowDisplay => default;
    public static RenderRate Uncapped => new(RenderRateKind.Uncapped, 0);
    public static RenderRate Cap(double fps) => fps is >= 1 and <= 1000
        ? new(RenderRateKind.Capped, fps) : throw new ArgumentOutOfRangeException(nameof(fps));
}

/// <summary>Immediate permits tearing. Adaptive permits it only for late frames. Mailbox replaces queued images.</summary>
public enum PresentMode { PlatformDefault, Synced, Immediate, Adaptive, Mailbox }

[Flags]
public enum PresentModes { None = 0, Synced = 1, Immediate = 2, Adaptive = 4, Mailbox = 8 }

public readonly record struct BackgroundPolicy
{
    public int FramesPerSecond { get; }
    private BackgroundPolicy(int fps) => FramesPerSecond = fps;
    public static BackgroundPolicy Pause => default;
    public static BackgroundPolicy Limit(int fps) => fps is >= 1 and <= 1000
        ? new(fps) : throw new ArgumentOutOfRangeException(nameof(fps));
}

/// <summary>A complete per-window request. Use Presentation.Requested with { ... } to change one field.</summary>
public sealed record PresentationPolicy(RenderRate Rate = default, PresentMode Mode = PresentMode.PlatformDefault,
    BackgroundPolicy Background = default);

public enum PresentationState { Pending, Applied, Constrained, Suspended, Failed }
public enum PacingSource { HostDefault, Uncapped, Software, Display, SystemCallback }
public enum PresentationControl { Unknown, SystemManaged, Fixed, Requested, Applied, Rejected }
public enum TearingPolicy { Unknown, Disallowed, Allowed, LateOnly }

/// <summary>Native configuration, independent of render deadlines. Unknown means there is no reliable readback.</summary>
public readonly record struct PresentationSupport(PresentMode Mode, PresentModes SupportedModes,
    PresentationControl Control, TearingPolicy Tearing = TearingPolicy.Unknown, string? Reason = null)
{
    internal static PresentationSupport System(string reason) =>
        new(PresentMode.PlatformDefault, PresentModes.None, PresentationControl.SystemManaged, Reason: reason);

    internal static PresentMode Choose(PresentMode request, PresentModes available) => request switch
    {
        PresentMode.Immediate when (available & PresentModes.Immediate) != 0 => PresentMode.Immediate,
        PresentMode.Immediate or PresentMode.Mailbox when (available & PresentModes.Mailbox) != 0 => PresentMode.Mailbox,
        PresentMode.Adaptive when (available & PresentModes.Adaptive) != 0 => PresentMode.Adaptive,
        _ => PresentMode.Synced
    };

    internal static PresentationSupport Interval(bool synced, bool explicitTearing = false)
    {
        const PresentModes modes = PresentModes.Synced | PresentModes.Immediate;
        if (synced || explicitTearing) return Selected(synced ? PresentMode.Synced : PresentMode.Immediate, modes);
        return new(PresentMode.Immediate, modes, PresentationControl.Requested, TearingPolicy.Unknown,
            "Interval zero. Explicit tearing is not enabled.");
    }

    internal static PresentationSupport Selected(PresentMode mode, PresentModes modes,
        PresentationControl control = PresentationControl.Applied) => new(mode, modes, control, mode switch
        {
            PresentMode.Immediate => TearingPolicy.Allowed,
            PresentMode.Adaptive => TearingPolicy.LateOnly,
            _ => TearingPolicy.Disallowed
        });
}

/// <summary>Last negotiated state. RateLimit is a scheduling limit, never a measured display rate.</summary>
public sealed record PresentationStatus(long Revision, long ProcessedRevision, PresentationState State,
    PresentationSupport Native, PacingSource Source, double? RateLimit, double? RefreshRate, string? Reason,
    long SurfaceGeneration)
{
    /// <summary>A known upper bound for host callbacks, not a measured refresh or draw rate.</summary>
    public double? CallbackCeiling { get; init; }
    /// <summary>Configured high rate of a dynamic display path. RefreshRate remains its nominal rate.</summary>
    public double? DynamicRefreshCeiling { get; init; }
    /// <summary>The system accepted a high-refresh hint. It still controls the instantaneous display rate.</summary>
    public bool RefreshBoostRequested { get; init; }
}

/// <summary>Counts through the current game loop. Draws do not imply successful on-screen presentation.</summary>
public readonly record struct PresentationStatistics(long Ticks, long Updates, long Draws, long MissedRenderSlots,
    long Submissions, TimeSpan SubmissionTime);

internal interface IPresentationBackend
{
    PresentationSupport ApplyPresentation(PresentMode mode);
}

internal interface IDynamicRefresh
{
    bool IsForeground { get; }
    double Read(out double ceiling);
    bool SetBoost(bool enable);
}

internal sealed class PresentationHost
{
    internal RenderRate InitialRate { get; init; } = RenderRate.Uncapped;
    internal int InactiveRate { get; init; } = 15;
    internal bool CallbackDriven { get; init; }
    // Some window systems accept a sync request but never throttle the producer.
    internal bool GuardDisplayRate { get; init; }
    internal Func<PresentMode, PresentationSupport>? Configure { get; init; }
    internal Func<double>? RefreshRate { get; init; }
    internal IDynamicRefresh? DynamicRefresh { get; init; }
    internal Func<double>? CallbackCeiling { get; init; }
    internal Action<RenderRate>? SetRate { get; init; }
    internal Action? BeginDraw { get; init; }
    internal PresentationSupport Default { get; init; }

    internal static PresentationHost FixedSync(string reason) => new()
    {
        InitialRate = RenderRate.FollowDisplay,
        Default = new(PresentMode.Synced, PresentModes.Synced, PresentationControl.Fixed,
            TearingPolicy.Disallowed, reason)
    };

    internal static PresentationHost Desktop(FramePacingOptions pacing,
        Func<PresentMode, PresentationSupport>? configure = null, Func<double>? refresh = null,
        IDynamicRefresh? dynamicRefresh = null, bool guardDisplayRate = false) => new()
    {
        InitialRate = pacing.MaxFramesPerSecond == 0 ? RenderRate.Uncapped : RenderRate.Cap(pacing.MaxFramesPerSecond),
        InactiveRate = pacing.InactiveFramesPerSecond,
        Configure = configure,
        RefreshRate = refresh,
        GuardDisplayRate = guardDisplayRate,
        DynamicRefresh = dynamicRefresh
    };

    internal static PresentationHost System(string name, int rate = 0, Action<RenderRate>? setRate = null,
        Func<double>? refresh = null, Action? beginDraw = null, Func<double>? ceiling = null) => new()
    {
        InitialRate = rate == 0 ? RenderRate.FollowDisplay : RenderRate.Cap(Math.Min(rate, 1000)),
        CallbackDriven = true, Default = PresentationSupport.System(name),
        SetRate = setRate, RefreshRate = refresh, BeginDraw = beginDraw, CallbackCeiling = ceiling
    };
}
