namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    private readonly Dictionary<uint, AudioPlaybackRamp> globalVolumeActions = [];
    private readonly Dictionary<uint, AudioPlaybackRamp> globalPitchActions = [];
    private readonly Dictionary<uint, AudioPlaybackRamp> globalLowPassActions = [];
    private readonly Dictionary<uint, AudioPlaybackRamp> globalMuteActions = [];
    private readonly Dictionary<uint, AudioPlaybackRamp> busVolumeActions = [];
    private readonly Dictionary<uint, AudioPlaybackRamp> busMuteActions = [];
    private readonly Dictionary<uint, AudioPlaybackRamp> busLowPassActions = [];
    private bool volumeTransitionActive;
    private readonly List<ActiveSnapshot> snapshots = [];
    private readonly Dictionary<uint, double> highPass = [];
    private readonly Dictionary<uint, (AudioPlaybackRamp Ramp, uint Release)> duckEnvelopes = [];
    private uint solo;

    /// <summary>Audition a bus and its descendants. Pass null to return to the complete mix.</summary>
    public void SoloBus(string? bus)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        solo = bus == null ? 0 : EventId(bus);
        ApplyVolumeActions();
    }

    public void SetBusHighPass(string bus, double percent)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!double.IsFinite(percent) || percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        if (percent == 0) highPass.Remove(EventId(bus));
        else highPass[EventId(bus)] = percent;
        ApplyVolumeActions();
    }

    private Dictionary<uint, double>? Ducks()
    {
        Dictionary<uint, AudioEventPolicy>? strongest = null;
        foreach (var e in events)
        {
            var p = e.Policy;
            if (p.DuckBus == 0 || e.Paused || e.Finished) continue;
            strongest ??= [];
            if (!strongest.TryGetValue(p.DuckBus, out var previous) || p.DuckDb < previous.DuckDb)
                strongest[p.DuckBus] = p;
        }
        if (strongest != null)
            foreach (var bus in strongest.Keys)
                if (!duckEnvelopes.ContainsKey(bus)) duckEnvelopes.Add(bus, default);
        if (duckEnvelopes.Count == 0) return null;
        Dictionary<uint, double> gains = [];
        foreach (var (bus, envelope) in duckEnvelopes.ToArray())
        {
            var p = strongest?.GetValueOrDefault(bus);
            double target = p?.DuckDb ?? 0;
            var ramp = envelope.Ramp;
            if (ramp.To != target)
            {
                uint duration = target < ramp.To ? p!.DuckAttackMs : envelope.Release;
                ramp = new(VolumeAt(ramp, clock.Ticks), target, clock.Ticks,
                    duration * TimeSpan.TicksPerMillisecond, 4);
            }
            if (ramp.IsComplete(clock.Ticks) && target == 0) { duckEnvelopes.Remove(bus); continue; }
            duckEnvelopes[bus] = (ramp, p?.DuckReleaseMs ?? envelope.Release);
            if (!ramp.IsComplete(clock.Ticks)) volumeTransitionActive = true;
            gains.Add(bus, VolumeAt(ramp, clock.Ticks));
        }
        return gains;
    }

    /// <summary>Apply additive bus gains in decibels until the returned scope is disposed.</summary>
    public IDisposable PushSnapshot(string name)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!catalog.Snapshots.TryGetValue(name, out var mix)) throw new KeyNotFoundException(name);
        var item = new ActiveSnapshot(this, mix);
        snapshots.Add(item);
        ApplyVolumeActions();
        return item;
    }

    private sealed class ActiveSnapshot(AudioEventPlayer owner, Dictionary<uint, double> levels) : IDisposable
    {
        internal readonly Dictionary<uint, double> Levels = levels;
        public void Dispose()
        {
            if (!owner.disposed && owner.snapshots.Remove(this)) owner.ApplyVolumeActions();
        }
    }

    public void SetBusVolume(string bus, double decibels, TimeSpan transition = default)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!double.IsFinite(decibels)) throw new ArgumentOutOfRangeException(nameof(decibels));
        if (transition < TimeSpan.Zero || transition.TotalMilliseconds > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(transition));
        SetEventProperty(new() { Target = EventId(bus), TargetIsBus = true, VolumeDb = decibels,
            Kind = "setVolume", TransitionMs = (uint)transition.TotalMilliseconds }, basicObject, EventProperty.Volume);
    }

    private enum EventProperty { Volume, Pitch, LowPass }

    private void SetEventProperty(AudioEventAction action, AudioObjectPlayback scope, EventProperty property)
    {
        bool reset = action.Kind.StartsWith("reset", StringComparison.Ordinal);
        uint target = action.Target;
        uint transition = action.TransitionRangeMs?.Sample(action.TransitionMs, propertyRandom) ?? action.TransitionMs;
        long duration = transition * TimeSpan.TicksPerMillisecond;
        var offsets = action.TargetIsBus ? BusPropertyRamps(property)
            : action.IsGlobal ? GlobalPropertyRamps(property) : ObjectPropertyRamps(scope, property);
        if (reset)
        {
            if (action.IsGlobal && !action.TargetIsBus)
            {
                // Reset clears per-object offsets for the affected node
                // before applying the event's transition to the global value.
                foreach (var obj in AllObjects())
                    ResetProperty(ObjectPropertyRamps(obj, property), target, 0, 4);
            }
            ResetProperty(offsets, target, duration, action.TransitionCurve);
        }
        else
        {
            var (value, range) = property switch
            {
                EventProperty.Volume => (action.VolumeDb, action.VolumeRangeDb),
                EventProperty.Pitch => (action.PitchCents, action.PitchRangeCents),
                _ => (action.LowPassPercent, action.LowPassRange)
            };
            double current = offsets.TryGetValue(target, out var previous) ? VolumeAt(previous, clock.Ticks) : 0;
            double destination = value + (range?.Sample(propertyRandom) ?? 0) +
                (action.Relative ? current : -AuthoredProperty(target, action.TargetIsBus, property));
            double limit = property == EventProperty.LowPass ? 100 : float.MaxValue;
            destination = Math.Clamp(destination, -limit, limit);
            offsets[target] = new(current, destination, clock.Ticks, destination == current ? 0 : duration, action.TransitionCurve);
        }
        ApplyVolumeActions();
    }

    private void ResetProperty(Dictionary<uint, AudioPlaybackRamp> offsets, uint target, long duration, int curve)
    {
        if (target != 0)
        {
            if (offsets.TryGetValue(target, out var ramp))
                offsets[target] = new(VolumeAt(ramp, clock.Ticks), 0, clock.Ticks, duration, curve);
            return;
        }
        foreach (var (id, ramp) in offsets.ToArray())
            offsets[id] = new(VolumeAt(ramp, clock.Ticks), 0, clock.Ticks, duration, curve);
    }

    private Dictionary<uint, AudioPlaybackRamp> BusPropertyRamps(EventProperty property) =>
        property == EventProperty.Volume ? busVolumeActions : busLowPassActions;

    private Dictionary<uint, AudioPlaybackRamp> GlobalPropertyRamps(EventProperty property) => property switch
    {
        EventProperty.Volume => globalVolumeActions,
        EventProperty.Pitch => globalPitchActions,
        _ => globalLowPassActions
    };

    private static Dictionary<uint, AudioPlaybackRamp> ObjectPropertyRamps(AudioObjectPlayback scope,
        EventProperty property) => property switch
    {
        EventProperty.Volume => scope.VolumeActions,
        EventProperty.Pitch => scope.PitchActions,
        _ => scope.LowPassActions
    };

    private void AdvanceVolumeActions()
    {
        if (volumeTransitionActive) ApplyVolumeActions();
    }

    private void SetEventMute(AudioEventAction action, AudioObjectPlayback scope)
    {
        var gains = action.TargetIsBus ? busMuteActions : action.IsGlobal ? globalMuteActions : scope.MuteActions;
        bool existing = gains.TryGetValue(action.Target, out var ramp);
        double current = existing ? VolumeAt(ramp, clock.Ticks) : 1;
        double target = action.Kind == "mute" ? 0 : 1;
        if (target == current && !existing) return;
        long duration = target == current ? 0 : action.TransitionMs * TimeSpan.TicksPerMillisecond;
        gains[action.Target] = new(current, target, clock.Ticks, duration, action.TransitionCurve);
        ApplyVolumeActions();
    }

    private double AuthoredProperty(uint target, bool isBus, EventProperty property)
    {
        if (isBus) return property == EventProperty.Volume ? catalog.BusVolumesDb.GetValueOrDefault(target) : 0;
        var authored = catalog.AuthoredProperties(target);
        return property switch
        {
            EventProperty.Volume => authored.VolumeDb,
            EventProperty.Pitch => authored.PitchCents,
            _ => authored.LowPassPercent
        };
    }

    private void ApplyVolumeActions()
    {
        volumeTransitionActive = false;
        var buses = ReadVolumeOffsets(busVolumeActions);
        foreach (var snapshot in snapshots)
            foreach (var pair in snapshot.Levels)
            {
                buses ??= [];
                buses[pair.Key] = buses.GetValueOrDefault(pair.Key) + pair.Value;
            }
        // Several overlapping announcements should produce the strongest duck, not multiply attenuation.
        var ducks = Ducks();
        if (ducks != null)
            foreach (var pair in ducks)
            {
                buses ??= [];
                buses[pair.Key] = buses.GetValueOrDefault(pair.Key) + pair.Value;
            }
        var busMutes = ReadVolumeOffsets(busMuteActions, neutral: 1);
        var busFilters = ReadVolumeOffsets(busLowPassActions);
        var globalVolumes = ReadVolumeOffsets(globalVolumeActions);
        var globalPitch = ReadVolumeOffsets(globalPitchActions);
        var globalFilters = ReadVolumeOffsets(globalLowPassActions);
        var globalMutes = ReadVolumeOffsets(globalMuteActions, neutral: 1);
        Dictionary<uint, double>? high = highPass.Count > 0 ? new(highPass) : null;
        foreach (var scope in AllObjects())
        {
            scope.EventVolumes = new AudioVolumeSnapshot(ReadVolumeOffsets(scope.VolumeActions), buses,
                ReadVolumeOffsets(scope.MuteActions, neutral: 1), busMutes, ReadVolumeOffsets(scope.LowPassActions), busFilters,
                globalVolumes, ReadVolumeOffsets(scope.PitchActions), globalPitch, globalFilters, globalMutes)
                { Solo = solo, BusHighPass = high };
            if (scope.Music is { } playback) playback.EventVolumes = catalog.HasMusicCurves
                ? scope.EventVolumes with { Parameters = CurrentParameters(scope) } : scope.EventVolumes;
            if (scope.Graph is { } graph) graph.EventVolumes = scope.EventVolumes;
        }
        track?.SetVolume(TrackLevel());
        foreach (var sound in sounds) ApplyVoiceProperties(sound);
    }

    private Dictionary<uint, double>? ReadVolumeOffsets(Dictionary<uint, AudioPlaybackRamp> actions, double neutral = 0)
    {
        if (actions.Count == 0) return null;
        Dictionary<uint, double> result = [];
        foreach (var (target, ramp) in actions.ToArray())
        {
            double value = VolumeAt(ramp, clock.Ticks);
            if (!ramp.IsComplete(clock.Ticks)) volumeTransitionActive = true;
            else if (value == neutral) actions.Remove(target);
            if (value != neutral) result.Add(target, value);
        }
        return result.Count > 0 ? result : null;
    }

    private static double VolumeAt(AudioPlaybackRamp ramp, long time) => ramp.IsComplete(time) ? ramp.To : ramp.At(time);
}

