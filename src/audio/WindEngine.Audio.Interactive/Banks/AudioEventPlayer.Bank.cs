using WindEngine.Audio.Playback;
using WindEngine.Resources;

namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    private AudioService? service;
    private ResourceLease<AudioBank>? bankLease;
    private MusicTrack? track;
    private bool looping, trackPausedByPlayer;
    private TimeSpan fadeStart, fadeEnd;
    private double trackGain = 1, fadeStartGain;
    private static readonly uint MusicBus = EventId("Music");
    private string? trackName;
    private float appliedMusic = 1, appliedSound = 1;

    internal static AudioEventPlayer Attach(AudioService service, ResourceLease<AudioBank> lease, int? seed)
    {
        AudioEventPlayer? player = null;
        try
        {
            var bank = lease.Value;
            bank.Resources.CheckThread();
            player = new AudioEventPlayer(bank.Resources, null, bank.Catalog, seed) { service = service, bankLease = lease };
            player.ConnectBank(seed);
            service.AttachPlayer(player, player.TickAttached);
            return player;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, () => { if (player != null) player.Dispose(); else lease.Dispose(); });
        }
    }

    private void TickAttached(TimeSpan elapsed)
    {
        if (!disposed) Update(elapsed);
    }

    private void ConnectBank(int? seed)
    {
        var device = new BankOutput(service!);
        static Stream Missing(string id) => throw new InvalidDataException($"Unbound bank media '{id}'.");
        createSoundGraph = () => new SoundGraphPlayback(catalog, device, Missing, "", seed, soundGraph);
        basicObject.Graph = soundGraph = createSoundGraph();
        soundGraph.SetParameters(CurrentParameters());
        if (catalog.Nodes.Values.Any(node => node.Kind is "musicSegment" or "musicPlaylist" or "musicSwitch"))
        {
            createMusic = () => new MusicPlayback(catalog, device, Missing, "", seed, musicEntries);
            basicObject.Music = music = createMusic();
        }
        ApplyOutputLevels();
    }

    private void ApplyOutputLevels()
    {
        float masterSound = soundVolume * (float)(service?.SoundVolume ?? 1);
        float masterMusic = musicVolume * (float)(service?.MusicVolume ?? 1);
        if (masterSound == appliedSound && masterMusic == appliedMusic) return;
        appliedSound = masterSound;
        appliedMusic = masterMusic;
        foreach (var scope in AllObjects())
        {
            scope.Graph?.SetMixLevels(appliedSound, appliedMusic);
            if (scope.Music is { } score) score.Volume = appliedMusic;
        }
    }

    public bool ContainsEvent(string name) => catalog.Events.ContainsKey(ResolveEvent(name));

    public bool Trigger(string name, ulong gameObjectId = BasicGameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        return GetObject(gameObjectId).Music?.Trigger(EventId(name)) ?? false;
    }

    public void StopObjectMusic(ulong gameObjectId) => GetObject(gameObjectId).Music?.Stop(null);

    public MusicTrack? CurrentTrack => track;

    /// <summary>Play a named wind.music resource. Repeating the same request preserves its position.</summary>
    public bool PlayMusic(string name, bool loop = true)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (bankLease == null || !bankLease.Value.Tracks.TryGetValue(name, out var source)) return false;
        if (fadeEnd == default && string.Equals(trackName, name, StringComparison.OrdinalIgnoreCase) && looping == loop &&
            track is not null && (track.IsPlaying || track.IsPaused)) return true;
        var next = source.CreateResourcePlayback();
        try
        {
            StopMusic();
            next.SetVolumeLimit(TrackLevel());
            next.Play(loop);
            next.SetVolumeLimit(1);
            trackPausedByPlayer = gameMusicPaused || musicOverride != null;
            if (trackPausedByPlayer) next.Pause();
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, next.Dispose);
        }
        track = next;
        trackName = name;
        looping = loop;
        return true;
    }

    // The decoder already applies AudioService.MusicVolume.
    private double TrackLevel()
    {
        double db = catalog.BusVolumesDb.GetValueOrDefault(MusicBus)
            + (basicObject.EventVolumes?.BusOffsets?.GetValueOrDefault(MusicBus) ?? 0);
        double mute = basicObject.EventVolumes?.BusMuteGains?.GetValueOrDefault(MusicBus, 1) ?? 1;
        return musicVolume * trackGain * mute * Math.Pow(10, db / 20);
    }

    public void StopMusic(TimeSpan fade)
    {
        if (fade < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(fade));
        if (fade == TimeSpan.Zero) { StopMusic(); return; }
        if (track == null) return;
        fadeStartGain = trackGain;
        fadeStart = clock;
        fadeEnd = clock + fade;
    }

    private void AdvanceTrack()
    {
        if (fadeEnd == default) return;
        if (clock >= fadeEnd) { StopMusic(); return; }
        trackGain = fadeStartGain * (fadeEnd - clock).Ticks / (fadeEnd - fadeStart).Ticks;
        track?.SetVolume(TrackLevel());
    }

    public void StopMusic()
    {
        var previous = track;
        track = null;
        trackName = null;
        trackPausedByPlayer = false;
        trackGain = 1;
        fadeEnd = default;
        previous?.Dispose();
    }
}
