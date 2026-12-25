using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Windows;

internal sealed class LifecycleSmoke : Application
{
    private readonly WindowsHost host;
    private readonly bool dynamicPacing;
    private int frames;
    private int pausedFrame;
    private int closes;
    private bool resumed;

    private LifecycleSmoke(AppHostServices services, WindowsHost host, bool dynamicPacing) : base(services)
    {
        this.host = host;
        this.dynamicPacing = dynamicPacing;
        RunWhenInactive = true;
        if (dynamicPacing)
            Presentation.Request(new(RenderRate.Cap(120), PresentMode.Synced, BackgroundPolicy.Limit(10)));
    }

    internal static void Run(bool dynamicPacing = false)
    {
        string data = Directory.CreateTempSubdirectory("WindEngine-lifecycle-").FullName;
        try
        {
            LifecycleSmoke game = null;
            using (var host = new WindowsHost(new WindowOptions("Lifecycle smoke", data)
            {
                Width = 320,
                Height = 240,
                Backend = GraphicsBackend.Direct3D11,
                EnableAudio = false
            }))
            {
                host.Run(services => game = new LifecycleSmoke(services, host, dynamicPacing));
            }
            if (game is not { resumed: true, closes: 1, IsDisposed: true } || !game.Loop.IsDisposed)
                throw new InvalidOperationException("Window did not resume and shut down exactly once.");
            Console.WriteLine($"PASS Win32 activation, paused pump, resize, resume and shutdown ({game.frames} frames, dynamic={dynamicPacing}).");
        }
        finally { Directory.Delete(data, true); }
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        frames++;
        if (frames == 2) Activate(true);
        if (frames == 3)
        {
            RunWhenInactive = false;
            Activate(false);
        }
        if (resumed && Render.ScreenWidth == 360)
        {
            if (dynamicPacing && (Presentation.Status.RateLimit != 45 ||
                Presentation.Status.ProcessedRevision != Presentation.Status.Revision))
                throw new InvalidOperationException("A request from the paused loop did not apply on resume.");
            RequestExit();
        }
        if (frames > 120) throw new TimeoutException("Activation sequence did not finish.");
    }

    protected override void OnActiveChanged(bool active)
    {
        if (frames < 3) return;
        if (!active)
        {
            pausedFrame = frames;
            Loop.Post(() =>
            {
                if (IsActive || Current != this || frames != pausedFrame)
                    throw new InvalidOperationException("Paused callback ran outside the inactive application.");
                if (dynamicPacing)
                {
                    if (Presentation.Status.RefreshBoostRequested)
                        throw new InvalidOperationException("The suspended window kept its display boost.");
                    Presentation.Request(Presentation.Requested with { Rate = RenderRate.Cap(45) });
                    if (Presentation.Status.State != PresentationState.Suspended)
                        throw new InvalidOperationException("Inactive request was processed without a frame.");
                }
                host.SetPreferredWindowSize(360, 270);
                Activate(true);
            });
        }
        else
        {
            if (pausedFrame == 0 || pausedFrame != frames) throw new InvalidOperationException("Inactive game drew a frame.");
            resumed = true;
        }
    }

    protected override void OnDispose()
    {
        if (!Loop.Lifetime.IsCancellationRequested || Current != this) throw new InvalidOperationException();
        closes++;
    }

    private void Activate(bool active) => SendMessageW(host.WindowHandle, Win32Native.WM_ACTIVATEAPP, active ? 1 : 0, 0);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
}
