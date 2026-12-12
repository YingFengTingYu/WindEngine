using WindEngine;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using WindEngine.Build;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.UI.Controls;
using WindEngine.Video;
using WindEngine.Video.Managed;

internal static class VideoOutputTests
{
    private const int Rate = 48000;
    private const int Prefill = 6000;
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    // The same producer and output stage as Windows. Only the final device pull is deterministic.
    private sealed class Output(IScheduledPcmOutput scheduled = null) : BufferedAudioDevice, IDisposable
    {
        public override IScheduledPcmOutput OpenScheduledOutput() => scheduled;
        private readonly BufferedPcmBus music = new(new(Rate, 2), 512, Prefill, 12512, false);
        protected override IMusicBus Music => music;
        public override AudioFormat MixFormat => new(Rate, 2);
        internal float[] Pull(int frames = Prefill)
        {
            float[] block = new float[frames * 2];
            MixInto(block, frames);
            return block;
        }
        public void Dispose() => music.Dispose();
    }

    private sealed class Ramp : IPcmSource
    {
        public bool IsActive => true;
        internal int Frames;
        public void MixInto(float[] destination, int frameCount)
        {
            for (int i = 0; i < frameCount; i++)
                destination[2 * i] = destination[2 * i + 1] = ++Frames / 65536f;
        }
    }

