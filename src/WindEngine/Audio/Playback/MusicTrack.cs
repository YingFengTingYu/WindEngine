#nullable enable annotations
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;

namespace WindEngine.Audio.Playback;

public sealed class MusicTrack : IPcmSource, IDisposable
{
    private readonly AudioService owner;
    private MusicPlayback playback;

    internal MusicTrack(AudioService owner, MusicPlayback playback)
    {
        this.owner = owner;
        this.playback = playback;
    }

    internal MusicPlayback Playback => Volatile.Read(ref playback) ?? throw new ObjectDisposedException(nameof(MusicTrack));
    // Only a resource-backed track retains an input for decoders without shared layers.
    internal Func<MusicTrack> ReopenResource { private get; set; }
    internal MusicTrack CreateResourcePlayback() => CanCreateLayer ? CreateLayer()
        : ReopenResource?.Invoke() ?? throw new NotSupportedException("The track has no reusable resource source.");

    internal MusicPlayback Detach()
    {
        ReopenResource = null;
        return Interlocked.Exchange(ref playback, null);
    }
    public void Dispose()
    {
        if (Volatile.Read(ref playback) != null) owner.Unload(this);
    }

    // The decoder records user transport intent, even while output is suspended.
    // Devices serialize music callbacks and removal under the music lock.
    bool IPcmSource.IsActive => owner.Active && playback?.IsActive == true;
    void IPcmSource.MixInto(float[] destination, int frameCount)
    {
        if (owner.Active && playback is { IsActive: true } active) active.MixInto(destination, frameCount);
    }

    public bool CanCreateLayer => Playback is IMusicLayerSource;

    /// <summary>Creates another stopped track on this mixer without re-decoding the source.
    /// The caller owns the returned track and may dispose it independently of this track.</summary>
    public MusicTrack CreateLayer() => Playback is IMusicLayerSource source
        ? owner.CreateLayer(source)
        : throw new NotSupportedException("This decoder does not support shared playback layers.");

    public bool IsPlaying => Playback.IsActive && owner.Active;
    public bool IsPaused => Playback.IsPaused || (!owner.Active && Playback.IsPlaying);
    public TimeSpan Position => TimeSpan.FromSeconds(Read(static p => p.GetPositionSeconds()));
    public TimeSpan Duration => TimeSpan.FromSeconds(Read(static p => p.GetDurationSeconds()));
    public bool CanSeek => Read(static p => p.IsPlaying && p.GetDurationSeconds() > 0);

    private T Read<T>(Func<MusicPlayback, T> read)
    {
        T result = default;
        owner.Device.WithAudioLock(AudioBus.Music, () => result = read(Playback));
        return result;
    }

    private void Change(Action<MusicPlayback> change, bool transport = false)
    {
        owner.Device.WithAudioLock(AudioBus.Music, () =>
        {
            change(Playback);
            if (transport && owner.Active) owner.Device.DiscardBufferedAudio(AudioBus.Music);
        });
    }

    public void Play(bool loop = true) => Change(p => p.Play(loop), transport: true);
    public void Pause() => Change(static p => p.Pause(), transport: true);
    public void Resume() => Change(static p => p.Resume(), transport: true);
    public void Stop() => Change(static p => p.Stop(), transport: true);
    public void SetVolume(double volume) => Change(p => p.SetVolume(volume));
    public void SetVolumeLimit(double volume) => Change(p => p.SetMaxVolume(volume));

    /// <summary>Starts at the beginning and raises the volume per audio-service update.</summary>
    public void FadeIn(double volumePerUpdate, bool loop = true)
    {
        ValidateFade(volumePerUpdate);
        Change(p =>
        {
            p.Play(loop);
            p.SetVolume(0);
            p.Fade(volumePerUpdate, false);
        }, transport: true);
    }

    public void FadeOut(double volumePerUpdate, bool stopWhenSilent = true)
    {
        ValidateFade(volumePerUpdate);
        Change(p => p.Fade(-volumePerUpdate, stopWhenSilent));
    }

    private static void ValidateFade(double value)
    {
        if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Validate all handles and seek the active layers under one decoder lock.</summary>
    public bool TrySeek(TimeSpan position, MusicTrack? layer1 = null, MusicTrack? layer2 = null)
    {
        return Read(main =>
        {
            var first = Layer(layer1);
            var second = Layer(layer2);
            if (!main.IsPlaying || !main.SetPositionSeconds(position.TotalSeconds)) return false;
            double seconds = main.GetPositionSeconds();
            if (first != main) SeekLayer(first, seconds);
            if (second != main && second != first) SeekLayer(second, seconds);
            if (owner.Active) owner.Device.DiscardBufferedAudio(AudioBus.Music);
            return true;
        });
    }

    private MusicPlayback Layer(MusicTrack? layer)
    {
        if (layer == null) return null;
        if (layer.owner != owner) throw new ArgumentException("Synchronized layers must use the same mixer.", nameof(layer));
        return layer.Playback;
    }

    private static void SeekLayer(MusicPlayback layer, double seconds)
    {
        if (layer?.IsPlaying != true) return;
        double duration = layer.GetDurationSeconds();
        layer.SetPositionSeconds(layer.Loop && duration > 0 ? seconds % duration : seconds);
    }

    public (int Order, int Row)? TrackerPosition => Read(static p => (p as ITrackerPlayback)?.TrackerPosition);
    public int BeatsPerMinute => Read(static p => (p as ITrackerPlayback)?.GetMusicBpm() ?? 0);
    public int TicksPerRow => Read(static p => (p as ITrackerPlayback)?.GetMusicSpeed() ?? 0);
    public void SetTrackerTempo(int beatsPerMinute) => Change(p => (p as ITrackerPlayback)?.SetMusicBpm(beatsPerMinute));
    public void SetTrackerTicksPerRow(int ticks) => Change(p => (p as ITrackerPlayback)?.SetMusicSpeed(ticks));
    public void SetTrackerChannelVolume(int channel, float volume) => Change(p => (p as ITrackerPlayback)?.SetTrackVolume(channel, volume));
    public void SetTrackerGain(double gain) => Change(p => (p as ITrackerPlayback)?.SetAmplify(gain));
    public void JumpToPatternOrder(int order) => Change(p =>
    {
        if (p is not ITrackerPlayback tracker) return;
        tracker.SetOrderPosition(order);
        if (owner.Active) owner.Device.DiscardBufferedAudio(AudioBus.Music);
    });
    public void PlayFromPatternOrder(int order, double volume = 1, bool loop = true) => Change(p =>
    {
        if (p is not ITrackerPlayback tracker) throw new NotSupportedException("A tracker module is required.");
        tracker.PlayFromOrder(order, loop);
        p.SetVolume(volume);
    }, transport: true);
}
