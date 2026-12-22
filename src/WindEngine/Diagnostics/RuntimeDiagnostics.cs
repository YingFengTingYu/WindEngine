using System.Diagnostics;
using WindEngine.App;
using WindEngine.Assets.Delivery;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loading;

namespace WindEngine.Diagnostics;

public enum DiagnosticsPage { Hidden, Overview, Memory, Resources, Delivery, Leases, Audio }

/// <summary>CPU times are in milliseconds. Frame interval comes from the host and may include presentation waits.</summary>
public readonly record struct FrameSample(long Frame, double IntervalMs, double CpuMs, double UpdateMs, double DrawMs,
    double UiMs, int Steps, int TargetSwitches, int? DrawCalls, long? Triangles, int? TextureSwitches, long HeapBytes,
    long TextureBytes, long TargetBytes, long BufferBytes, long AtlasBytes, long BudgetBytes, int Voices,
    RenderTargetPoolStatistics Pool, ResourcePreparationStatus Preparation, AssetDownloadProgress? Delivery)
{
    public double Fps => IntervalMs > 0 ? 1000 / IntervalMs : 0;
    public long GraphicsBytes => TextureBytes + TargetBytes + BufferBytes;
}

public sealed record ResourceChange(ResourceId Id, int LoadedDelta, int LeaseDelta, long TextureBytesDelta,
    long Reads, long Restorations, TimeSpan LoadTime);

public sealed record DiagnosticsSnapshot(FrameSample Frame, ResourceResidency[] Resources, ResourceLeaseInfo[] Leases)
{
    /// <summary>Aggregate all live variants and retired versions of a logical ID. Counters may reset on reload.</summary>
    public ResourceChange[] CompareTo(DiagnosticsSnapshot baseline)
    {
        BclCompat.ThrowIfNull(baseline);
        var before = baseline.Resources.ToLookup(r => r.Id);
        var after = Resources.ToLookup(r => r.Id);
        var result = new List<ResourceChange>();
        foreach (var id in before.Select(g => g.Key).Union(after.Select(g => g.Key)))
        {
            var a = before[id];
            var b = after[id];
            long Delta(Func<ResourceResidency, long> select) => b.Sum(select) - a.Sum(select);
            var change = new ResourceChange(id, b.Count(x => x.IsLoaded) - a.Count(x => x.IsLoaded),
                b.Sum(r => r.LeaseCount) - a.Sum(r => r.LeaseCount), Delta(r => r.ResidentTextureBytes),
                Delta(r => r.Statistics.SynchronousReadCount + r.Statistics.BackgroundReadCount),
                Delta(r => r.Statistics.TextureRestorationCount), TimeSpan.FromTicks(Delta(r => r.Statistics.TotalLoadTime.Ticks)));
            if (change.LoadedDelta != 0 || change.LeaseDelta != 0 || change.TextureBytesDelta != 0 ||
                change.Reads != 0 || change.Restorations != 0 || change.LoadTime != TimeSpan.Zero) result.Add(change);
        }
        return result.ToArray();
    }
}

/// <summary>Per-application ring buffer and optional debug overlay. All methods run on the application thread.</summary>
public sealed class RuntimeDiagnostics
{
    private readonly ApplicationServices services;
    private FrameSample[]? history;
    private int cursor;
    private long serial;
    private long start, updates, draws, ui;
    private int steps, targets, calls, switches;
    private long triangles;
    private object? previousTexture;
    private bool measured;
    private DiagnosticsPage page;
    private WindEngine.Fonts.Font? font;
    private string[] details = Array.Empty<string>();
    private long refresh;
    private double interval;
    private bool enabled;
    internal RuntimeDiagnostics(ApplicationServices services) => this.services = services;
    public bool Enabled
    {
        get => enabled;
        set
        {
            if (value) history ??= new FrameSample[240];
            else { page = DiagnosticsPage.Hidden; services.Render.RenderDevice.Recorder = null; previousTexture = null; }
            enabled = value;
        }
    }
    public DiagnosticsPage Page
    {
        get => page;
        set
        {
            if (value != DiagnosticsPage.Hidden) Enabled = true;
            page = value;
            refresh = 0;
        }
    }
    public int Count { get; private set; }
    public FrameSample Latest => Count == 0 ? default : history![(cursor + history.Length - 1) % history.Length];
    public AssetDownloadPlan? Download { get; set; }
    public DiagnosticsSnapshot? Baseline { get; set; }
    public event Action<FrameSample>? FrameCompleted;

