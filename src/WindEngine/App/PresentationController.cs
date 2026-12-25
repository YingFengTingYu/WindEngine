namespace WindEngine.App;

/// <summary>Window-local presentation policy. Access from the owning AppLoop. Requests take effect at a frame boundary.</summary>
public sealed class PresentationController
{
    private readonly Application app;
    private readonly PresentationHost host;
    private readonly Func<PresentMode, PresentationSupport>? configure;
    private readonly RenderCadence cadence = new();
    private int inactiveRate;
    private bool dirty = true, nativeDirty = true, rateDirty;
    private PresentMode appliedMode;
    private long ticks, draws, submissions, submissionTicks;
    private TimeSpan skippedElapsed;
    private long generation;

    public PresentationPolicy Requested { get; private set; }
    public PresentationStatus Status { get; private set; }
    public PresentationStatistics Statistics => new(ticks, app.Frames.TotalUpdates, draws, cadence.Missed,
        submissions, TimeSpan.FromTicks(submissionTicks));

    internal long TickCount => ticks;
    internal bool Enabled { get; private set; }
    internal bool Pending => dirty && Enabled && (app.IsActive || RunWhenInactive);
    internal bool RunWhenInactive => Requested.Background != BackgroundPolicy.Pause;

    internal PresentationController(Application app, AppHostServices services)
    {
        this.app = app;
        host = services.Presentation ?? new PresentationHost();
        configure = host.Configure;
        if (!host.CallbackDriven && configure == null && services.Graphics is IPresentationBackend backend)
            configure = backend.ApplyPresentation;
        inactiveRate = host.InactiveRate;
        Requested = new(host.InitialRate);
        Status = new(0, 0, PresentationState.Applied, host.Default, PacingSource.HostDefault,
            host.InitialRate.Kind == RenderRateKind.Capped ? host.InitialRate.FramesPerSecond : null, null, null, 0);
    }

    /// <summary>Queue a complete request. The last request before a boundary wins. Use Loop.InvokeAsync from other threads.</summary>
    public long Request(PresentationPolicy policy)
    {
        app.Loop.VerifyAccess();
        BclCompat.ThrowIfDisposed(app.IsDisposed || app.Loop.IsDisposed, app);
        BclCompat.ThrowIfNull(policy);
        if ((uint)policy.Mode > (uint)PresentMode.Mailbox) throw new ArgumentOutOfRangeException(nameof(policy));
        if (Enabled && policy == Requested && Status.State != PresentationState.Failed) return Status.Revision;

        nativeDirty |= Status.State == PresentationState.Failed;
        rateDirty |= !Enabled || policy.Rate != Requested.Rate;
        Enabled = dirty = true;
        Requested = policy;
        if (RunWhenInactive) inactiveRate = policy.Background.FramesPerSecond;
        Status = Status with
        {
            Revision = Status.Revision + 1,
            State = !app.IsActive && !RunWhenInactive ? PresentationState.Suspended : PresentationState.Pending
        };
        return Status.Revision;
    }

    internal void SetRunWhenInactive(bool run)
    {
        if (run == RunWhenInactive) return;
        var policy = Requested with { Background = run ? BackgroundPolicy.Limit(inactiveRate) : BackgroundPolicy.Pause };
        if (Enabled) Request(policy);
        else Requested = policy;
    }

    internal void ResetTiming(bool suspended = false)
    {
        dirty = true;
        cadence.Reset();
        skippedElapsed = default;
        if ((suspended || !app.IsActive) && Status.RefreshBoostRequested && host.DynamicRefresh!.SetBoost(false))
            Status = Status with { RefreshBoostRequested = false };
        if (suspended && Status.State != PresentationState.Suspended)
            Status = Status with { State = PresentationState.Suspended };
    }

    internal void SurfaceChanged(bool suspended = false)
    {
        ++generation;
        nativeDirty = true;
        rateDirty = Enabled;
        ResetTiming(suspended);
    }

