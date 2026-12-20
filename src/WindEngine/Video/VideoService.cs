#nullable enable annotations
using WindEngine.App;
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;

namespace WindEngine.Video;

public sealed class VideoService
{
    private readonly AppLoop loop;
    private readonly IGraphicsDriver graphics;
    private readonly IAudioDevice? audio;
    private IVideoBackend? backend;
    // Custom backends may open or retire players during a callback. Publish changes
    // for the next pass without allocating a new snapshot on every frame.
    private VideoPlayer[] players = [];
    internal bool Active { get; private set; } = true;

    internal VideoService(AppLoop loop, IGraphicsDriver graphics, IAudioDevice? audio, IVideoBackend? backend)
    {
        this.loop = loop;
        this.graphics = graphics;
        this.audio = audio;
        Backend = backend;
    }

    /// <summary>The default for subsequently opened players.</summary>
    public IVideoBackend? Backend
    {
        get => backend;
        set { VerifyAccess(); backend = value; }
    }

    public VideoPlayer Open(ResourceRef<VideoClip> resource, IVideoBackend? backend = null)
    {
        VerifyAccess();
        BclCompat.ThrowIfDisposed(loop.IsStopping, this);
        BclCompat.ThrowIfNull(resource);
        backend ??= Backend;
        if (backend == null) throw new NotSupportedException("Register a video backend before opening a video.");
        var lease = resource.Load();
        IVideoPlayback playback = null;
        try
        {
            playback = backend.Open(lease.Value, graphics, audio) ?? throw new InvalidOperationException("Missing video playback.");
            BclCompat.ThrowIfDisposed(loop.IsStopping, this);
            var player = new VideoPlayer(this, lease, playback);
            players = [.. players, player];
            return player;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, () => DisposalBatch.DisposeAll(playback, lease));
        }
    }

    internal void VerifyAccess() => loop.VerifyAccess();
    internal void Remove(VideoPlayer player)
    {
        if (players.Length != 0) players = Array.FindAll(players, item => item != player);
    }

    internal void Advance(TimeSpan elapsed)
    {
        if (!Active) return;
        foreach (var player in players)
        {
            if (loop.IsStopping) break;
            player.Advance(elapsed);
        }
    }

    internal void SetActive(bool active)
    {
        Active = active;
        foreach (var player in players) player.SyncPlaying();
    }

    internal void Shutdown()
    {
        var remaining = players;
        players = [];
        var cleanup = new DisposalBatch();
        foreach (var player in remaining) cleanup.Dispose(player);
        cleanup.ThrowIfFailed("Video cleanup failed.");
    }
}