    private static TestApp Create(Output output, out ResourceRef<VideoClip> asset)
    {
        var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()), output);
        app.Initialize();
        app.Resources.Mount(new TestCatalog("video", new CompiledResource[]
        {
            new("clip", "movies", "wind.video", 1, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "video", "pattern.mp4")))
        }).Open());
        asset = app.Resources.Get<VideoClip>(new("video", "clip"));
        app.Videos.Backend = new ManagedVideoBackend();
        return app;
    }

    private static void Prime(TestApp app)
    {
        for (int i = 0; i < 32; i++) app.Videos.Advance(TimeSpan.Zero);
        app.Audio.CommitChanges();
    }

    internal static void Transport()
    {
        using var output = new Output();
        using var app = Create(output, out var asset);
        using var player = app.Videos.Open(asset);
        player.Play();
        Prime(app);
        Check(player.Position == TimeSpan.Zero && player.Frame != null, $"Producer advanced the clock: {player.Position} {player.Error}");
        var surface = player.Frame;
        player.Pause();
        Check(output.Pull().All(x => x == 0), "Pause left primed audio.");
        player.Play();
        Prime(app);
        var first = output.Pull();
        Check(first.Count(x => x != 0) > 10000 && player.Position.TotalMilliseconds == 125, "First pull did not consume 6000 stereo frames.");
        player.Pause();
        Check(player.Position.TotalMilliseconds == 125 && output.Pull().All(x => x == 0), "Pause lost the last callback.");
        player.Play();
        Prime(app);
        player.Seek(Second);
        Check(player.Position == Second && output.Pull().All(x => x == 0), "Seek leaked old audio.");
        Prime(app);
        var later = output.Pull();
        Check(later.Any(x => x != 0) && !first.SequenceEqual(later), "Forward seek replayed the same samples.");
        player.Seek(TimeSpan.Zero);
        Prime(app);
        Check(first.SequenceEqual(output.Pull()) && ReferenceEquals(surface, player.Frame), "Reverse seek did not restore the first samples and texture.");
        app.SetActive(false);
        Check(output.Pull().All(x => x == 0) && player.Position.TotalMilliseconds == 125, "Suspended video emitted sound.");
        player.Pause();
        app.SetActive(true);
        Prime(app);
        Check(output.Pull().All(x => x == 0) && player.State == VideoPlaybackState.Paused, "Foreground overrode explicit pause.");
        player.Play();
        Prime(app);
        var underrun = output.Pull(18000);
        Check(underrun[24000..].All(x => x == 0) && player.Position.TotalMilliseconds == 500, "Underrun lost device time.");
        Prime(app);
        var recovered = output.Pull();
        player.Seek(TimeSpan.Zero);
        Prime(app);
        for (int i = 0; i < 4; i++) { output.Pull(); Prime(app); }
        Check(output.Pull().SequenceEqual(recovered), "Late audio replayed after an underrun.");
        player.Seek(TimeSpan.FromDays(1));
        Prime(app);
        Check(player.State == VideoPlaybackState.Ended && player.Position == player.Duration && output.Pull().All(x => x == 0),
            $"Past end: {player.State}, {player.Position}/{player.Duration}, {player.Error}");
        player.IsLooping = true;
        player.Play();
        Prime(app);
        player.Seek(player.Duration - TimeSpan.FromMilliseconds(10));
        Prime(app);
        output.Pull(960);
        Prime(app);
        Check(player.State == VideoPlaybackState.Playing && player.Position == TimeSpan.Zero && first.SequenceEqual(output.Pull()),
            "Loop did not restart at the first sample.");
        player.Dispose();
        Check(surface.IsDisposed && player.Frame == null && output.Pull().All(x => x == 0), "Closing retained the texture or audio.");
        Console.WriteLine($"Video 48000 Hz: prefill={Prefill}, before output=0 ms, first pull=125 ms, nonzero={first.Count(x => x != 0)}.");
    }

    internal static void Concurrent()
    {
        using var output = new Output();
        var music = new Ramp();
        output.RegisterSource(music, AudioBus.Music);
        using var app = Create(output, out var asset);
        using var left = app.Videos.Open(asset);
        using var right = app.Videos.Open(asset);
        left.Play();
        right.Play();
        Prime(app);
        Check(music.Frames == Prefill && right.Position == TimeSpan.Zero && left.Position == TimeSpan.Zero, "Only music should be pre-mixed.");
        var both = output.Pull(256);
        Check(both.Any(x => x < 0), "No soundtrack over music.");
        left.Pause();
        left.Seek(Second);
        left.Dispose();
        var single = output.Pull(256);
        right.Pause();
        var alone = output.Pull(512);
        Check(right.Position == TimeSpan.FromSeconds(512d / Rate) && single.Any(x => x < 0), "Second player lost its queue.");
        for (int i = 0; i < alone.Length; i++)
            Check(alone[i] == (513 + i / 2) / 65536f, $"Unrelated music skipped at {i}.");
        right.Play();
        Prime(app);
        app.Dispose();
        Check(right.State == VideoPlaybackState.Disposed && output.Pull(1)[0] == 1025 / 65536f, "App teardown stopped a borrowed device.");
    }

    private sealed class TrackedStream(byte[] data) : MemoryStream(data)
    {
        internal int Closes;
        protected override void Dispose(bool disposing)
        {
            if (disposing) Closes++;
            base.Dispose(disposing);
        }
    }

    private sealed class Alpha : IVideoAlphaTrack
    {
        public int Width => 24;
        public int Height => 16;
        public TimeSpan Duration => Second;
        public int Closes;
        public ReadOnlySpan<byte> GetOpacity(TimeSpan presentationTime) => [128];
        public void Dispose() => Closes++;
    }

    private sealed class Scheduled : IScheduledPcmOutput
    {
        public long? PlayedFrames { get; set; } = 0;
        public float Volume { get; set; }
        public List<float> Samples { get; } = [];
        public void Submit(long startFrame, ReadOnlySpan<float> samples)
        {
            Check(startFrame * 2 == Samples.Count, "Discontinuous scheduled output.");
            Samples.AddRange(samples);
        }
        public void Reset() { Samples.Clear(); PlayedFrames = 0; }
        public bool FailOnDispose { get; init; }
        public void Dispose()
        {
            Reset();
            if (FailOnDispose) throw new IOException("device");
        }
    }

    internal static void ScheduledPlayback()
    {
        var scheduled = new Scheduled();
        using var output = new Output(scheduled);
        using var app = Create(output, out var asset);
        using var player = app.Videos.Open(asset);
        player.Play();
        Prime(app);
        Check(scheduled.Samples.Count == 24000 && output.Pull().All(x => x == 0) && player.Position == TimeSpan.Zero,
            "Scheduling is independent of the shared output and does not advance time.");
        var tail = scheduled.Samples.Skip(12000).ToArray();
        scheduled.PlayedFrames = 6000;
        player.Pause();
        Check(player.Position.TotalMilliseconds == 125 && scheduled.Samples.Count == 0, "Scheduled queue not canceled.");
        player.Play();
        Prime(app);
        Check(scheduled.Samples.Take(12000).SequenceEqual(tail), "Pause lost previously scheduled frames.");
        player.Volume = .25;
        Check(scheduled.Volume == .25f, "Scheduled volume.");
        player.Seek(Second);
        Check(scheduled.Samples.Count == 0, "Seek kept a stale schedule.");
        scheduled.PlayedFrames = null;
        app.Videos.Advance(TimeSpan.FromMilliseconds(100));
        Check(player.Position.TotalMilliseconds == 1100, "Unavailable scheduled output should use elapsed time.");
        scheduled.PlayedFrames = 0;
        Prime(app);
        Check(scheduled.Samples.Count != 0 && player.Position.TotalMilliseconds == 1100, "Output resumed at the wrong position.");
    }

    private sealed class Probe : IVideoBackend, IVideoPlayback
    {
        internal int Calls, Disposals;
        internal bool Fail;
        internal VideoDisplayArea Area;
        public IVideoPlayback Open(VideoClip clip, IGraphicsDriver graphics, IAudioDevice audio) => this;
        public Image Frame => null;
        public TimeSpan Duration => Second;
        public TimeSpan Position => TimeSpan.Zero;
        public float Volume { get; set; }
        public void SetPlaying(bool playing) { }
        public void SetDisplayArea(VideoDisplayArea area) => Area = area;
        public void Seek(TimeSpan position) { }
        public bool Advance(TimeSpan elapsed)
        {
            Calls++;
            if (Fail) throw new IOException("decode");
            return false;
        }
        public void Dispose()
        {
            Disposals++;
            if (Fail) throw new IOException("close");
        }
    }

    internal static void Ownership()
    {
        using var graphics = new HeadlessGraphicsDriver(new TestHost());
        var invalid = new TrackedStream([1, 2, 3]);
        var alpha = new Alpha();
        var backend = new ManagedVideoBackend();
        try { backend.Open(new VideoClip(() => invalid), graphics, null, alpha); throw new Exception("Invalid clip opened."); }
        catch (InvalidDataException) { }
        Check(invalid.Closes == 1 && alpha.Closes == 1, "Construction leaked the stream or optional track.");
        var streams = new List<TrackedStream>();
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "video", "pattern.mp4"));
        var clip = new VideoClip(() =>
        {
            var stream = new TrackedStream(bytes);
            streams.Add(stream);
            return stream;
        });
        var mask = new Alpha();
        using var failedOutput = new Output(new Scheduled { FailOnDispose = true });
        var masked = backend.Open(clip, graphics, failedOutput, mask);
        masked.SetPlaying(true);
        for (int i = 0; i < 32; i++) masked.Advance(TimeSpan.Zero);
        var texture = masked.Frame;
        Check(masked.Width == 24 && masked.Height == 16 && streams.Count == 2 && texture != null, "Masked picture duplicated decoding.");
        try { masked.Dispose(); throw new Exception("Lost cleanup error."); }
        catch (AggregateException error) when (error.InnerException is IOException) { }
        masked.Dispose();
        Check(texture.IsDisposed && mask.Closes == 1 && streams.All(s => s.Closes == 1), "Output failure leaked media resources.");

        using var output = new Output();
        using var app = Create(output, out var asset);
        var broken = new Probe { Fail = true };
        var live = new Probe();
        using var a = app.Videos.Open(asset, broken);
        using var b = app.Videos.Open(asset, live);
        var node = new UiVideoNode { OwnsPlayer = false, Player = b };
        b.SetDisplayArea(new(0, 0, 1, 1, true));
        node.Dispose();
        Check(!live.Area.IsVisible && live.Disposals == 0, "A borrowed player should just be hidden.");
        app.Videos.Advance(Second);
        Check(a.State == VideoPlaybackState.Failed && a.Error is AggregateException { InnerExceptions.Count: 2 } &&
            broken.Disposals == 1 && live.Calls == 1 && app.Videos.Backend is ManagedVideoBackend,
            "Failed player skipped a peer, lost cleanup errors or changed the default backend.");
        a.Dispose();
        var owner = new UiVideoNode { Player = b };
        owner.OnUnreachable();
        owner.Dispose();
        Check(live.Disposals == 1 && broken.Disposals == 1, "A player was released twice.");
        try { _ = asset.Value; throw new Exception("Video lease retained."); }
        catch (InvalidOperationException) { }
    }
}
