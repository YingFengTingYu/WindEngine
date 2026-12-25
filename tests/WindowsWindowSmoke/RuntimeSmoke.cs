using WindEngine;
using WindEngine.Animation;
using WindEngine.App;
using WindEngine.Diagnostics;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Windows;

internal sealed class RuntimeSmoke : Application
{
    private int frames;
    private float fraction;
    private readonly int[] pixels = new int[32 * 16];

    private RuntimeSmoke(AppHostServices services) : base(services)
    {
        RunWhenInactive = true;
        Diagnostics.Page = DiagnosticsPage.Overview;
        Tweens.Play(Tween.Sequence().Append(Tween.To(0f, 1f, x => fraction = x, .5, Ease.InOutQuad))
            .SetLoops(-1, LoopType.Yoyo));
    }

    internal static void Run(GraphicsBackend backend)
    {
        var data = Directory.CreateTempSubdirectory("WindEngine-runtime-");
        try
        {
            using var host = new WindowsHost(new WindowOptions("WindEngine runtime smoke", data.FullName)
            {
                Width = 640, Height = 360, Backend = backend, EnableAudio = false
            });
            RuntimeSmoke app = null;
            host.Run(services => app = new RuntimeSmoke(services));
            var sample = app.Diagnostics.Latest;
            if (app.frames != 20 || sample.Pool.Hits < 20 || sample.Pool.Misses != 2 ||
                sample.DrawCalls is null or 0 || sample.Triangles is null or 0)
                throw new Exception($"Unexpected frame sample {sample}");
            Console.WriteLine($"PASS {backend} ({host.GraphicsBackendName}): {sample.Pool.Hits} hits, {sample.Pool.Misses} misses, {sample.DrawCalls} draws, {sample.Triangles} triangles.");
        }
        finally { data.Delete(true); }
    }

    protected override void OnDraw(DrawingContext g, double interpolation)
    {
        g.Clear(Color.Black);
        using var output = Render.BorrowRenderTarget(32, 16);
        using (var surface = Render.BorrowGraphics(output.Image))
        {
            var screen = surface.Graphics;
            screen.Clear(Color.Black);
            for (int i = 0; i < 2; i++)
            {
                using var layer = Render.BorrowRenderTarget(16, 16);
                using (var temp = Render.BorrowGraphics(layer.Image))
                    temp.Graphics.Clear(i == 0 ? new Color(255, 0, 0) : new Color(0, 255, 0));
                screen.DrawImage(layer.Image, i * 16, 0);
            }
        }
        Render.GraphicsDriver.GetImageData(output.Image, pixels);
        if (pixels[8 * 32 + 8] != unchecked((int)0xff0000ff) || pixels[8 * 32 + 24] != unchecked((int)0xff00ff00))
            throw new Exception($"Reusing an attachment changed pending draws: {pixels[264]:x8} {pixels[280]:x8}.");
        g.DrawImage(output.Image, 40 + (int)(fraction * 280), 264);
        Diagnostics.Page = (DiagnosticsPage)(1 + frames / 4);
        if (++frames == 20) RequestExit();
    }
}
