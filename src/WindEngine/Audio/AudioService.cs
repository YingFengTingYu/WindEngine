#nullable enable annotations
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using WindEngine.Audio.Playback;

namespace WindEngine.Audio;

internal interface IAudioDiagnosticsProvider
{
    IEnumerable<string> DescribeAudio();
}

/// <summary>Owns clips and tracks. The host owns the output device and its callbacks.</summary>
public sealed class AudioService : IDisposable
{
    public const int DefaultVoiceLimit = 32;
    private readonly SoundMixer sounds;
    private readonly MusicDecoderRegistry decoders;
    private readonly HashSet<MusicTrack> tracks = [];
    private readonly HashSet<IDisposable> players = [];
    private event Action<TimeSpan> controlUpdate;

    internal void AttachPlayer(IDisposable player, Action<TimeSpan> update)
    {
        CheckAlive();
        if (players.Add(player)) controlUpdate += update;
    }

    internal void DetachPlayer(IDisposable player, Action<TimeSpan> update)
    {
        if (players.Remove(player)) controlUpdate -= update;
    }

    internal void ReleasePlayers(DisposalBatch cleanup)
    {
        foreach (var player in players.ToArray()) cleanup.Dispose(player);
        players.Clear();
        controlUpdate = null;
    }
    private readonly Action updateFades;
    private readonly Func<double> readMusicVolume;
    private double musicVolume = 1;
    private int disposed;
    private volatile bool active = true;
    internal IAudioDevice Device { get; }
    internal bool Active => active;
    internal int OccupiedVoices => sounds.Occupied;
    private readonly int voiceCapacity;
    internal string[] DescribeAudio()
    {
        var lines = new List<string> { $"Core SFX {OccupiedVoices}/{voiceCapacity}    Tracks {tracks.Count}    Players {players.Count}" };
        foreach (var player in players)
            if (player is IAudioDiagnosticsProvider provider) lines.AddRange(provider.DescribeAudio());
        return lines.Take(12).ToArray();
    }

    public AudioService(IAudioDevice device, MusicDecoderRegistry? decoders = null, int voiceLimit = DefaultVoiceLimit)
    {
        BclCompat.ThrowIfNull(device);
        BclCompat.ThrowIfNegativeOrZero(voiceLimit);
        if (device.MixFormat.ChannelCount != 2)
            throw new ArgumentException("The mixer requires stereo output.", nameof(device));
        Device = device;
        voiceCapacity = voiceLimit;
        sounds = new(device, voiceLimit);
        this.decoders = decoders ?? MusicDecoderRegistry.CreateDefault();
        readMusicVolume = () => MusicVolume;
        updateFades = () =>
        {
            foreach (var track in tracks) track.Playback.UpdateFade();
        };
    }

    public double SoundVolume { get => sounds.Volume; set => sounds.Volume = value; }
    public double MusicVolume
    {
        get => Volatile.Read(ref musicVolume);
        set => Volatile.Write(ref musicVolume, double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0);
    }

    public SoundClip LoadSound(ReadOnlyMemory<byte> data)
    {
        CheckAlive();
        var buffer = OggPcmDecoder.IsOgg(data.Span) ? OggPcmDecoder.DecodeNative(data) : WavPcmDecoder.DecodeNative(data);
        if (buffer == null || buffer.FrameCount == 0) throw new InvalidDataException("Invalid or empty sound.");
        return sounds.Load(buffer);
    }

    /// <summary>The encoded data must remain valid for the lifetime of the track.</summary>
    public MusicTrack LoadMusic(ReadOnlyMemory<byte> data, string extension)
    {
        CheckAlive();
        var decoder = decoders.Get(extension);
        MusicPlayback playback;
        try
        {
            playback = decoder.Create(data, readMusicVolume, Device.MixFormat.SampleRate)
                ?? throw new InvalidDataException("The music decoder returned no playback.");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not InvalidDataException)
        {
            throw new InvalidDataException($"Could not decode {extension} music.", error);
        }
        return RegisterMusic(playback);
    }

    internal MusicTrack CreateLayer(IMusicLayerSource source)
    {
        CheckAlive();
        var playback = source.CreateLayer(readMusicVolume, Device.MixFormat.SampleRate)
            ?? throw new InvalidOperationException("The layer source returned no playback.");
        return RegisterMusic(playback);
    }

    internal MusicTrack RegisterMusic(MusicPlayback playback)
    {
        var track = new MusicTrack(this, playback);
        try
        {
            Device.WithAudioLock(AudioBus.Music, () =>
            {
                CheckAlive();
                tracks.Add(track);
                try { Device.RegisterSource(track, AudioBus.Music); }
                catch (Exception error)
                {
                    tracks.Remove(track);
                    track.Detach();
                    throw DisposalBatch.Preserve(error, () => Device.UnregisterSource(track, AudioBus.Music));
                }
            });
            return track;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, playback.Dispose);
        }
    }

    internal void Unload(MusicTrack track)
    {
        MusicPlayback playback = null;
        try
        {
            Device.WithAudioLock(AudioBus.Music, () =>
            {
                if (!tracks.Remove(track)) return;
                playback = track.Detach();
                Device.UnregisterSource(track, AudioBus.Music);
            });
        }
        finally { playback?.Dispose(); }
    }

    /// <summary>Called once by Application.Tick, even when several simulation steps ran.
    /// Standalone hosts call this once per control update.</summary>
    public void Update() => Update(TimeSpan.Zero);

    /// <summary>Advances event timelines and sends changes once per control update.</summary>
    public void Update(TimeSpan elapsed)
    {
        CheckAlive();
        BclCompat.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (Active) controlUpdate?.Invoke(elapsed);
        sounds.ReclaimFinished();
        if (Active) Device.TryWithAudioLock(AudioBus.Music, updateFades);
        CommitChanges();
    }

    /// <summary>Prime pending transport changes outside the normal tick, without advancing fades.</summary>
    public void CommitChanges()
    {
        CheckAlive();
        Device.PumpAudio();
    }

    internal void SetActive(bool active)
    {
        sounds.SetActive(active);
        Device.WithAudioLock(AudioBus.Music, () =>
        {
            if (Active == active) return;
            this.active = active;
            // A one-shot may already report stopped while its tail is still queued.
            if (!active && (tracks.Count != 0 || players.Count != 0)) Device.DiscardBufferedAudio(AudioBus.Music);
        });
    }

    private void CheckAlive() => BclCompat.ThrowIfDisposed(Volatile.Read(ref disposed) != 0, this);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        DisposalBatch cleanup = new();
        ReleasePlayers(cleanup);
        MusicTrack[] remaining = [];
        cleanup.Run(() => Device.WithAudioLock(AudioBus.Music, () => remaining = [.. tracks]));
        foreach (var track in remaining) cleanup.Dispose(track);
        cleanup.Dispose(sounds);
        cleanup.ThrowIfFailed("Audio cleanup failed.");
    }
}
