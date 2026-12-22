using WindEngine.Audio.Playback;

namespace WindEngine.Audio.Interactive;

public enum AudioNotificationKind { Started, Completed, Stopped, Stolen, Entry, Marker, Beat, Bar, Exit, TransitionCompleted, PreparationFailed }

/// <summary>Frame is a mixed sample-frame offset in this music program, not an output device timestamp.</summary>
public readonly record struct AudioNotification(long PlayingId, uint EventId, ulong ObjectId,
    AudioNotificationKind Kind, long Frame = 0, uint Marker = 0);

public readonly record struct AudioStatistics(int Objects, int ActiveEvents, int ScheduledActions,
    int SoundGraphs, int MusicPrograms, long Rejected, long Stolen);

internal sealed class PlayingEvent(long id, uint eventId, ulong objectId, AudioObjectPlayback scope, AudioEventPolicy policy,
    AudioEventPlayer owner, VoiceCost cost)
{
    internal readonly AudioEventPlayer Owner = owner;
    internal readonly VoiceCost Cost = cost;
    internal readonly long Id = id;
    internal readonly uint EventId = eventId;
    internal readonly ulong ObjectId = objectId;
    internal readonly AudioObjectPlayback Scope = scope;
    internal readonly AudioEventPolicy Policy = policy;
    internal int References = 1;
    internal bool Started, Stopping, Paused, Finished, Observed;
    internal volatile float Volume = 1;
    internal volatile Dictionary<uint, double>? Parameters;
    internal long Frames;
    internal int Rate;
    internal void Advance(long frame, int rate)
    {
        Rate = rate;
        if (frame > Interlocked.Read(ref Frames)) Interlocked.Exchange(ref Frames, frame);
    }
    internal Action<AudioNotification>? Publish;
    internal void Observe() => Observed = true;

    internal void Notify(AudioNotificationKind kind, long frame = 0, uint marker = 0) =>
        Publish?.Invoke(new(Id, EventId, ObjectId, kind, frame, marker));
}

/// <summary>Controls a single post, including delayed actions. Dispose releases this post's share of a shared loop.</summary>
public sealed class AudioPlayback : IDisposable
{
    private AudioEventPlayer? owner;
    private readonly PlayingEvent instance;

    internal AudioPlayback(AudioEventPlayer owner, PlayingEvent instance)
    {
        this.owner = owner;
        this.instance = instance;
    }

    public long Id => instance.Id;
    public bool IsActive => owner != null && !instance.Finished;
    public bool IsPaused => IsActive && instance.Paused;
    /// <summary>Furthest mixed frame of this post's roots, excluding a pending delay.</summary>
    public TimeSpan Position => instance.Rate == 0 ? default :
        TimeSpan.FromSeconds(Interlocked.Read(ref instance.Frames) / (double)instance.Rate);
    public bool SetParameter(string name, float value) =>
        SetParameter(new AudioParameterId(AudioEventPlayer.EventId(name)), value);
    public bool SetParameter(AudioParameterId parameter, float value) =>
        IsActive && owner!.SetInstanceParameter(instance, parameter.Value, value);
    public bool ResetParameter(string name) =>
        ResetParameter(new AudioParameterId(AudioEventPlayer.EventId(name)));
    public bool ResetParameter(AudioParameterId parameter) =>
        IsActive && owner!.SetInstanceParameter(instance, parameter.Value, null);
    public void Pause() => owner?.Pause(instance, true);
    public void Resume() => owner?.Pause(instance, false);
    public void SetVolume(float value)
    {
        if (!float.IsFinite(value) || value is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(value));
        if (IsActive) instance.Volume = value;
    }

    public void Stop(TimeSpan fade = default)
    {
        if (fade < TimeSpan.Zero || fade.TotalMilliseconds > uint.MaxValue) throw new ArgumentOutOfRangeException(nameof(fade));
        if (owner != null && !instance.Finished && --instance.References == 0)
            owner.Stop(instance, (uint)fade.TotalMilliseconds);
        owner = null;
    }

    public void Dispose() => Stop();
}