    // A callback also drives fixed updates. Avoid asking the OS to round a non-divisor
    // (e.g. 60 on 144 Hz) down to the next lower sustainable rate.
    internal int PreferredCallbackRate(int maximum)
    {
        if (Requested.Rate.Kind != RenderRateKind.Capped) return maximum;
        int target = Math.Max(app.Frames.FixedRate, (int)Math.Ceiling(Requested.Rate.FramesPerSecond));
        return maximum % target == 0 ? target : maximum;
    }

    internal void DrawableChanged()
    {
        ++generation;
        nativeDirty = dirty = true;
    }

    internal void VisibilityChanged()
    {
        // The first frame can be drawn before the host shows or activates the window.
        if (Status.DynamicRefreshCeiling.HasValue) dirty = true;
    }

    internal void DisplayChanged()
    {
        nativeDirty = dirty = true;
        rateDirty = Enabled;
    }

    private void Apply()
    {
        var policy = Requested;
        long revision = Status.Revision;
        var native = Status.Native;
        double peak = 0;
        double hz = host.DynamicRefresh?.Read(out peak) ?? host.RefreshRate?.Invoke() ?? 0;
        double nominal = hz is >= 1 and <= 1000 ? hz : 0;
        if (nominal == 0 || !(peak > nominal && peak <= 1000)) peak = 0;
        // A 60 fps cap on 59.94 Hz should not keep the compositor at its high rate.
        bool wantBoost = app.IsActive && peak > 0 && host.DynamicRefresh!.IsForeground &&
            (policy.Rate.Kind != RenderRateKind.Capped || nominal < policy.Rate.FramesPerSecond * .999);
        bool boosted = Status.RefreshBoostRequested;
        if (wantBoost != boosted && host.DynamicRefresh!.SetBoost(wantBoost)) boosted = wantBoost;
        double refresh = wantBoost && boosted ? peak : nominal;
        if (nativeDirty || appliedMode != policy.Mode)
        {
            native = configure?.Invoke(policy.Mode) ?? host.Default;
            appliedMode = policy.Mode;
            nativeDirty = false;
        }
        if (rateDirty) host.SetRate?.Invoke(policy.Rate);
        double ceiling = host.CallbackCeiling?.Invoke() ?? 0;
        rateDirty = dirty = false;

        bool limited = boosted != wantBoost;
        string? reason = limited ? (wantBoost ? "Dynamic refresh boost unavailable. Using nominal refresh."
            : "Could not release the dynamic refresh boost.") : native.Reason;
        var source = PacingSource.HostDefault;
        double limit = policy.Rate.Kind == RenderRateKind.Capped ? policy.Rate.FramesPerSecond : 0;
        if (Enabled)
        {
            limited |= policy.Mode != PresentMode.PlatformDefault &&
                (native.Mode != policy.Mode || native.Control is PresentationControl.Requested or PresentationControl.Unknown);
            if (limited) reason ??= "Requested present mode unavailable or unverified.";
            source = host.CallbackDriven ? PacingSource.SystemCallback : PacingSource.Uncapped;
            if (policy.Rate.Kind == RenderRateKind.FollowDisplay && !host.CallbackDriven)
            {
                if (!host.GuardDisplayRate && native.Mode == PresentMode.Synced &&
                    native.Control is PresentationControl.Applied or PresentationControl.Fixed)
                    source = PacingSource.Display;
                else if (refresh > 0) limit = refresh;
                else
                {
                    limit = host.InitialRate.Kind == RenderRateKind.Capped ? host.InitialRate.FramesPerSecond : 60;
                    limited = true;
                    reason ??= "Unknown display frequency. Using a software limit.";
                }
            }
            if (policy.Rate.Kind == RenderRateKind.Uncapped && host.CallbackDriven)
            {
                limited = true;
                reason ??= "The host controls frame opportunities.";
            }
            if (!app.IsActive && RunWhenInactive)
                limit = limit > 0 ? Math.Min(limit, inactiveRate) : inactiveRate;
            if (ceiling > 0 && limit > ceiling)
            {
                limit = ceiling;
                limited = true;
                reason = "The host callback ceiling is below the requested rate.";
            }
            if (limit > 0)
            {
                if (refresh > 0 && (host.CallbackDriven || native.Mode == PresentMode.Synced))
                {
                    double divided = refresh / Math.Max(1, Math.Round(refresh / limit));
                    if (divided <= limit && divided >= limit * .999) limit = divided;
                    if (limit > refresh)
                    {
                        limit = refresh;
                        limited = true;
                        reason ??= "Display frequency is below the requested rate.";
                    }
                }
                source = PacingSource.Software;
            }
        }
        cadence.SetRate(Enabled ? limit : 0);
        Status = new(revision, revision, native.Control == PresentationControl.Rejected ? PresentationState.Failed :
            limited ? PresentationState.Constrained : PresentationState.Applied,
            native, source, limit > 0 ? limit : null, nominal > 0 ? nominal : null, reason, generation)
        {
            CallbackCeiling = ceiling > 0 ? ceiling : null,
            DynamicRefreshCeiling = peak > 0 ? peak : null,
            RefreshBoostRequested = boosted
        };
    }

