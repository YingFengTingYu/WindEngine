using System.Text.Json.Serialization;

namespace WindEngine.Audio.Interactive;

internal sealed class AudioEventCatalog
{
    public int Version { get; set; }
    public Dictionary<string, string> Media { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, uint> Names { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<uint, AudioEventAction[]> Events { get; set; } = new();
    public Dictionary<uint, AudioNode> Nodes { get; set; } = new();
    public Dictionary<uint, AudioPropertyNode> PropertyNodes { get; set; } = new();
    public Dictionary<uint, uint> BusParents { get; set; } = new();
    public Dictionary<uint, double> BusVolumesDb { get; set; } = new();
    public Dictionary<uint, float> GameParameters { get; set; } = new();
    public Dictionary<uint, float[]> ParameterRanges { get; set; } = [];
    internal double Bound(uint id, double value) => ParameterRanges.TryGetValue(id, out var bounds)
        ? Math.Clamp(value, bounds[0], bounds[1]) : value;
    internal bool HasMusicCurves { get; private set; }
    public ParameterSwitchBinding[] ParameterSwitches { get; set; } = [];
    public Dictionary<uint, AudioEventPolicy> Policies { get; set; } = [];
    public Dictionary<uint, int> BusLimits { get; set; } = [];
    public Dictionary<uint, string> BusNames { get; set; } = [];
    public Dictionary<string, Dictionary<uint, double>> Snapshots { get; set; } = [];
    public Dictionary<string, string> Tracks { get; set; } = [];
    public Dictionary<string, string> Loading { get; set; } = [];
    internal AudioBank? Bank { get; set; }
    internal bool Deferred(string address) => Loading.GetValueOrDefault(address, "resident") != "resident";
    internal Dictionary<string, Playback.SoundClip> Clips { get; } = [];
    internal Dictionary<string, ReadOnlyMemory<byte>> Encoded { get; } = [];

    public void Validate()
    {
        if (Version != 1) throw new InvalidDataException($"Unsupported audio catalog version {Version}.");
        foreach (var (id, range) in ParameterRanges)
            if (!GameParameters.TryGetValue(id, out float initial) || range.Length != 2 ||
                !float.IsFinite(range[0]) || !float.IsFinite(range[1]) || initial < range[0] || initial > range[1])
                throw new InvalidDataException($"Invalid parameter range for {id}.");
        var mediaIds = Media.Values.ToHashSet(StringComparer.Ordinal);
        if (BusLimits.Any(pair => pair.Key == 0 || pair.Value <= 0))
            throw new InvalidDataException("Bus voice limits must be positive.");
        var trackIds = Tracks.Values.ToHashSet(StringComparer.Ordinal);
        foreach (var (address, mode) in Loading)
            if (string.IsNullOrWhiteSpace(address) || !(mediaIds.Contains(address) || trackIds.Contains(address)) ||
                mode is not ("resident" or "onDemand" or "streaming") || mode == "streaming" && mediaIds.Contains(address))
                throw new InvalidDataException($"Invalid loading policy '{mode}' for '{address}'.");
        foreach (var (id, policy) in Policies)
        {
            if (!Events.ContainsKey(id) || policy.MaxInstances < 0 || policy.MaxPerObject < 0 ||
                policy.Overflow is not ("reject" or "restart" or "oldest" or "quietest" or "lowestPriority" or "shared") ||
                !double.IsFinite(policy.DuckDb) || policy.DuckDb > 0)
                throw new InvalidDataException($"Invalid playback policy for event {id}.");
        }
        foreach (var (name, mix) in Snapshots)
            if (string.IsNullOrWhiteSpace(name) || mix.Values.Any(value => !double.IsFinite(value)))
                throw new InvalidDataException($"Invalid snapshot {name}.");
        ValidateReferences(BusParents.Keys, id => BusParents[id] is var parent && parent != 0 && BusParents.ContainsKey(parent)
            ? [parent] : []);
        if (GameParameters.Values.Any(value => !float.IsFinite(value)) || BusVolumesDb.Values.Any(value => !double.IsFinite(value)) ||
            ParameterSwitches.Select(binding => binding.Group).Distinct().Count() != ParameterSwitches.Length ||
            ParameterSwitches.Any(binding => !binding.IsValid()))
        {
            throw new InvalidDataException("Invalid game parameter or parameter-driven Switch binding.");
        }
        if (PropertyNodes.Any(pair => pair.Key == 0 || pair.Value.Parent == pair.Key ||
            !double.IsFinite(pair.Value.VolumeDb) || !double.IsFinite(pair.Value.PitchCents) ||
            !double.IsFinite(pair.Value.LowPassPercent) || pair.Value.LowPassPercent is < 0 or > 100))
            throw new InvalidDataException("Invalid authored audio property target.");
        foreach (var (name, eventId) in Names)
        {
            if (string.IsNullOrWhiteSpace(name) || !Events.ContainsKey(eventId))
                throw new InvalidDataException($"Invalid audio event alias '{name}'.");
        }

        foreach (var (id, actions) in Events)
        {
            foreach (var action in actions)
            {
                bool valid = action.Kind switch
                {
                    "play" => IsPlaybackNode(action.Target) && action.HasValidPlaybackTiming(),
                    "event" => Events.ContainsKey(action.Target),
                    "trigger" => action.Target != 0,
                    "setParameter" or "resetParameter" => action.Target != 0 && action.TransitionCurve is >= 0 and <= 9 &&
                        double.IsFinite(action.ParameterValue) && action.ParameterRange?.IsValid() != false,
                    "pause" or "pauseAll" or "resume" or "resumeAll" =>
                        (action.Target == 0) == (action.Kind is "pauseAll" or "resumeAll") &&
                        action.TransitionCurve is >= 0 and <= 9 && action.Exceptions.All(item => item.Target != 0),
                    "setVolume" or "resetVolume" or "resetVolumeAll" =>
                        (action.Target == 0) == (action.Kind == "resetVolumeAll") && action.HasValidPlaybackTiming() &&
                        action.Exceptions.Length == 0 && double.IsFinite(action.VolumeDb) && action.VolumeRangeDb?.IsValid() != false,
                    "setPitch" or "resetPitch" or "resetPitchAll" =>
                        (action.Target == 0) == (action.Kind == "resetPitchAll") && !action.TargetIsBus &&
                        action.HasValidPlaybackTiming() && action.Exceptions.Length == 0 &&
                        double.IsFinite(action.PitchCents) && action.PitchRangeCents?.IsValid() != false,
                    "setLowPass" or "resetLowPass" or "resetLowPassAll" =>
                        (action.Target == 0) == (action.Kind == "resetLowPassAll") && action.HasValidPlaybackTiming() &&
                        action.Exceptions.Length == 0 && double.IsFinite(action.LowPassPercent) && action.LowPassRange?.IsValid() != false,
                    "mute" or "unmute" => action.Target != 0 &&
                        action.TransitionCurve is >= 0 and <= 9 && action.Exceptions.Length == 0 &&
                        action.DelayRangeMs is null && action.TransitionRangeMs is null,
                    "stop" or "stopAll" => (action.Kind == "stopAll" || action.Target != 0) &&
                        action.HasValidPlaybackTiming() && action.Exceptions.All(item => item.Target != 0),
                    "switch" or "state" => true,
                    _ => false
                };
                if (!valid || action.Scope is not ("gameObject" or "global"))
                    throw new InvalidDataException($"Invalid action '{action.Kind}' in audio event {id}.");
            }
        }

        foreach (var (id, node) in Nodes)
        {
            if (node.Kind.StartsWith("music", StringComparison.Ordinal) && node.RtpcCurves.Length != 0) HasMusicCurves = true;
            bool valid = node.Kind switch
            {
                "sound" => Media.ContainsKey(node.Media),
                "sequence" or "random" => node.Items.All(item => item.Weight >= 0),
                "switch" => node.Cases.Select(entry => entry.Value).Distinct().Count() == node.Cases.Length,
                "musicTrack" => node.Mode is >= 0 and <= 2 && node.Subtracks >= 0 &&
                    node.Clips.All(clip => clip.ValidateAndNormalize(node.Subtracks) && Media.ContainsKey(clip.Media)),
                "musicSegment" => node.EntryMs >= 0 && (node.StingerTailOnly
                    ? node.ExitMs == node.EntryMs && node.DurationMs > node.ExitMs
                    : node.ExitMs > node.EntryMs && node.DurationMs >= node.ExitMs) &&
                    node.Children.All(track => Nodes.TryGetValue(track, out var t) && t.Kind == "musicTrack"),
                "musicPlaylist" => node.Playlist is { } playlist && playlist.Validate() && playlist.Segments().All(IsPlaybackNode),
                "musicSwitch" => node.Decision is { } decision && decision.Tree.Validate(decision.Groups.Length, 0) &&
                    decision.Tree.Targets().All(IsPlaybackNode),
                "layer" or "silent" => true,
                _ => false
            };
            if (node.Stingers.Length > 0)
                valid &= node.Kind is "musicSegment" or "musicSwitch" or "musicPlaylist" &&
                    node.Stingers.Select(stinger => stinger.Trigger).Distinct().Count() == node.Stingers.Length &&
                    node.Stingers.All(stinger => stinger.Trigger != 0 && stinger.Sync is >= 0 and <= 7 && stinger.RepeatMs >= 0 &&
                        (stinger.Segment == 0 || Nodes.TryGetValue(stinger.Segment, out var segment) && segment.Kind == "musicSegment"));
            if (!valid || node.AvoidRepeat < 0 || !double.IsFinite(node.VolumeDb) || !double.IsFinite(node.PitchCents) ||
                !double.IsFinite(node.DurationMs) || node.DurationMs < 0 || !double.IsFinite(node.Tempo) || node.Tempo < 0 ||
                node.BeatsPerBar < 0 || node.Markers.Any(marker => !double.IsFinite(marker.PositionMs) || marker.PositionMs < 0) ||
                !double.IsFinite(node.Pan) || node.Pan is < -1 or > 1 ||
                !double.IsFinite(node.HighPassPercent) || node.HighPassPercent is < 0 or > 100 ||
                !double.IsFinite(node.LowPassPercent) || node.LowPassPercent is < 0 or > 100 || node.LowPassRange?.IsValid() == false ||
                !double.IsFinite(node.InitialDelayMs) || node.InitialDelayMs < 0 || node.InitialDelayRangeMs?.IsValid() == false ||
                node.LoopCount < 0 || node.LoopCountMinDelta > node.LoopCountMaxDelta ||
                node.TransitionMode is < 0 or > 5 || !double.IsFinite(node.TransitionTimeMs) || node.TransitionTimeMs < 0 ||
                node.TransitionTimeRangeMs?.IsValid() == false || node.DurationRangeMs?.IsValid() == false ||
                node.Continuous && node.Kind is not ("sequence" or "random" or "switch") ||
                node.SwitchTransitions.Select(item => item.Child).Distinct().Count() != node.SwitchTransitions.Length ||
                node.SwitchTransitions.Any(item => item.Child == 0 || item.Mode is < 0 or > 1) ||
                node.VolumeRangeDb?.IsValid() == false || node.PitchRangeCents?.IsValid() == false ||
                node.RtpcCurves.Any(curve => !curve.IsValid()) ||
                node.Rules.Any(rule => rule.Segment != 0 && !IsPlaybackNode(rule.Segment)))
                throw new InvalidDataException($"Invalid audio node {id}.");
        }

        ValidateReferences(Events.Keys, id => Events[id].Where(action => action.Kind == "event").Select(action => action.Target));
        ValidateReferences(Nodes.Keys, id =>
        {
            var node = Nodes[id];
            return node.Kind switch
            {
                "sequence" or "random" => node.Items.Select(item => item.Id),
                "switch" => node.Cases.SelectMany(entry => entry.Children),
                "layer" or "musicSegment" => node.Children,
                "musicPlaylist" => node.Playlist!.Segments().Concat(node.Rules.Select(rule => rule.Segment).Where(id => id != 0)),
                "musicSwitch" => node.Decision!.Tree.Targets().Concat(node.Rules.Select(rule => rule.Segment).Where(id => id != 0)),
                _ => []
            };
        });
    }

    internal bool AppliesTo(AudioEventAction action, IEnumerable<uint> route)
    {
        if ((action.Kind is "pause" or "resume" or "stop") && !Matches(route, action.Target, action.TargetIsBus)) return false;
        return !action.Exceptions.Any(item => Matches(route, item.Target, item.IsBus));
    }

    internal bool Matches(IEnumerable<uint> route, uint target, bool isBus)
    {
        uint bus = 0;
        foreach (uint root in route)
        {
            uint node = root;
            for (int depth = 0; node != 0 && depth < 128; depth++)
            {
                if (!isBus && node == target) return true;
                if (!TryRouting(node, out uint parent, out uint output)) break;
                if (isBus && output != 0)
                {
                    bus = output;
                    break;
                }
                node = parent;
            }
            if (bus != 0) break;
        }
        for (int depth = 0; bus != 0 && depth < 128; depth++)
        {
            if (bus == target) return true;
            bus = BusParents.GetValueOrDefault(bus);
        }
        return false;
    }

    private bool TryRouting(uint id, out uint parent, out uint outputBus)
    {
        if (Nodes.TryGetValue(id, out var node))
        {
            parent = node.Parent;
            outputBus = node.OutputBus;
            return true;
        }
        if (PropertyNodes.TryGetValue(id, out var properties))
        {
            parent = properties.Parent;
            outputBus = properties.OutputBus;
            return true;
        }
        parent = outputBus = 0;
        return false;
    }

    internal AudioPropertyNode AuthoredProperties(uint id)
    {
        if (Nodes.TryGetValue(id, out var node))
            return new(node.Parent, node.OutputBus, node.VolumeDb, node.PitchCents, node.LowPassPercent);
        return PropertyNodes.GetValueOrDefault(id);
    }

    internal AudioPropertyNode InheritedProperties(uint[] leafRoute)
    {
        if (leafRoute.Length == 0 || PropertyNodes.Count == 0) return default;
        double volume = 0, pitch = 0, lowPass = 0;
        uint id = leafRoute[0];
        for (int depth = 0; id != 0 && depth < 128; depth++)
        {
            var source = AuthoredProperties(id);
            if (!leafRoute.Contains(id))
            {
                volume += source.VolumeDb;
                pitch += source.PitchCents;
                lowPass += source.LowPassPercent;
            }
            id = source.Parent;
        }
        return new(0, 0, volume, pitch, lowPass);
    }

    private bool IsPlaybackNode(uint id) => Nodes.TryGetValue(id, out var node) && !node.StingerTailOnly;

    private static void ValidateReferences(IEnumerable<uint> ids, Func<uint, IEnumerable<uint>> children)
    {
        var declared = ids.ToHashSet();
        Dictionary<uint, int> complete = [];
        HashSet<uint> path = [];
        foreach (uint id in declared) Visit(id);
        return;

        int Visit(uint id)
        {
            if (complete.TryGetValue(id, out int known)) return known;
            if (!declared.Contains(id)) throw new InvalidDataException($"Missing audio record {id}.");
            if (path.Count >= 128 || !path.Add(id))
                throw new InvalidDataException($"Recursive or excessively deep audio record {id}.");

            int depth = 1;
            foreach (uint child in children(id)) depth = Math.Max(depth, Visit(child) + 1);
            if (depth > 128) throw new InvalidDataException($"Excessively deep audio record {id}.");
            path.Remove(id);
            return complete[id] = depth;
        }
    }
}

internal sealed record AudioEventAction
{
    // Runtime identity never becomes part of the serialized definition.
    internal PlayingEvent? Playback { get; init; }
    internal PlayingEvent? Only { get; init; }
    public string Kind { get; set; } = "";
    public uint Target { get; set; }
    public uint Group { get; set; }
    public uint DelayMs { get; set; }
    public AudioTimeRange? DelayRangeMs { get; set; }
    public double ParameterValue { get; set; }
    public bool Relative { get; set; }
    public AudioPropertyRange? ParameterRange { get; set; }
    public double VolumeDb { get; set; }
    public AudioPropertyRange? VolumeRangeDb { get; set; }
    public double PitchCents { get; set; }
    public AudioPropertyRange? PitchRangeCents { get; set; }
    public double LowPassPercent { get; set; }
    public AudioPropertyRange? LowPassRange { get; set; }
    public uint TransitionMs { get; set; }
    public AudioTimeRange? TransitionRangeMs { get; set; }
    public int TransitionCurve { get; set; } = 4;
    public bool TargetIsBus { get; set; }
    public string Scope { get; set; } = "gameObject";
    public bool MasterResume { get; set; }
    public bool IncludePendingResume { get; set; }
    public AudioActionException[] Exceptions { get; set; } = [];

    internal bool HasValidPlaybackTiming() => TransitionCurve is >= 0 and <= 9 &&
        DelayRangeMs?.IsValid() != false && TransitionRangeMs?.IsValid() != false;

    internal bool IsGlobal => TargetIsBus || Scope == "global";
    internal bool IsPause => Kind is "pause" or "pauseAll";
    internal bool IsResume => Kind is "resume" or "resumeAll";
}

internal readonly record struct AudioPropertyNode(uint Parent, uint OutputBus, double VolumeDb, double PitchCents,
    double LowPassPercent);

internal sealed record AudioActionException(uint Target, bool IsBus);

internal sealed record AudioTimeRange(int Min, int Max)
{
    internal bool IsValid() => Min <= Max;

    internal uint Sample(uint value, Random random) =>
        (uint)Math.Clamp(value + random.NextInt64(Min, (long)Max + 1), 0, uint.MaxValue);
}

internal sealed class AudioNode
{
    public double Pan { get; set; }
    public double HighPassPercent { get; set; }
    public string Kind { get; set; } = "";
    public string Media { get; set; } = "";
    public double VolumeDb { get; set; }
    public double PitchCents { get; set; }
    public double LowPassPercent { get; set; }
    public AudioPropertyRange? LowPassRange { get; set; }
    public double InitialDelayMs { get; set; }
    public AudioPropertyRange? InitialDelayRangeMs { get; set; }
    public bool Continuous { get; set; }
    public bool Global { get; set; }
    public int LoopCount { get; set; } = 1;
    public int LoopCountMinDelta { get; set; }
    public int LoopCountMaxDelta { get; set; }
    public int TransitionMode { get; set; }
    public double TransitionTimeMs { get; set; }
    public AudioPropertyRange? TransitionTimeRangeMs { get; set; }
    public AudioPropertyRange? DurationRangeMs { get; set; }
    public AudioSwitchTransition[] SwitchTransitions { get; set; } = [];
    public uint OutputBus { get; set; }
    public uint Parent { get; set; }
    public AudioPropertyRange? VolumeRangeDb { get; set; }
    public AudioPropertyRange? PitchRangeCents { get; set; }
    public AudioRtpcCurve[] RtpcCurves { get; set; } = [];
    public uint Group { get; set; }
    public uint Default { get; set; }
    public bool State { get; set; }
    public bool Reset { get; set; }
    public bool Reverse { get; set; }
    public bool Shuffle { get; set; }
    public int AvoidRepeat { get; set; }
    public AudioPlaylistItem[] Items { get; set; } = [];
    public AudioSwitchCase[] Cases { get; set; } = [];
    public uint[] Children { get; set; } = [];
    public int Mode { get; set; }
    public int Subtracks { get; set; }
    public double DurationMs { get; set; }
    public double EntryMs { get; set; }
    public double ExitMs { get; set; }
    public double GridMs { get; set; }
    public double GridOffsetMs { get; set; }
    public double Tempo { get; set; }
    public int BeatsPerBar { get; set; }
    public MusicClip[] Clips { get; set; } = [];
    public MusicMarker[] Markers { get; set; } = [];
    public MusicPlaylistItem? Playlist { get; set; }
    public MusicDecision? Decision { get; set; }
    public MusicTransitionRule[] Rules { get; set; } = [];
    public MusicStinger[] Stingers { get; set; } = [];
    public bool StingerTailOnly { get; set; }
}

internal sealed record AudioPlaylistItem(uint Id, int Weight);
internal sealed record AudioSwitchCase(uint Value, uint[] Children);
internal sealed record AudioSwitchTransition(uint Child, int Mode, bool ContinueAcrossSwitch, bool FirstOnly,
    uint FadeOutMs, uint FadeInMs);

internal sealed record AudioPropertyRange(double Min, double Max)
{
    internal bool IsValid() => double.IsFinite(Min) && double.IsFinite(Max) && Min <= Max;

    internal double Sample(Random random)
    {
        if (Min == Max) return Min;
        double fraction = random.NextDouble();
        return Min * (1 - fraction) + Max * fraction;
    }
}

internal sealed record ParameterSwitchPoint(float At, uint Value);

internal sealed record ParameterSwitchBinding(uint Group, uint Parameter, ParameterSwitchPoint[] Points)
{
    public bool IsValid()
    {
        if (Points.Length == 0) return false;
        float previous = float.NegativeInfinity;
        foreach (var point in Points)
        {
            if (!float.IsFinite(point.At) || point.At < previous) return false;
            previous = point.At;
        }
        return true;
    }

    public uint SwitchAt(float input)
    {
        // Step intervals start at the authored mark. Clamp below the first
        // and above the last mark to their authored switch values.
        int left = 0;
        int right = Points.Length;
        while (left < right)
        {
            int middle = left + ((right - left) >> 1);
            if (Points[middle].At <= input) left = middle + 1;
            else right = middle;
        }
        return Points[Math.Max(0, left - 1)].Value;
    }
}

[JsonSerializable(typeof(AudioEventCatalog))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class AudioEventJsonContext : JsonSerializerContext;