/// <summary>A registered emitter with isolated switches, parameters and pending actions.</summary>
public sealed class AudioObject : IDisposable
{
    private Func<AudioListener>? listener;
    private Func<AudioEmitter>? emitter;
    private Func<float, float>? attenuation;
    private AudioEventPlayer? owner;
    public ulong Id { get; }
    internal AudioObject(AudioEventPlayer owner, ulong id) { this.owner = owner; Id = id; }
    private AudioEventPlayer Player => owner != null && owner.IsRegistered(Id, this)
        ? owner : throw new ObjectDisposedException(nameof(AudioObject));
    public AudioPlayback? Post(string name) => Player.Post(name, Id);
    public AudioPlayback? Post(AudioEventId id) => Player.Post(id, Id);
    public void SetSwitch(string group, string value) => Player.SetSwitch(group, value, Id);
    public bool SetParameter(string name, float value, TimeSpan transition = default) =>
        SetParameter(new AudioParameterId(AudioEventPlayer.EventId(name)), value, transition);
    public bool SetParameter(AudioParameterId parameter, float value, TimeSpan transition = default) =>
        Player.ChangeParameter(parameter.Value, value, transition, Id, false);
    public bool ResetParameter(string name, TimeSpan transition = default) =>
        ResetParameter(new AudioParameterId(AudioEventPlayer.EventId(name)), transition);
    public bool ResetParameter(AudioParameterId parameter, TimeSpan transition = default) =>
        Player.ChangeParameter(parameter.Value, 0, transition, Id, true);
    public bool Trigger(string name) => Player.Trigger(name, Id);

    /// <summary>Uses inverse distance by default. Supply a maximum distance for a linear falloff.</summary>
    public void SetSpatial(in AudioListener listener, in AudioEmitter emitter, float? maxDistance = null)
    {
        var mix = SpatialMix.Calculate(listener, emitter);
        if (maxDistance is float max)
        {
            if (!float.IsFinite(max) || max <= emitter.ReferenceDistance) throw new ArgumentOutOfRangeException(nameof(maxDistance));
            float distance = (emitter.Position - listener.Position).Length();
            mix = mix with { Gain = Math.Clamp((max - distance) / (max - emitter.ReferenceDistance), 0, 1) };
        }
        Player.SetSpatial(Id, mix);
    }

    /// <summary>Refresh the emitter on each control update. Custom gain is evaluated at distance in metres.</summary>
    public void Follow(Func<AudioListener> listener, Func<AudioEmitter> emitter, Func<float, float>? attenuation = null)
    {
        BclCompat.ThrowIfNull(listener);
        BclCompat.ThrowIfNull(emitter);
        if (this.listener == null) Player.Follow(this);
        this.listener = listener;
        this.emitter = emitter;
        this.attenuation = attenuation;
        RefreshSpatial();
    }

    internal void RefreshSpatial()
    {
        if (listener is not { } readListener || emitter is not { } readEmitter) return;
        var hear = readListener();
        if (readListener != listener || readEmitter != emitter) return;
        var source = readEmitter();
        var mix = SpatialMix.Calculate(hear, source);
        if (attenuation != null)
        {
            float gain = attenuation((source.Position - hear.Position).Length());
            if (!float.IsFinite(gain)) throw new InvalidOperationException("Attenuation returned a non-finite gain.");
            mix = mix with { Gain = Math.Clamp(gain, 0, 1) };
        }
        if (readListener == listener && readEmitter == emitter && owner?.IsRegistered(Id, this) == true)
            owner.SetSpatial(Id, mix);
    }

    public void ClearSpatial()
    {
        StopFollowing();
        Player.SetSpatial(Id, new(1, 0, 1));
    }

    private void StopFollowing()
    {
        if (listener != null) owner?.Unfollow(this);
        listener = null;
        emitter = null;
        attenuation = null;
    }

    internal void Detach()
    {
        StopFollowing();
        owner = null;
    }

    public void Dispose()
    {
        if (owner != null && owner.IsRegistered(Id, this)) owner.UnregisterGameObject(Id);
        else Detach();
    }
}
