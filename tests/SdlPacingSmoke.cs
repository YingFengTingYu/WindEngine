using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;

internal sealed class SdlPacingSmoke(AppHostServices services) : Application(services)
{
    private int frames;
    private PresentationStatistics capped;
    private readonly System.Diagnostics.Stopwatch follow = new();
    private static readonly PresentMode[] Modes =
        [PresentMode.Synced, PresentMode.Immediate, PresentMode.Mailbox, PresentMode.Adaptive, PresentMode.Synced];

    internal static void Run(Action<Func<AppHostServices, Application>> run)
    {
        SdlPacingSmoke probe = null;
        run(services => probe = new(services));
        var counts = probe.capped;
        if (probe.frames != Modes.Length * 4 || counts.Draws != probe.frames || counts.Updates <= counts.Draws * 2 || counts.Submissions < counts.Draws - 1)
            throw new Exception($"Unexpected SDL scheduling: {counts}");
        Console.WriteLine($"PASS SDL presentation: {counts}");
    }

    private void Change() => Presentation.Request(new(RenderRate.Cap(15), Modes[frames / 4], BackgroundPolicy.Limit(15)));
    protected override void OnInitialize() => Change();
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        if (frames == Modes.Length * 4)
        {
            if (!follow.IsRunning)
            {
                capped = Presentation.Statistics;
                follow.Start();
                return;
            }
            double seconds = follow.Elapsed.TotalSeconds;
            if (seconds < 1) return;
            var display = Presentation.Status;
            long draws = Presentation.Statistics.Draws - capped.Draws;
            if (display.State == PresentationState.Failed || draws == 0 ||
                display.RateLimit is double limit && draws > seconds * limit + 2)
                throw new Exception($"Unexpected FollowDisplay: {draws} in {seconds}s, {display}");
            Console.WriteLine($"FollowDisplay {draws / seconds:F2} fps, {display}");
            RequestExit();
            return;
        }
        if (frames % 4 == 0)
        {
            var status = Presentation.Status;
            if (status.ProcessedRevision != frames / 4 + 1 || status.State == PresentationState.Failed ||
                status is not { Source: PacingSource.Software, RateLimit: 15 } ||
                status.Native.Control == PresentationControl.Unknown && status is not
                    { State: PresentationState.Constrained, Native.Mode: PresentMode.PlatformDefault,
                        Native.Tearing: TearingPolicy.Unknown, Reason: not null })
                throw new Exception($"Unexpected mode negotiation: {status}");
            Console.WriteLine($"{Presentation.Requested.Mode} -> {status.Native.Mode} ({status.State}) {status.RefreshRate} Hz");
        }
        if (++frames == Modes.Length * 4)
            Presentation.Request(new(RenderRate.FollowDisplay, PresentMode.Synced, BackgroundPolicy.Limit(1000)));
        else if (frames % 4 == 0) Change();
    }
}