    public FrameSample[] CaptureFrames()
    {
        var result = new FrameSample[Count];
        for (int i = 0; i < Count; i++) result[i] = history![(cursor - Count + i + history.Length) % history.Length];
        return result;
    }

    public DiagnosticsSnapshot CaptureSnapshot() => new(Latest, services.Resources.CaptureAllResidency(),
        services.Resources.CaptureLeases());

    public void WriteCsv(TextWriter output)
    {
        BclCompat.ThrowIfNull(output);
        output.WriteLine("frame,interval_ms,cpu_ms,update_ms,draw_ms,ui_ms,steps,target_switches,draw_calls,triangles,texture_switches,heap_bytes,texture_bytes,target_bytes,buffer_bytes,atlas_bytes,budget_bytes,voices,pool_hits,pool_misses,idle_bytes,pending,network_bytes");
        foreach (var s in CaptureFrames())
            output.WriteLine(FormattableString.Invariant($"{s.Frame},{s.IntervalMs:F4},{s.CpuMs:F4},{s.UpdateMs:F4},{s.DrawMs:F4},{s.UiMs:F4},{s.Steps},{s.TargetSwitches},{s.DrawCalls},{s.Triangles},{s.TextureSwitches},{s.HeapBytes},{s.TextureBytes},{s.TargetBytes},{s.BufferBytes},{s.AtlasBytes},{s.BudgetBytes},{s.Voices},{s.Pool.Hits},{s.Pool.Misses},{s.Pool.IdleBytes},{s.Preparation.PendingCount},{s.Delivery?.NetworkBytes}"));
    }

    internal void Begin(TimeSpan elapsed)
    {
        interval = elapsed.TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        updates = draws = ui = triangles = 0;
        steps = calls = targets = switches = 0;
        measured = false;
        previousTexture = null;
        services.Render.RenderDevice.Recorder = this;
    }

    internal void UpdateTime(long timestamp) { updates += Stopwatch.GetTimestamp() - timestamp; steps++; }
    internal void UiTime(long timestamp) => ui += Stopwatch.GetTimestamp() - timestamp;
    internal void DrawTime(long timestamp) => draws += Stopwatch.GetTimestamp() - timestamp;
    internal void TargetChanged() => targets++;
    internal void RecordDraw(long triangleCount, object? texture = null)
    {
        measured = true;
        if (calls > 0 && !Equals(previousTexture, texture)) switches++;
        previousTexture = texture;
        calls++;
        triangles += triangleCount;
    }

    internal void StopRecording()
    {
        services.Render.RenderDevice.Recorder = null;
        previousTexture = null;
    }

    internal void End()
    {
        StopRecording();
        if (!Enabled) return;
        static double Ms(long ticks) => ticks * (1000d / Stopwatch.Frequency);
        var memory = services.Render.Memory;
        var frame = new FrameSample(++serial, interval, Ms(Stopwatch.GetTimestamp() - start), Ms(updates), Ms(draws),
            Ms(ui), steps, targets, measured ? calls : null, measured ? triangles : null, measured ? switches : null,
            GC.GetTotalMemory(false), memory.TextureBytes, memory.RenderTargetBytes, memory.BufferBytes,
            services.Fonts.AtlasBytes, memory.BudgetBytes, services.Audio?.OccupiedVoices ?? 0, services.Render.RenderTargets.Statistics,
            services.Resources.CapturePreparation(), Download?.Progress);
        history![cursor] = frame;
        cursor = (cursor + 1) % history.Length;
        Count = Math.Min(Count + 1, history.Length);
        FrameCompleted?.Invoke(frame);
    }

