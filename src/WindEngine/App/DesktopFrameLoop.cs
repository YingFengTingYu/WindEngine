namespace WindEngine.App;

/// <summary>For hosts that own an interruptible window loop. A queue wake is never a frame deadline.</summary>
internal sealed class DesktopFrameLoop(TimeProvider clock)
{
    private long previous;
    private long deadline;
    internal bool IsRunning { get; private set; }

    internal void Reset() => previous = deadline = clock.GetTimestamp();

    internal TimeSpan Sample()
    {
        long now = clock.GetTimestamp();
        var elapsed = clock.GetElapsedTime(previous, now);
        previous = now;
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }

    internal void Schedule(TimeSpan interval)
    {
        long now = clock.GetTimestamp();
        long ticks = (long)(interval.TotalSeconds * clock.TimestampFrequency);
        deadline += ticks;
        if (ticks == 0 || now - deadline > ticks) deadline = now;
    }

    internal TimeSpan Remaining => clock.GetElapsedTime(clock.GetTimestamp(), deadline);

    internal void Run(Application app, FramePacingOptions pacing, WaitHandle wake, Func<bool> closing,
        Func<bool> foreground, Action pollEvents, Action updateAndDraw)
    {
        app.Loop.VerifyAccess();
        if (IsRunning) throw new InvalidOperationException("The desktop loop is already running.");
        IsRunning = true;
        try
        {
            Reset();
            while (!closing() && !app.ExitRequested)
            {
                pollEvents();
                app.Loop.Pump();
                if (closing() || app.ExitRequested) break;
                long ticks = app.Presentation.TickCount;
                updateAndDraw();
                if (closing() || app.ExitRequested || app.IsDisposed) break;
                if (app.Presentation.Enabled)
                {
                    // Minimized, paused or device-lost hosts may skip Tick entirely. A pending
                    // request must not turn that wait into an unrestricted polling loop.
                    TimeSpan interval = ticks == app.Presentation.TickCount
                        ? pacing.GetInterval(false) : app.Presentation.NextInterval(default);
                    deadline = previous + (long)(interval.TotalSeconds * clock.TimestampFrequency);
                }
                else Schedule(pacing.GetInterval(foreground()));
                while (!closing() && !app.ExitRequested)
                {
                    double milliseconds = Remaining.TotalMilliseconds;
                    if (milliseconds <= 0) break;
                    if (milliseconds < 1) Thread.Sleep(0);
                    else if (app.Presentation.Enabled && milliseconds > 16)
                    {
                        if (!wake.WaitOne(16)) pollEvents();
                        app.Loop.Pump();
                        if ((ticks != app.Presentation.TickCount && app.Presentation.Pending) || app.IsActive != foreground()) break;
                    }
                    else if (wake.WaitOne(Math.Max(1, (int)milliseconds - 1)))
                    {
                        app.Loop.Pump();
                        if (app.Presentation.Pending) break;
                    }
                }
            }
        }
        finally { IsRunning = false; }
    }
}
