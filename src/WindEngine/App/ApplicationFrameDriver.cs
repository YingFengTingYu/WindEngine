using System.Diagnostics;
using WindEngine.Diagnostics;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.UI.Core;

namespace WindEngine.App;

/// <summary>Drives simulation and recording. Only the platform can present a completed frame.</summary>
internal sealed class ApplicationFrameDriver
{
    private readonly ApplicationServices services;
    private readonly Action<TimeSpan> update;
    private readonly Action<DrawingContext, double> draw;
    private readonly Action<TimeSpan> updateStep;
    private UiNode narratedFocus;
    private int narratedRevision;
    private bool stopRequested;
    private int framesSinceTrim;

    internal FrameScheduler Scheduler { get; }
    internal Animation.TweenPlayer Tweens { get; } = new();
    internal RuntimeDiagnostics Diagnostics { get; }
    private bool recording;

    internal ApplicationFrameDriver(ApplicationServices services, FrameScheduleOptions schedule,
        Action<TimeSpan> update, Action<DrawingContext, double> draw)
    {
        this.services = services;
        Diagnostics = new(services);
        this.update = update;
        this.draw = draw;
        Scheduler = new(schedule);
        updateStep = UpdateStep;
    }

    internal void SetActive(bool active)
    {
        Scheduler.Reset();
        services.Input.SetActive(active);
        services.Videos.SetActive(active);
        services.Audio?.SetActive(active);
        services.Microphone.SetActive(active);
        services.Narration.Suspend(!active);
        narratedFocus = null;
    }

    internal void RequestStop()
    {
        stopRequested = true;
        services.Input.Stop();
        Scheduler.Reset();
    }

    internal void Run(TimeSpan elapsed, bool render, TimeSpan drawElapsed)
    {
        if (!render || !Diagnostics.Enabled) { RunFrame(elapsed, render); return; }
        recording = true;
        Diagnostics.Begin(drawElapsed);
        try
        {
            RunFrame(elapsed, render);
            if (!stopRequested) Diagnostics.End();
        }
        finally
        {
            recording = false;
            Diagnostics.StopRecording();
        }
    }

    private void RunFrame(TimeSpan elapsed, bool render)
    {
        if (++framesSinceTrim == 120)
        {
            framesSinceTrim = 0;
            Assets.Storage.AssetDecodeBuffers.TrimExpired(System.Diagnostics.Stopwatch.GetTimestamp());
        }
        services.Input.Poll(elapsed);
        if (stopRequested) return;
        Scheduler.Advance(elapsed, updateStep);
        if (stopRequested) return;
        services.Videos.Advance(elapsed);
        if (stopRequested) return;
        services.Audio?.Update(elapsed);
        if (stopRequested) return;

        if (render) Draw();
    }

    internal void Draw()
    {
        var graphics = services.Graphics;
        var render = services.Render;
        graphics.Reset();
        try
        {
            render.GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            try
            {
                render.BeginAppFrame();
                long start = recording ? Stopwatch.GetTimestamp() : 0;
                draw(graphics, Scheduler.Interpolation);
                if (recording) { Diagnostics.DrawTime(start); start = Stopwatch.GetTimestamp(); }
                if (!stopRequested) services.UI.Draw(graphics);
                if (recording) Diagnostics.UiTime(start);
            }
            finally { render.GraphicsDriver.EndFrame(); }
            if (!stopRequested && Diagnostics.Page != DiagnosticsPage.Hidden)
            {
                // A driver may submit deferred batches only at EndFrame. Isolate overlay commands.
                Diagnostics.StopRecording();
                render.GraphicsDriver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                try { Diagnostics.DrawOverlay(graphics); }
                finally { render.GraphicsDriver.EndFrame(); }
            }
            if (!stopRequested) render.CompositeAppFrame();
        }
        finally
        {
            try { render.EndAppFrame(); }
            finally { services.Fonts.TrimAtlasCache(); }
        }
    }

    private void UpdateStep(TimeSpan step)
    {
        long start = recording ? Stopwatch.GetTimestamp() : 0;
        Tweens.Update(step.TotalSeconds);
        if (stopRequested) return;
        update(step);
        if (stopRequested) return;
        if (recording) { Diagnostics.UpdateTime(start); start = Stopwatch.GetTimestamp(); }
        services.UI.Update();
        if (!stopRequested) NarrateFocus();
        if (recording) Diagnostics.UiTime(start);
    }

    private void NarrateFocus()
    {
        if (!services.Narration.Enabled)
        {
            narratedFocus = null;
            return;
        }

        var (scope, focus) = services.UI.GetAccessibilityFocus();
        var node = focus ?? scope;
        if (node == narratedFocus && (node == null || !node.AccessibilityLiveUpdates || node.AccessibilityRevision == narratedRevision)) return;
        narratedFocus = node;
        if (node == null)
        {
            services.Narration.ClearContext();
            return;
        }
        narratedRevision = node.AccessibilityRevision;
        var info = node.GetAccessibilityInfo();
        string text = info.Name;
        if (!info.Password) text = Append(text, info.Value);
        if (info.Checked is bool selected)
        {
            bool chinese = services.Narration.Settings.Language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
            text = Append(text, chinese ? (selected ? "已选中" : "未选中") : (selected ? "Checked" : "Unchecked"));
        }
        text = Append(text, info.Description);
        if (!string.IsNullOrWhiteSpace(text)) services.Narration.Speak(text, force: true);
        else services.Narration.ClearContext();

        static string Append(string first, string next) => string.IsNullOrWhiteSpace(next) ? first :
            string.IsNullOrWhiteSpace(first) ? next : BclCompat.Concat(first, " ", next);
    }
}
