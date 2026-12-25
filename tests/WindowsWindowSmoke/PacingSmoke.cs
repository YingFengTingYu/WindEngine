using System.Diagnostics;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Windows;

internal sealed class PacingSmoke(AppHostServices services, int seconds, WindowsHost host) : Application(services)
{
    private static readonly (RenderRate Rate, PresentMode Mode)[] Cases =
    [
        (RenderRate.Cap(5), PresentMode.Synced),
        (RenderRate.Cap(60), PresentMode.Synced),
        (RenderRate.Uncapped, PresentMode.Immediate),
        (RenderRate.Cap(59.94), PresentMode.Mailbox),
        (RenderRate.Cap(30), PresentMode.Adaptive),
        (RenderRate.Cap(120), PresentMode.Synced),
        (RenderRate.FollowDisplay, PresentMode.Synced)
    ];
    private readonly Stopwatch clock = new();
    private int index;
    private PresentationStatistics previous;
    private long revision;
    private bool independent;

    internal static void Run(GraphicsBackend backend, int seconds, bool flip)
    {
        if (seconds < 1) throw new ArgumentOutOfRangeException(nameof(seconds));
        var data = Directory.CreateTempSubdirectory("WindEngine-pacing-");
        try
        {
            using var window = new WindowsHost(new WindowOptions("WindEngine presentation", data.FullName)
            {
                Width = 480, Height = 270, Backend = backend, EnableAudio = false, PreferDirect3D11FlipModel = flip
            });
            PacingSmoke smoke = null;
            window.Run(s => smoke = new(s, seconds, window));
            if (flip && !smoke.usedFlip) throw new Exception("D3D11 flip model unavailable or reverted to discard.");
            if (smoke.index != Cases.Length || !smoke.independent) throw new Exception("Incomplete pacing sweep.");
            Console.WriteLine($"PASS {backend} presentation requests and independent updates. Display times not measured.");
        }
        finally { data.Delete(true); }
    }

    private bool usedFlip;
    protected override void OnInitialize()
    {
        if (Render.GraphicsDriver is WindEngine.Graphics.Direct3D11.D3D11GraphicsDriver driver)
        {
            usedFlip = driver.UsesFlipModel;
            Console.WriteLine($"D3D11 flip model: {usedFlip}");
        }
        Next();
    }

    private void Next()
    {
        var test = Cases[index];
        revision = Presentation.Request(new(test.Rate, test.Mode, BackgroundPolicy.Limit(1000)));
        if (Presentation.Status.State != PresentationState.Pending) throw new Exception("Request applied inside a callback.");
        previous = Presentation.Statistics;
        clock.Restart();
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(index % 2 == 0 ? Color.Black : new Color(0, 60, 100));
        var status = Presentation.Status;
        if (status.ProcessedRevision != revision || status.State == PresentationState.Failed)
            throw new Exception($"Request {revision}: {status}");
        if (status.RefreshBoostRequested && (!IsActive || status.DynamicRefreshCeiling == null ||
            (Cases[index].Rate.Kind == RenderRateKind.Capped && Cases[index].Rate.FramesPerSecond * .999 <= status.RefreshRate)))
            throw new Exception($"Unexpected display boost for {Cases[index]}: {status}");
        if (status.RefreshBoostRequested && Cases[index].Rate == RenderRate.Cap(120) &&
            status.DynamicRefreshCeiling >= 120 && status.RateLimit < 119.88)
            throw new Exception($"DRR capped at virtual rate: {status}");
        double elapsed = clock.Elapsed.TotalSeconds;
        if (elapsed < seconds) return;
        var now = Presentation.Statistics;
        long updates = now.Updates - previous.Updates, draws = now.Draws - previous.Draws;
        Console.WriteLine($"{host.GraphicsBackendName} #{revision} {Cases[index]} => {status.Native.Mode} " +
            $"{status.Native.Control}, tearing={status.Native.Tearing}, {status.State}, Hz={status.RefreshRate}, " +
            $"visible={Win32Native.IsWindowVisible(host.WindowHandle)}, foreground={Win32Native.GetForegroundWindow() == host.WindowHandle}, " +
            $"active={IsActive}, peak={status.DynamicRefreshCeiling}, boost={status.RefreshBoostRequested}, limit={status.RateLimit}, " +
            $"updates/s={updates / elapsed:F2}, draws/s={draws / elapsed:F2}, submits={now.Submissions - previous.Submissions}, " +
            $"missed={now.MissedRenderSlots - previous.MissedRenderSlots}, {status.Reason}");
        if (index == 0) independent = updates > draws * 2 && draws <= elapsed * 5 + 2;
        if (index == 2) host.SetPreferredWindowSize(512, 288);
        if (++index == Cases.Length) RequestExit();
        else Next();
    }
}
