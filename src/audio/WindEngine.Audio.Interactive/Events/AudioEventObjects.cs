using WindEngine;

namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    public const ulong BasicGameObjectId = 0;

    private readonly AudioObjectPlayback basicObject = new();
    private readonly Dictionary<ulong, AudioObjectPlayback> registeredObjects = [];

    public bool RegisterGameObject(ulong gameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (gameObjectId == ulong.MaxValue) throw new ArgumentOutOfRangeException(nameof(gameObjectId));
        if (gameObjectId == BasicGameObjectId || registeredObjects.ContainsKey(gameObjectId)) return false;
        var scope = CreateScope();
        registeredObjects.Add(gameObjectId, scope);
        ApplyVolumeActions();
        PauseGameObjects();
        return true;
    }

    public bool UnregisterGameObject(ulong gameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!registeredObjects.Remove(gameObjectId, out var scope)) return false;
        foreach (var item in events.Where(e => e.Scope == scope).ToArray()) Stop(item, 0);
        foreach (var key in lastPosted.Keys.Where(k => k.Object == gameObjectId).ToArray()) lastPosted.Remove(key);
        ReleaseObject(scope);
        return true;
    }

    private AudioObjectPlayback GetObject(ulong gameObjectId) => gameObjectId == BasicGameObjectId
        ? basicObject
        : registeredObjects.TryGetValue(gameObjectId, out var scope) ? scope
            : throw new ArgumentException($"Audio game object {gameObjectId} is not registered.", nameof(gameObjectId));

    private IEnumerable<AudioObjectPlayback> GameObjects()
    {
        yield return basicObject;
        foreach (var scope in registeredObjects.Values) yield return scope;
    }

    private IEnumerable<AudioObjectPlayback> AllObjects()
    {
        foreach (var scope in GameObjects()) yield return scope;
        if (musicOverride is { } overlay) yield return overlay.Scope;
    }

    private AudioObjectPlayback CreateScope()
    {
        var scope = new AudioObjectPlayback();
        try
        {
            scope.Music = createMusic?.Invoke();
            if (scope.Music is { } music) music.Volume = appliedMusic;
            scope.Graph = createSoundGraph?.Invoke();
            if (scope.Graph is { } graph)
            {
                graph.SetMixLevels(appliedSound, appliedMusic);
                graph.SetParameters(CurrentParameters(scope));
            }
            foreach (var binding in catalog.ParameterSwitches)
                scope.Switches[binding.Group] = binding.SwitchAt((float)ParameterValue(binding.Parameter));
            return scope;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, () => ReleaseObject(scope));
        }
    }

    private void ReleaseObject(AudioObjectPlayback scope)
    {
        scope.Active = false;
        for (int i = scheduled.Count - 1; i >= 0; --i)
            if (scheduled.Values[i].Scope == scope && !scheduled.Values[i].Action.IsGlobal) scheduled.RemoveAt(i);
        pausedResumes.RemoveAll(item => ReferenceEquals(item.Post.Scope, scope) && !item.Post.Action.IsGlobal);
        var cleanup = new DisposalBatch();
        cleanup.Run(() => StopSounds(scope));
        cleanup.Dispose(scope.Music);
        cleanup.Dispose(scope.Graph);
        scope.Music = null;
        scope.Graph = null;
        cleanup.ThrowIfFailed("Audio game object could not release its voices.");
    }

    private void PauseGameObjects()
    {
        bool paused = gameMusicPaused || musicOverride is not null;
        if (track != null && paused && !track.Playback.IsPaused)
        {
            track.Pause();
            trackPausedByPlayer = true;
        }
        else if (!paused && trackPausedByPlayer)
        {
            track?.Resume();
            trackPausedByPlayer = false;
        }
        foreach (var scope in GameObjects())
        {
            scope.Music?.SetPaused(paused);
            scope.Graph?.SetMusicPaused(paused);
        }
    }
}

internal sealed class AudioObjectPlayback
{
    internal AudioObject? Handle;
    internal bool NeedsObservation;
    internal float Gain = 1;
    internal bool Active { get; set; } = true;
    internal MusicPlayback? Music { get; set; }
    internal SoundGraphPlayback? Graph { get; set; }
    internal Dictionary<uint, uint> Switches { get; } = [];
    internal Dictionary<uint, double> ParameterValues { get; } = [];
    internal Dictionary<uint, AudioParameterRamp> ParameterRamps { get; } = [];
    internal Dictionary<uint, AudioPlaybackRamp> VolumeActions { get; } = [];
    internal Dictionary<uint, AudioPlaybackRamp> PitchActions { get; } = [];
    internal Dictionary<uint, AudioPlaybackRamp> MuteActions { get; } = [];
    internal Dictionary<uint, AudioPlaybackRamp> LowPassActions { get; } = [];
    internal AudioVolumeSnapshot EventVolumes { get; set; } = AudioVolumeSnapshot.Empty;
}
