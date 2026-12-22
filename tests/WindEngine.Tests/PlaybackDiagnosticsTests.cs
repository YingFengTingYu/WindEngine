using WindEngine;
using WindEngine.Animation;
using WindEngine.Diagnostics;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;

internal static class PlaybackDiagnosticsTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Playback()
    {
        float value = 0, alpha = 0;
        var events = new List<int>();
        using var sequence = Tween.Sequence()
            .Append(Tween.To(0f, 1f, x => value = x, .2))
            .Join(Tween.To(0f, 1f, x => alpha = x, .1))
            .Append(Tween.To(1f, 2f, x => value = x, .2))
            .At(.18, () => events.Add(2))
            .At(.12, () => { Check(Math.Abs(value - .6f) < .001f, "Marker sampled at wrong time"); events.Add(1); })
            .OnComplete(() => events.Add(3));
        sequence.Update(.1);
        sequence.Update(.12);
        Check(events.SequenceEqual([1, 2]) && alpha == 1 && Math.Abs(value - 1.1) < .001, "Skipped markers or join");
        sequence.Seek(.05);
        sequence.Pause();
        sequence.Update(3);
        Check(events.Count == 2 && value == .25f, "Seek or pause delivered events");
        sequence.Resume();
        sequence.Speed = 2;
        sequence.Update(.175);
        Check(sequence.IsComplete && value == 2 && events.SequenceEqual([1, 2, 1, 2, 3]), "Completion");
        sequence.Reverse();
        sequence.Update(.2);
        Check(value == 0 && events.SequenceEqual([1, 2, 1, 2, 3, 2, 1, 3]), "Reverse playback");
        events.Clear();
        var yoyo = Tween.Sequence().At(0, () => events.Add(0)).At(.5, () => events.Add(1))
            .At(1, () => events.Add(2)).SetLoops(2, LoopType.Yoyo);
        yoyo.Update(2.5);
        Check(events.SequenceEqual([0, 1, 2, 1, 0]) && yoyo.IsComplete, "Yoyo endpoints");
        int restarts = 0;
        var repeat = Tween.Sequence().AppendInterval(.1).AppendCallback(() => restarts++).SetLoops(-1);
        repeat.Update(.35);
        repeat.Cancel();
        repeat.Update(1);
        Check(restarts == 3 && Math.Abs(repeat.Position - .05) < .001, "Repeat or cancel");
        var player = new TweenPlayer();
        var next = Tween.Sequence().AppendCallback(() => restarts++);
        player.Play(Tween.Sequence().AppendCallback(() => player.Play(next)));
        player.Update(.05);
        Check(!next.IsComplete, "Reentrant player update");
        player.Update(.05);
        Check(restarts == 4, "Deferred play");
        float delayed = -1;
        var instant = Tween.Sequence().AppendInterval(.5)
            .Append(Tween.To(0f, 1f, x => delayed = x, 0)).AppendInterval(.5);
        instant.Update(.25);
        Check(delayed == -1, "Delayed setter ran before its start");
        instant.Update(.25);
        Check(delayed == 1, "Instant track must apply at its start");
        instant.Reverse();
        instant.Update(.1);
        Check(delayed == 0, "Reversing an instant track must restore the initial value");
        instant.Seek(.75);
        Check(delayed == 1, "Seeking past an instant track");
        instant.Seek(0);
        Check(delayed == 0, "Seeking before an instant track");
        var curve = Ease.CubicBezier(.42f, 0, .58f, 1);
        Check(Math.Abs(Ease.Evaluate(0, 20, 10, 0, 10, curve) - 5) < .001f, "Bezier");
        Color color = default;
        Tween.To(Color.Black, Color.White, c => color = c, 1, Ease.OutBack).Sample(.7);
        Check(color.Red == 255 && color.Alpha == 255, "Color clipping");
    }

    public static void Pool()
    {
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost(256, 256)));
        var pool = render.RenderTargets;
        var a = render.BorrowRenderTarget(64, 32);
        var first = a.Image;
        using (var graphics = render.BorrowGraphics(first))
        {
            graphics.Graphics.Clear(Color.Transparent);
            using var nested = render.BorrowGraphics();
            try { a.Dispose(); throw new Exception("Returned active target"); }
            catch (InvalidOperationException) { }
        }
        var b = render.BorrowRenderTarget(64, 32);
        Check(b.Image != first, "Aliased simultaneous leases");
        a.Dispose();
        a.Dispose();
        var c = render.BorrowRenderTarget(64, 32);
        Check(c.Image == first && pool.Statistics.Hits == 1, "No reuse");
        c.Dispose();
        using (var ms = render.BorrowRenderTarget(64, 32, true))
            Check(ms.Image != first && ms.Image.RequestedSampleCount == 4, "MSAA aliased");
        b.Dispose();
        Check(pool.Statistics.IdleBytes == render.Memory.RenderTargetBytes && pool.Statistics.IdleBytes > 0, "Pool memory");
        pool.MaxIdleBytes = 64 * 32 * 4;
        Check(pool.Statistics.Idle == 1, "Pool budget");
        pool.IdleFrames = 1;
        render.BeginAppFrame();
        render.EndAppFrame();
        Check(pool.Statistics.Idle == 0, "Idle eviction");
        pool.IdleFrames = 0;
        render.Memory.BudgetBytes = 10;
        render.BeginAppFrame();
        render.BorrowRenderTarget(8, 8).Dispose();
        render.EndAppFrame();
        Check(pool.Statistics.Idle == 0, "Pressure eviction");
        var pending = render.BorrowRenderTarget(8, 8);
        var retired = pending.Image;
        using var kept = render.BorrowRenderTarget(8, 8);
        var spare = render.BorrowRenderTarget(8, 8);
        var idle = spare.Image;
        spare.Dispose();
        pool.BeginDeviceReset();
        pool.BeginDeviceReset();
        Check(idle.IsDisposed && pool.Statistics.IdleBytes == 0 && kept.WasReset, "Reset retained temporary content");
        try { render.BorrowRenderTarget(8, 8); throw new Exception("Borrowed while resetting"); }
        catch (InvalidOperationException) { }
        pending.Dispose();
        Check(retired.IsDisposed && pool.Statistics.InUse == 1, "Release between resets");
        pool.EndDeviceReset();
        var held = kept.Image;
        using (var drawing = render.BorrowGraphics(held)) drawing.Graphics.Clear(Color.Transparent);
        kept.Dispose();
        Check(held.IsDisposed && pool.Statistics.InUseBytes == 0 && pool.Statistics.Idle == 0, "Returned a stale lease");
        var live = render.BorrowRenderTarget(16, 16);
        Check(!live.WasReset, "New lease inherited reset");
        var target = live.Image;
        render.Dispose();
        live.Dispose();
        Check(target.IsDisposed, "Context did not release active targets");
    }

    public static void Diagnostics()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost(640, 360)));
        app.Initialize();
        app.Resize(640, 360, 640, 360);
        var perf = app.Diagnostics;
        float alpha = 0;
        app.Tweens.Play(Tween.Sequence().Append(Tween.To(0f, 1f, x => alpha = x, .5)));
        app.Tick(TimeSpan.FromMilliseconds(20));
        Check(perf.Count == 0 && alpha > 0, "Disabled diagnostics or fixed tween update");
        perf.Enabled = true;
        perf.Baseline = perf.CaptureSnapshot();
        foreach (var page in Enum.GetValues<DiagnosticsPage>())
        {
            perf.Page = page;
            app.Tick(TimeSpan.FromMilliseconds(20));
            Check(perf.Latest.Steps >= 1 && perf.Latest.Fps == 50, "Frame counters");
        }
        perf.Page = DiagnosticsPage.Hidden;
        for (int i = 0; i < 245; i++) app.Tick(TimeSpan.FromMilliseconds(20));
        var samples = perf.CaptureFrames();
        Check(samples.Length == 240 && samples[0].Frame + 239 == samples[^1].Frame && alpha == 1, "History order");
        using var csv = new StringWriter();
        perf.WriteCsv(csv);
        Check(csv.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length == 241, "CSV");
        var id = new ResourceId("scene", "logo");
        var snap = new DiagnosticsSnapshot(default, [new ResourceResidency(id, "wind.image", 1, 1, true, 8, 8) { ResidentTextureBytes = 256 }], []);
        var empty = new DiagnosticsSnapshot(default, [], []);
        Check(snap.CompareTo(empty).Single().LeaseDelta == 1 && empty.CompareTo(snap).Single().TextureBytesDelta == -256, "Diff");
        perf.Enabled = false;
        long last = perf.Latest.Frame;
        app.Tick(TimeSpan.FromMilliseconds(20));
        Check(perf.Latest.Frame == last, "Still collecting");
    }
}
