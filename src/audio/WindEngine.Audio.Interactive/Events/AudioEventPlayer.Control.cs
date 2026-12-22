using System.Collections.Concurrent;
using WindEngine.Audio.Playback;

namespace WindEngine.Audio.Interactive;

public readonly record struct AudioEventId(uint Value);
public readonly record struct AudioParameterId(uint Value);

public sealed partial class AudioEventPlayer
{
    private static readonly AudioEventPolicy defaultPolicy = new();
    private readonly List<PlayingEvent> events = [];
    private readonly Dictionary<(uint Event, ulong Object), TimeSpan> lastPosted = [];
    private readonly List<(ScheduledAudioAction Post, TimeSpan Remaining)> parked = [];
    private readonly ConcurrentQueue<AudioNotification> notifications = new();
    private long nextId, rejected, stolen;
    private ulong nextObject;
    private int limit = 64;

    /// <summary>Maximum simultaneously posted events per player, including delayed events.</summary>
    public int EventLimit
    {
        get => limit;
        set => limit = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Dispatched on the application thread during Update, never from the PCM callback.</summary>
    public event Action<AudioNotification>? Notification;

    public AudioObject CreateObject(ulong? objectId = null)
    {
        if (objectId == null)
            do { nextObject++; } while (registeredObjects.ContainsKey(nextObject));
        ulong id = objectId ?? nextObject;
        if (!RegisterGameObject(id)) throw new ArgumentException($"Object {id} already registered.", nameof(objectId));
        return GetObject(id).Handle = new(this, id);
    }

    internal bool IsRegistered(ulong id, AudioObject handle) =>
        registeredObjects.TryGetValue(id, out var scope) && scope.Handle == handle;

    internal void SetSpatial(ulong id, SpatialMix mix)
    {
        var target = GetObject(id);
        if (target.Spatial == mix) return;
        target.Spatial = mix;
        target.Graph?.SetSpatial(mix);
    }

    public void SetState(string group, string value) => SetState(EventId(group), EventId(value));
    public void SetSwitch(string group, string value, ulong gameObjectId = BasicGameObjectId) =>
        SetSwitch(EventId(group), EventId(value), gameObjectId);

    public bool SetParameter(string name, float value, TimeSpan transition = default) =>
        SetParameter(new AudioParameterId(EventId(name)), value, transition);
    public bool SetParameter(AudioParameterId parameter, float value, TimeSpan transition = default) =>
        ChangeParameter(parameter.Value, value, transition, null, false);
    public bool ResetParameter(string name, TimeSpan transition = default) =>
        ResetParameter(new AudioParameterId(EventId(name)), transition);
    public bool ResetParameter(AudioParameterId parameter, TimeSpan transition = default) =>
        ChangeParameter(parameter.Value, 0, transition, null, true);

    internal bool ChangeParameter(uint id, float value, TimeSpan duration, ulong? target, bool reset)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        if (duration < TimeSpan.Zero || duration.TotalMilliseconds > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (!knownParameters.Contains(id)) return false;
        return ExecuteParameterAction(new()
        {
            Kind = reset ? "resetParameter" : "setParameter", ParameterValue = value, Target = id,
            Scope = target.HasValue ? "gameObject" : "global", TransitionMs = (uint)duration.TotalMilliseconds
        }, GetObject(target ?? BasicGameObjectId));
    }

    public AudioPlayback? Post(string name, ulong gameObjectId = BasicGameObjectId) => Post(ResolveEvent(name), gameObjectId);
    public AudioPlayback? Post(AudioEventId id, ulong gameObjectId = BasicGameObjectId) => Post(id.Value, gameObjectId);

    public AudioPlayback? Post(uint eventId, ulong gameObjectId = BasicGameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (draining || !catalog.Events.ContainsKey(eventId)) return null;
        var scope = GetObject(gameObjectId);
        ReleaseFinished();
        CollectEvents();
        var policy = catalog.Policies.GetValueOrDefault(eventId, defaultPolicy);
        var key = (eventId, gameObjectId);
        if (policy.CooldownMs > 0 && lastPosted.TryGetValue(key, out var last) &&
            (clock - last).TotalMilliseconds < policy.CooldownMs) return Reject();

        int total = 0, local = 0;
        foreach (var other in events)
        {
            if (other.EventId != eventId) continue;
            total++;
            if (other.Scope != scope) continue;
            local++;
            if (policy.Overflow == "shared" && !other.Stopping)
            {
                other.References++;
                return new(this, other);
            }
        }
        bool perObject = policy.MaxPerObject > 0 && local >= policy.MaxPerObject;
        bool perEvent = policy.MaxInstances > 0 && total >= policy.MaxInstances;
        PlayingEvent? victim = null;
        if (perObject || perEvent || events.Count >= limit)
        {
            var mode = perObject || perEvent ? policy.Overflow : "lowestPriority";
            if (mode is "reject" or "shared") return Reject();
            foreach (var candidate in events)
            {
                if ((perEvent || perObject) && candidate.EventId != eventId || perObject && candidate.Scope != scope) continue;
                if (mode == "lowestPriority" && candidate.Policy.Priority > policy.Priority) continue;
                if (victim == null || mode == "lowestPriority" && candidate.Policy.Priority < victim.Policy.Priority ||
                    mode == "quietest" && candidate.Volume * candidate.Scope.Gain < victim.Volume * victim.Scope.Gain)
                    victim = candidate;
            }
            if (victim == null) return Reject();
        }

        var instance = new PlayingEvent(++nextId, eventId, gameObjectId, scope, policy, this, CostOf(eventId));
        if (!Reserve(instance, victim)) return Reject();
        if (Notification != null) instance.Publish = notifications.Enqueue;
        events.Add(instance);
        try
        {
            if (!PostEvent(eventId, policy.Music, scope, playback: instance))
            {
                Stop(instance, 0);
                return Reject();
            }
            if (policy.CooldownMs > 0) lastPosted[key] = clock;
            if (policy.DuckBus != 0) ApplyVolumeActions();
            return new(this, instance);
        }
        catch (Exception error)
        {
            instance.Notify(AudioNotificationKind.PreparationFailed);
            throw DisposalBatch.Preserve(error, () => Stop(instance, 0));
        }

        AudioPlayback? Reject() { rejected++; return null; }
    }

    internal void Pause(PlayingEvent instance, bool pause)
    {
        if (instance.Finished || instance.Paused == pause || instance.Stopping) return;
        instance.Paused = pause;
        if (pause)
        {
            for (int i = scheduled.Count - 1; i >= 0; --i)
            {
                var post = scheduled.Values[i];
                if (post.Action.Playback != instance) continue;
                parked.Add((post, scheduled.Keys[i].Time - clock));
                scheduled.RemoveAt(i);
            }
        }
        else
        {
            for (int i = parked.Count - 1; i >= 0; i--)
            {
                var item = parked[i];
                if (item.Post.Action.Playback != instance) continue;
                scheduled.Add((clock + item.Remaining, item.Post.Order), item.Post);
                parked.RemoveAt(i);
            }
        }
        ApplyPlaybackControl(new() { Kind = pause ? "pauseAll" : "resumeAll", Only = instance }, instance.Scope, false);
        if (instance.Policy.DuckBus != 0) ApplyVolumeActions();
    }

    internal void Stop(PlayingEvent instance, uint fade, bool evicted = false)
    {
        if (instance.Finished) return;
        instance.Stopping = true;
        for (int i = scheduled.Count - 1; i >= 0; i--)
            if (scheduled.Values[i].Action.Playback == instance) scheduled.RemoveAt(i);
        parked.RemoveAll(item => item.Post.Action.Playback == instance);
        pausedResumes.RemoveAll(item => item.Post.Action.Playback == instance);
        ApplyPlaybackControl(new() { Kind = "stopAll", Only = instance, TransitionMs = fade }, instance.Scope, true);
        if (fade == 0) Finish(instance, evicted ? AudioNotificationKind.Stolen : AudioNotificationKind.Stopped);
    }

    private void Finish(PlayingEvent instance, AudioNotificationKind reason)
    {
        instance.Finished = true;
        voicePool?.Remove(instance);
        events.Remove(instance);
        instance.Notify(reason);
        instance.Publish = null;
        if (instance.Policy.DuckBus != 0) ApplyVolumeActions();
    }

    internal void CollectEvents()
    {
        if (events.Count == 0) return;
        foreach (var item in events)
        {
            item.Observed = false;
            item.Scope.NeedsObservation = true;
        }
        foreach (var item in scheduled.Values) item.Action.Playback?.Observe();
        foreach (var item in parked) item.Post.Action.Playback?.Observe();
        foreach (var item in pausedResumes) item.Post.Action.Playback?.Observe();
        foreach (var item in sounds) item.Playback?.Observe();
        foreach (var item in events)
        {
            var scope = item.Scope;
            if (!scope.NeedsObservation) continue;
            scope.NeedsObservation = false;
            scope.Graph?.Observe();
            scope.Music?.Observe();
        }
        for (int i = events.Count - 1; i >= 0; i--)
        {
            var item = events[i];
            if (!item.Observed) Finish(item, item.Stopping ? AudioNotificationKind.Stopped : AudioNotificationKind.Completed);
        }
    }

    public AudioStatistics Statistics
    {
        get
        {
            int graphs = 0, programs = 0;
            foreach (var scope in AllObjects())
            {
                graphs += scope.Graph?.RunCount ?? 0;
                programs += scope.Music?.ProgramCount ?? 0;
            }
            return new(registeredObjects.Count, events.Count, scheduled.Count + parked.Count + pausedResumes.Count,
                graphs, programs, rejected, stolen);
        }
    }
}
