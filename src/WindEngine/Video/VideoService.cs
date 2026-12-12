using WindEngine.App;
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;

namespace WindEngine;

/// <summary>The engine owns scheduling. Backends receive one Advance call per presentation tick.</summary>
public interface IVideoBackend
{
    IVideoPlayback Open(VideoClip clip, IGraphicsDriver graphics, IAudioDevice audio);
}

public interface IVideoPlayback : IDisposable
{
    Image Frame { get; }
    int Width => Frame?.Width ?? 0;
    int Height => Frame?.Height ?? 0;
    TimeSpan Duration { get; }
    TimeSpan Position { get; }
    float Volume { get; set; }
    void SetPlaying(bool playing);
    void Seek(TimeSpan position);
    void SetDisplayArea(VideoDisplayArea area) { }
    /// <returns>True after the last picture and audio sample have finished.</returns>
    bool Advance(TimeSpan elapsed);
}

public sealed class VideoService
{
    private readonly AppLoop loop;
    private readonly IGraphicsDriver graphics;
    private readonly IAudioDevice audio;
    private readonly List<VideoPlayer> players = [];
    internal bool Active { get; private set; } = true;

    internal VideoService(AppLoop loop, IGraphicsDriver graphics, IAudioDevice audio, IVideoBackend backend)
    {
        this.loop = loop;
        this.graphics = graphics;
        this.audio = audio;
        Backend = backend;
    }

    /// <summary>Applies to subsequently opened players.</summary>
    public IVideoBackend Backend { get; set; }
    public VideoPlayer Open(ResourceRef<VideoClip> resource)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(loop.IsDisposed || loop.Lifetime.IsCancellationRequested, this);
        ArgumentNullException.ThrowIfNull(resource);
        var backend = Backend ?? throw new NotSupportedException("Register a video backend before opening a video.");
        var lease = resource.Load();
        try
        {
            var player = new VideoPlayer(this, lease, backend.Open(lease.Value, graphics, audio));
            players.Add(player);
            return player;
        }
        catch { lease.Dispose(); throw; }
    }

    internal void VerifyAccess() => loop.VerifyAccess();
    internal void Remove(VideoPlayer player) => players.Remove(player);
    internal void Advance(TimeSpan elapsed)
    {
        if (!Active) return;
        for (int i = 0; i < players.Count; i++) players[i].Advance(elapsed);
    }

    internal void SetActive(bool active)
    {
        Active = active;
        foreach (var player in players) player.SyncPlaying();
    }

    internal void Shutdown()
    {
        var cleanup = new DisposalBatch();
        while (players.Count != 0) cleanup.Dispose(players[^1]);
        cleanup.ThrowIfFailed("Video cleanup failed.");
    }
}

public sealed class VideoPlayer : IVideoPlayer
{
    private readonly VideoService owner;
    private readonly ResourceLease<VideoClip> lease;
    private readonly IVideoPlayback playback;
    internal VideoPlayer(VideoService owner, ResourceLease<VideoClip> lease, IVideoPlayback playback)
    {
        this.owner = owner;
        this.lease = lease;
        this.playback = playback ?? throw new InvalidOperationException("Missing video playback.");
    }

    public Image Frame => playback.Frame;
    public int Width => playback.Width;
    public int Height => playback.Height;
    public TimeSpan Duration => playback.Duration;
    public TimeSpan Position => playback.Position;
    public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Ready;
    public Exception Error { get; private set; }
    public bool IsLooping { get; set; }
    string IVideoPlayer.Error => Error?.Message;
    void IVideoPlayer.Update() { } // VideoService already advances this player before drawing.
    void IVideoPlayer.SetDisplayArea(VideoDisplayArea area)
    {
        if (State != VideoPlaybackState.Disposed) playback.SetDisplayArea(area);
    }
    public double Volume
    {
        get => playback.Volume;
        set
        {
            CheckUsable();
            if (!double.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value));
            playback.Volume = (float)value;
        }
    }

    public void Stop()
    {
        Pause();
        Seek(TimeSpan.Zero);
    }

    public void Play()
    {
        CheckUsable();
        if (State == VideoPlaybackState.Ended) Seek(TimeSpan.Zero);
        State = VideoPlaybackState.Playing;
        SyncPlaying();
    }

    public void Pause()
    {
        CheckUsable();
        if (State is not (VideoPlaybackState.Playing or VideoPlaybackState.Ready)) return;
        State = VideoPlaybackState.Paused;
        SyncPlaying();
    }

    public void Seek(TimeSpan position)
    {
        CheckUsable();
        if (position < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(position));
        try { playback.Seek(position); }
        catch (Exception error) { Fail(error); throw; }
        if (State == VideoPlaybackState.Ended) State = VideoPlaybackState.Paused;
    }

    private void CheckUsable()
    {
        owner.VerifyAccess();
        ObjectDisposedException.ThrowIf(State == VideoPlaybackState.Disposed, this);
        if (Error != null) throw new InvalidOperationException("Video playback failed.", Error);
    }

    internal void SyncPlaying()
    {
        if (State == VideoPlaybackState.Failed) return;
        try { playback.SetPlaying(State == VideoPlaybackState.Playing && owner.Active); }
        catch (Exception error) { Fail(error); }
    }

    internal void Advance(TimeSpan elapsed)
    {
        if (State is VideoPlaybackState.Ended or VideoPlaybackState.Failed) return;
        try
        {
            if (playback.Advance(State == VideoPlaybackState.Playing ? elapsed : TimeSpan.Zero) && State == VideoPlaybackState.Playing)
            {
                if (IsLooping) playback.Seek(TimeSpan.Zero);
                else
                {
                    State = VideoPlaybackState.Ended;
                    SyncPlaying();
                }
            }
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private void Fail(Exception error)
    {
        Error = error;
        State = VideoPlaybackState.Failed;
        try { playback.SetPlaying(false); }
        catch (Exception stopError) { Error = new AggregateException(error, stopError); }
    }

    public void Dispose()
    {
        owner.VerifyAccess();
        if (State == VideoPlaybackState.Disposed) return;
        State = VideoPlaybackState.Disposed;
        owner.Remove(this);
        try { playback.Dispose(); }
        finally { lease.Dispose(); }
    }
}
