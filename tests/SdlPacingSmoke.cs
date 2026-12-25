using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;

internal sealed class SdlPacingSmoke(AppHostServices services) : Application(services)
{
    private int frames;
    private static readonly PresentMode[] Modes =
        [PresentMode.Synced, PresentMode.Immediate, PresentMode.Mailbox, PresentMode.Adaptive, PresentMode.Synced];

    internal static void Run(Action<Func<AppHostServices, Application>> run)
    {
        SdlPacingSmoke probe = null;
        run(services => probe = new(services));
        var counts = probe.Presentation.Statistics;
        if (probe.frames != Modes.Length * 4 || counts.Updates <= counts.Draws * 2 || counts.Submissions < counts.Draws - 1)
            throw new Exception($"Unexpected SDL scheduling: {counts}");
        Console.WriteLine($"PASS SDL presentation: {counts}");
    }

    private void Change() => Presentation.Request(new(RenderRate.Cap(15), Modes[frames / 4], BackgroundPolicy.Limit(15)));
    protected override void OnInitialize() => Change();
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        if (frames % 4 == 0)
        {
            var status = Presentation.Status;
            if (status.ProcessedRevision != frames / 4 + 1 || status.State == PresentationState.Failed)
                throw new Exception($"Unexpected mode negotiation: {status}");
            Console.WriteLine($"{Presentation.Requested.Mode} -> {status.Native.Mode} ({status.State}) {status.RefreshRate} Hz");
        }
        if (++frames == Modes.Length * 4) RequestExit();
        else if (frames % 4 == 0) Change();
    }
}
