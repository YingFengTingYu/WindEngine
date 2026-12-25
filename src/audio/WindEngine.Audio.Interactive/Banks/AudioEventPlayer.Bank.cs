using WindEngine.Audio.Playback;
using WindEngine.App;
using WindEngine.Resources;
using WindEngine.Resources.Loading;

namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    private AudioService? service;
    private ResourceLease<AudioBank>? bankLease;
    private MusicTrack? track;
    private BufferedMusic? stream;
    private IDisposable? trackLease;
    private CancellationTokenSource? lifetime;
    private bool draining;
    private long pastUnderruns;
    public long StreamUnderruns => pastUnderruns + (stream?.Underruns ?? 0) + AllObjects().Sum(o => o.Music?.Underruns ?? 0);
    internal bool ScoresBuffered => AllObjects().All(o => o.Music?.Buffered != false);

    public Task PrepareMediaAsync(string media, ResourceLoadPriority priority = ResourceLoadPriority.Normal,
        CancellationToken cancellation = default)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        var bank = bankLease?.Value ?? throw new InvalidOperationException("Preloading requires a resource bank.");
        bank.Resources.CheckThread();
        var loop = bank.Resources.OwnerLoop ?? AppLoop.Current;
        lifetime ??= new();
        if (loop == null) return Prepare();
        using var scope = loop.Enter();
        return Prepare().WaitAsync(loop.Lifetime);

        async Task Prepare()
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellation);
            linked.Token.ThrowIfCancellationRequested();
            await bank.PrepareAsync(media, service!.Device.MixFormat, priority, linked.Token);
        }
    }

    /// <summary>Reject new posts and release the bank once current events and tracks finish.
    /// Stop any looping handles or tracks explicitly to allow draining to complete.</summary>
    public void ReleaseWhenIdle()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (bankLease == null) throw new InvalidOperationException("Draining requires a resource bank.");
        draining = true;
        TryDrain();
    }

    private void TryDrain()
    {
        if (!draining || disposed || events.Count > 0 || scheduled.Count > 0 || parked.Count > 0 ||
            pausedResumes.Count > 0 || sounds.Count > 0 || track?.Playback.IsPlaying == true) return;
        foreach (var scope in AllObjects())
            if (scope.Graph?.RunCount > 0 || scope.Music?.ProgramCount > 0) return;
        Dispose();
    }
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
            _ = player.VoiceBudget;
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
    private sealed record TrackerChange(string Name, bool Loop, (int Order, int Row) Target, (int Order, int Row) Previous);
    private TrackerChange? trackerChange;

    /// <summary>Switch at the first control update observing or crossing the target tracker row.</summary>
    public bool QueueMusicAtRow(string name, int order, int row, bool loop = true)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (order < 0) throw new ArgumentOutOfRangeException(nameof(order));
        if (row < 0) throw new ArgumentOutOfRangeException(nameof(row));
        if (draining || bankLease == null || track?.TrackerPosition is not { } current) return false;
        var bank = bankLease.Value;
        if (!bank.Tracks.ContainsKey(name) && !bank.DeferredTracks.ContainsKey(name) && !bank.Streams.ContainsKey(name))
            return false;
        trackerChange = new(name, loop, (order, row), current);
        return true;
    }

    public void CancelQueuedMusic() => trackerChange = null;

    private void AdvanceTracker()
    {
        if (trackerChange is not { } change || track?.IsPlaying != true || track.TrackerPosition is not { } now) return;
        bool wrapped = now.CompareTo(change.Previous) < 0;
        bool crossed = change.Target.CompareTo(change.Previous) >= 0 && change.Target.CompareTo(now) <= 0;
        if (crossed || wrapped && (change.Target.CompareTo(change.Previous) >= 0 || change.Target.CompareTo(now) <= 0))
        {
            trackerChange = null;
            PlayMusic(change.Name, change.Loop);
        }
        else if (change.Previous != now) trackerChange = change with { Previous = now };
    }

    /// <summary>Play a named wind.music resource. Repeating the same request preserves its position.</summary>
    public bool PlayMusic(string name, bool loop = true)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (draining || bankLease == null) return false;
        var bank = bankLease.Value;
        if (fadeEnd == default && string.Equals(trackName, name, StringComparison.OrdinalIgnoreCase) && looping == loop &&
            track is not null && (track.IsPlaying || track.IsPaused)) return true;
        IDisposable? lease = null;
        MusicTrack? next = null;
        BufferedMusic? buffered = null;
        try
        {
            if (bank.Streams.TryGetValue(name, out var file))
            {
                var input = file.Load();
                lease = input;
                buffered = new BufferedMusic(input.Value, service!);
                next = service!.RegisterMusic(buffered);
            }
            else if (bank.DeferredTracks.TryGetValue(name, out var deferred))
            {
                var input = deferred.Load();
                lease = input;
                next = input.Value.CreateResourcePlayback();
            }
            else if (bank.Tracks.TryGetValue(name, out var source)) next = source.CreateResourcePlayback();
            else return false;
            StopMusic();
            next.SetVolumeLimit(TrackLevel());
            next.Play(loop);
            next.SetVolumeLimit(1);
            buffered?.Fill();
            trackPausedByPlayer = gameMusicPaused || musicOverride != null;
            if (trackPausedByPlayer) next.Pause();
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, () => { try { next?.Dispose(); } finally { lease?.Dispose(); } });
        }
        track = next;
        trackLease = lease;
        stream = buffered;
        trackName = name;
        looping = loop;
        return true;
    }

    // The decoder already applies AudioService.MusicVolume.
    private double TrackLevel()
    {
        if (solo != 0 && solo != MusicBus) return 0;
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
        AdvanceTracker();
        if (trackLease != null && track?.Playback.IsPlaying == false) { StopMusic(); return; }
        stream?.Fill();
        if (fadeEnd == default) return;
        if (clock >= fadeEnd) { StopMusic(); return; }
        trackGain = fadeStartGain * (fadeEnd - clock).Ticks / (fadeEnd - fadeStart).Ticks;
        track?.SetVolume(TrackLevel());
    }

    public void StopMusic()
    {
        trackerChange = null;
        var previous = track;
        var lease = trackLease;
        trackLease = null;
        pastUnderruns += stream?.Underruns ?? 0;
        stream = null;
        track = null;
        trackName = null;
        trackPausedByPlayer = false;
        trackGain = 1;
        fadeEnd = default;
        try { previous?.Dispose(); }
        finally { lease?.Dispose(); }
    }
}