    internal bool Begin(TimeSpan elapsed)
    {
        if (dirty) Apply();
        ++ticks;
        return !Enabled || cadence.Advance(elapsed);
    }

    internal TimeSpan AcceptElapsed(TimeSpan elapsed, bool render)
    {
        if (!render)
        {
            skippedElapsed += elapsed;
            return default;
        }
        TimeSpan result = elapsed + skippedElapsed;
        skippedElapsed = default;
        return result;
    }

    internal void Drew() => ++draws;

    internal void Submitted(long start)
    {
        ++submissions;
        submissionTicks += BclCompat.GetElapsedTime(start, System.Diagnostics.Stopwatch.GetTimestamp()).Ticks;
    }

    // Console loops must still poll applets, input and system events. Never add a full delay
    // after a blocking flip, and preserve the idle wait of unmodified applications.
    internal void WaitForPoll(WaitHandle wake, long sample, bool drawn)
    {
        int milliseconds = drawn ? 0 : 16;
        if (Enabled)
        {
            var work = BclCompat.GetElapsedTime(sample, System.Diagnostics.Stopwatch.GetTimestamp());
            milliseconds = Math.Min(16, (int)Math.Ceiling((NextInterval(default) - work).TotalMilliseconds));
        }
        if (milliseconds > 0 && !app.ExitRequested && wake.WaitOne(milliseconds)) app.Loop.Pump();
    }

    // Relative to the timestamp sampled before the work, including any blocking Present.
    internal TimeSpan NextInterval(TimeSpan legacy)
    {
        if (!Enabled) return legacy;
        if (!app.IsActive && !RunWhenInactive) return TimeSpan.FromSeconds(1d / inactiveRate);
        if (dirty) return TimeSpan.Zero;
        TimeSpan wait = cadence.Remaining;
        if (app.Frames.Fixed && wait > app.Frames.UntilUpdate) wait = app.Frames.UntilUpdate;
        return wait;
    }
}

/// <summary>Elapsed-time phase accumulator. A late callback consumes all overdue slots but draws at most once.</summary>
internal sealed class RenderCadence
{
    private double period, remaining;
    private bool first = true;
    internal long Missed { get; private set; }
    internal TimeSpan Remaining => TimeSpan.FromTicks(Math.Max(0, (long)Math.Ceiling(remaining)));
    internal void Reset() { first = true; remaining = 0; }
    internal void SetRate(double fps)
    {
        double next = fps > 0 ? TimeSpan.TicksPerSecond / fps : 0;
        if (period == next) return;
        period = next;
        Reset();
    }

    internal bool Advance(TimeSpan elapsed)
    {
        if (period == 0) return true;
        if (first)
        {
            first = false;
            remaining = period;
            return true;
        }
        remaining -= elapsed.Ticks;
        // A callback interval can be rounded down to 100 ns. Keep its fractional error in the phase.
        if (remaining > 1) return false;
        long missed = (long)Math.Floor((1 - remaining) / period);
        Missed += missed;
        remaining += (missed + 1) * period;
        return true;
    }
}