    private static double MiB(long bytes) => bytes / 1048576d;
    private string[] Lines()
    {
        var s = Latest;
        var p = s.Pool;
        switch (page)
        {
            case DiagnosticsPage.Audio:
                return services.Audio?.DescribeAudio() ?? ["No audio device."];
            case DiagnosticsPage.Memory:
                var memory = services.Render.Memory;
                return [
#if ILBACKPORT_WP7
                    $"Managed heap {MiB(s.HeapBytes):F1} MiB",
#else
                    $"Managed heap {MiB(s.HeapBytes):F1} MiB    GC {GC.CollectionCount(0)} / {GC.CollectionCount(1)} / {GC.CollectionCount(2)}",
#endif
                    $"Graphics {MiB(s.GraphicsBytes):F1} / {MiB(s.BudgetBytes):F1} MiB    {memory.Pressure}",
                    $"Textures {MiB(s.TextureBytes):F1}    RT {MiB(s.TargetBytes):F1}    Buffers {MiB(s.BufferBytes):F1} MiB",
                    $"Atlas {MiB(s.AtlasBytes):F2} MiB    Evicted {memory.EvictionCount}    Restored {memory.RestorationCount}",
                    $"RT pool    {p.InUse} used    {p.Idle} idle ({MiB(p.IdleBytes):F2} MiB)",
                    $"Hits {p.Hits}    Misses {p.Misses}    Evictions {p.Evictions}"];
            case DiagnosticsPage.Delivery:
                var load = s.Preparation;
                return [
                    s.Delivery is { } d ? $"{d.Stage}   {d.Bundle}   {d.ReadyBundles}/{d.TotalBundles}" : "No download plan attached",
                    s.Delivery is { } bytes ? $"Ready {MiB(bytes.ReadyBytes):F1} / {MiB(bytes.TotalBytes):F1} MiB    {bytes.BytesPerSecond / 1024:F0} KiB/s" : "",
                    $"Local preparation    {load.PendingCount} pending    {load.StartedCount} started",
                    $"Reserved {MiB(load.ReservedBytes):F1} / {MiB(load.BudgetBytes):F1} MiB"];
            case DiagnosticsPage.Leases:
                return services.Resources.CaptureLeases().OrderByDescending(x => x.IsAbandoned).Take(10)
                    .Select(x => $"{(x.IsAbandoned ? "!" : "")}{x.Id}   {x.Kind}   {x.Owner}").DefaultIfEmpty("No leases recorded. Enable Detailed before loading.").ToArray();
            case DiagnosticsPage.Resources:
                var snap = CaptureSnapshot();
                if (Baseline != null)
                    return snap.CompareTo(Baseline).OrderByDescending(x => x.TextureBytesDelta).Take(10)
                        .Select(x => $"{x.Id}   leases {x.LeaseDelta:+0;-0;0}   {MiB(x.TextureBytesDelta):+0.00;-0.00;0} MiB   reads {x.Reads}")
                        .DefaultIfEmpty("No resource changes").ToArray();
                return snap.Resources.Where(r => r.IsLoaded).OrderByDescending(r => r.Statistics.MaxLoadTime).ThenByDescending(r => r.ResidentTextureBytes)
                    .Take(10).Select(r => $"{r.Id}   {r.LeaseCount} leases   {MiB(r.ResidentTextureBytes):F2} MiB   {r.Statistics.MaxLoadTime.TotalMilliseconds:F1} ms")
                    .DefaultIfEmpty("No loaded resources").ToArray();
            default:
                return [
                    $"{s.Fps:F1} FPS    {s.IntervalMs:F2} ms    CPU {s.CpuMs:F2} ms",
                    $"Update {s.UpdateMs:F2} ({s.Steps})    Draw {s.DrawMs:F2}    UI {s.UiMs:F2} ms",
                    $"Draws {s.DrawCalls?.ToString() ?? "-"}    Triangles {s.Triangles?.ToString() ?? "-"}    Texture changes {s.TextureSwitches?.ToString() ?? "-"}",
                    $"Heap {MiB(s.HeapBytes):F1}    Graphics {MiB(s.GraphicsBytes):F1} MiB    Voices {s.Voices}",
                    $"Target switches {s.TargetSwitches}    Pool {p.InUse} used / {p.Idle} idle"];
        }
    }

    internal void DrawOverlay(DrawingContext g)
    {
        if (page == DiagnosticsPage.Hidden || Count == 0) return;
        if (refresh <= serial) { details = Lines(); refresh = serial + 10; }
        font ??= services.Fonts.Create(13);
        g.Reset();
        g.PushState();
        try
        {
            g.Font = font;
            g.Color = new Color(10, 18, 32, 220);
            g.FillRect(new Rect(6, 6, 480, 82 + 18 * details.Length));
            g.Color = new Color(114, 222, 245);
            g.DrawString($"WindEngine    {page}    /    Frame {serial}", 16, 25);
            int y = 46;
            g.Color = Color.White;
            foreach (var line in details) { g.DrawString(line, 16, y); y += 18; }
            for (int i = 0; i < Count; i++)
            {
                double ms = history![(cursor - Count + i + history.Length) % history.Length].IntervalMs;
                int h = (int)Math.Clamp(ms, 1, 40);
                g.Color = ms > 33.34 ? new Color(255, 116, 84) : new Color(77, 204, 173);
                g.FillRect(new Rect(6 + i * 2, y + 35 - h, 2, h));
            }
        }
        finally { g.PopState(); }
    }

    internal void Release()
    {
        StopRecording();
        font?.Dispose();
        font = null;
        Download = null;
        Baseline = null;
        FrameCompleted = null;
    }
}
