#nullable enable annotations
using WindEngine.Graphics.Imaging;
using WindEngine.Resources;

namespace WindEngine.Video;

public sealed class VideoPlayer : IDisposable
{
    private readonly VideoService owner;
    private readonly ResourceLease<VideoClip> lease;
    private IVideoPlayback playback;
    private bool isLooping;
    internal VideoPlayer(VideoService owner, ResourceLease<VideoClip> lease, IVideoPlayback playback)
    {
        this.owner = owner;
        this.lease = lease;
        this.playback = playback;
    }

    /// <summary>Borrowed from the backend. The player owns its lifetime.</summary>
    public Image? Frame => playback?.Frame;
    public int Width => playback?.Width ?? 0;
    public int Height => playback?.Height ?? 0;
    public TimeSpan Duration => playback?.Duration ?? TimeSpan.Zero;
    public TimeSpan Position => playback?.Position ?? TimeSpan.Zero;
    public VideoPlaybackState State { get; private set; } = VideoPlaybackState.Ready;
    public Exception? Error { get; private set; }
    public bool IsLooping
    {
        get => isLooping;
        set { CheckUsable(); isLooping = value; }
    }

    public void SetDisplayArea(VideoDisplayArea area)
    {
        owner.VerifyAccess();
        try { playback?.SetDisplayArea(area); }
        catch (Exception error) { Fail(error); }
    }

    public double Volume
    {
        get => playback?.Volume ?? 0;
        set
        {
            CheckUsable();
            if (!double.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value));
            try { playback.Volume = (float)value; }
            catch (Exception error) { Fail(error); throw; }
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
        if (State == VideoPlaybackState.Playing) return;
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
        BclCompat.ThrowIfDisposed(State == VideoPlaybackState.Disposed, this);
        if (Error != null) throw new InvalidOperationException("Video playback failed.", Error);
    }

    internal void SyncPlaying()
    {
        if (playback == null) return;
        try { playback.SetPlaying(State == VideoPlaybackState.Playing && owner.Active); }
        catch (Exception error) { Fail(error); }
    }

    internal void Advance(TimeSpan elapsed)
    {
        if (playback == null || State == VideoPlaybackState.Ended) return;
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
        if (playback == null) return;
        State = VideoPlaybackState.Failed;
        Error = DisposalBatch.Preserve(error, Release);
    }

    private void Release()
    {
        var current = playback;
        if (current == null) return;
        playback = null;
        owner.Remove(this);
        try { current.Dispose(); }
        catch (Exception error) { throw DisposalBatch.Preserve(error, lease.Dispose); }
        lease.Dispose();
    }

    public void Dispose()
    {
        owner.VerifyAccess();
        State = VideoPlaybackState.Disposed;
        Release();
    }
}
