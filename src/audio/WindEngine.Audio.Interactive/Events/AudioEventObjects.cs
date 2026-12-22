using WindEngine;

namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    public const ulong BasicGameObjectId = 0;

    private readonly AudioObjectPlayback basicObject = new();
    private readonly Dictionary<ulong, AudioObjectPlayback> registeredObjects = [];
    // A callback can unregister its emitter or register another one during an update.
    private AudioObject[] followers = [];
    internal void Follow(AudioObject handle) => followers = [.. followers, handle];
    internal void Unfollow(AudioObject handle) => followers = followers.Where(other => other != handle).ToArray();

    public bool RegisterGameObject(ulong gameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (gameObjectId == ulong.MaxValue) throw new ArgumentOutOfRangeException(nameof(gameObjectId));
        if (gameObjectId == BasicGameObjectId || registeredObjects.ContainsKey(gameObjectId)) return false;
        var scope = CreateScope();
        registeredObjects.Add(gameObjectId, scope);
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
        scope.EventVolumes = basicObject.EventVolumes with
        {
            VoiceOffsets = null, MuteGains = null, LowPassOffsets = null, PitchOffsets = null
        };
        foreach (var binding in catalog.ParameterSwitches)
            scope.Switches[binding.Group] = binding.SwitchAt((float)ParameterValue(binding.Parameter));
        return scope;
    }

    private void EnsureOutputs(AudioObjectPlayback scope, bool effects, bool score)
    {
        if (!scope.Active) return;
        bool paused = scope != musicOverride?.Scope && (gameMusicPaused || musicOverride != null);
        if (score && scope.Music == null && createMusic != null)
        {
            scope.Music = createMusic();
            scope.Music.Volume = appliedMusic;
            scope.Music.EventVolumes = catalog.HasMusicCurves
                ? scope.EventVolumes with { Parameters = CurrentParameters(scope) } : scope.EventVolumes;
            if (paused) scope.Music.SetPaused(true);
        }
        if (effects && scope.Graph == null && createSoundGraph != null)
        {
            scope.Graph = createSoundGraph();
            scope.Graph.SetMixLevels(appliedSound, appliedMusic);
            scope.Graph.SetParameters(CurrentParameters(scope));
            scope.Graph.SetSpatial(scope.Spatial);
            scope.Graph.EventVolumes = scope.EventVolumes;
            if (paused) scope.Graph.SetMusicPaused(true);
        }
    }

    private void ReleaseObject(AudioObjectPlayback scope)
    {
        scope.Handle?.Detach();
        scope.Handle = null;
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
    internal Playback.SpatialMix Spatial = new(1, 0, 1);
    internal float Gain => Spatial.Gain;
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