// The audio callback reads this snapshot without holding the event player's thread.
internal sealed record AudioVolumeSnapshot(IReadOnlyDictionary<uint, double>? VoiceOffsets,
    IReadOnlyDictionary<uint, double>? BusOffsets, IReadOnlyDictionary<uint, double>? MuteGains = null,
    IReadOnlyDictionary<uint, double>? BusMuteGains = null, IReadOnlyDictionary<uint, double>? LowPassOffsets = null,
    IReadOnlyDictionary<uint, double>? BusLowPassOffsets = null,
    IReadOnlyDictionary<uint, double>? GlobalVoiceOffsets = null, IReadOnlyDictionary<uint, double>? PitchOffsets = null,
    IReadOnlyDictionary<uint, double>? GlobalPitchOffsets = null, IReadOnlyDictionary<uint, double>? GlobalLowPassOffsets = null,
    IReadOnlyDictionary<uint, double>? GlobalMuteGains = null)
{
    public static readonly AudioVolumeSnapshot Empty = new(null, null);
    internal IReadOnlyDictionary<uint, double>? Parameters { get; init; }
    internal uint Solo { get; init; }
    internal Dictionary<uint, double>? BusHighPass { get; init; }
    internal double HighPassAt(AudioEventCatalog catalog, uint[] route) => Sum(catalog, route, BusHighPass, bus: true);

    public double At(AudioEventCatalog catalog, uint[] route)
    {
        return catalog.InheritedProperties(route).VolumeDb + Sum(catalog, route, catalog.BusVolumesDb, bus: true) +
            Sum(catalog, route, VoiceOffsets) + Sum(catalog, route, GlobalVoiceOffsets) +
            Sum(catalog, route, BusOffsets, bus: true);
    }

    public double PitchAt(AudioEventCatalog catalog, uint[] route) =>
        catalog.InheritedProperties(route).PitchCents + Sum(catalog, route, PitchOffsets) +
        Sum(catalog, route, GlobalPitchOffsets);

    public double LowPassAt(AudioEventCatalog catalog, uint[] route)
    {
        return catalog.InheritedProperties(route).LowPassPercent + Sum(catalog, route, LowPassOffsets) +
            Sum(catalog, route, GlobalLowPassOffsets) + Sum(catalog, route, BusLowPassOffsets, bus: true);
    }

    public double MuteGainAt(AudioEventCatalog catalog, uint[] route) =>
        Solo != 0 && !catalog.Matches(route, Solo, true) ? 0 :
        Mute(catalog, route, MuteGains) * Mute(catalog, route, GlobalMuteGains) *
        Mute(catalog, route, BusMuteGains, bus: true);

    private static double Sum(AudioEventCatalog catalog, uint[] route, IReadOnlyDictionary<uint, double>? values,
        bool bus = false)
    {
        if (values is null) return 0;
        double sum = 0;
        foreach (var (target, value) in values)
            if (catalog.Matches(route, target, bus)) sum += value;
        return sum;
    }

    private static double Mute(AudioEventCatalog catalog, uint[] route, IReadOnlyDictionary<uint, double>? values,
        bool bus = false)
    {
        if (values is null) return 1;
        double gain = 1;
        foreach (var (target, scale) in values)
            if (catalog.Matches(route, target, bus)) gain *= scale;
        return gain;
    }
}
