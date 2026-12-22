using System.Text.Json;
using System.Text.Json.Serialization;
using WindEngine.Build;

namespace WindEngine.Audio.Interactive.Build;

public sealed class AudioBuildPlugin : IResourceBuildPlugin
{
    public void Register(IResourceCompilerRegistry registry)
    {
        registry.Register(new AudioBankCompiler());
        registry.Register(new AudioStreamCompiler());
    }
}

internal sealed class AudioStreamCompiler : IResourceCompiler, IResourceBuildInputs
{
    public string Type => "wind.audioStream";
    public int FormatVersion => 1;
    public string CSharpType => "global::WindEngine.Audio.Interactive.AudioStream";
    public IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input) => [];
    public CompiledResource Compile(ResourceBuildInput input)
    {
        string ext = Path.GetExtension(input.SourceFile).ToLowerInvariant();
        if (ext is not (".ogg" or ".mp3")) throw new InvalidDataException("Audio streams require Ogg Vorbis or MP3.");
        return new(input.Id, input.Group, Type, 1, File.ReadAllBytes(input.SourceFile),
            new Dictionary<string, string> { ["extension"] = ext });
    }
}

/// <summary>Converts a named cue sheet or an already prepared version 1 event graph into a bank.</summary>
public sealed partial class AudioBankCompiler : IResourceCompiler, IResourceBuildInputs, IResourceSymbolProvider
{
    public string Type => "wind.audioBank";
    public int FormatVersion => 1;
    public string CSharpType => "global::WindEngine.Audio.Interactive.AudioBank";
    public IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input) => [];

    public IEnumerable<ResourceSymbol> GetSymbols(ResourceBuildInput input)
    {
        const string prefix = "global::WindEngine.Audio.Interactive.";
        using var doc = JsonDocument.Parse(File.ReadAllBytes(input.SourceFile));
        var root = doc.RootElement;
        bool compact = root.TryGetProperty("nodes", out _);
        if (root.TryGetProperty(compact ? "names" : "events", out var events))
            foreach (var item in events.EnumerateObject())
                yield return new("Events", Identifier(item.Name), prefix + "AudioEventId",
                    compact ? item.Value.GetUInt32() : AudioEventPlayer.EventId(item.Name));
        if (!compact && root.TryGetProperty("parameters", out var parameters))
            foreach (var parameter in parameters.EnumerateObject())
                yield return new("Parameters", Identifier(parameter.Name), prefix + "AudioParameterId",
                    AudioEventPlayer.EventId(parameter.Name));

        static string Identifier(string name)
        {
            var result = new System.Text.StringBuilder();
            if (name.Length == 0 || char.IsAsciiDigit(name[0])) result.Append('_');
            foreach (char c in name)
            {
                if (char.IsAsciiLetterOrDigit(c) || c == '_') result.Append(c);
                else if (c is '.' or ' ' or '-' or '/') result.Append('_');
                else result.Append('_').Append(((int)c).ToString("X4"));
            }
            return result.ToString();
        }
    }

    public CompiledResource Compile(ResourceBuildInput input)
    {
        try
        {
            byte[] source = File.ReadAllBytes(input.SourceFile);
            using var doc = JsonDocument.Parse(source);
            ValidateKeys(doc.RootElement);
            AudioEventCatalog catalog;
            if (doc.RootElement.TryGetProperty("nodes", out _))
            {
                catalog = AudioBank.Read(source);
                // Retain the compact input. Serializing all defaults expands large prepared scores.
                source = JsonSerializer.SerializeToUtf8Bytes(doc.RootElement);
            }
            else
            {
                var sheet = JsonSerializer.Deserialize<Sheet>(source, Options)
                    ?? throw new InvalidDataException("Missing audio event definitions.");
                catalog = new Authoring().Build(sheet);
                catalog.Validate();
                source = JsonSerializer.SerializeToUtf8Bytes(catalog, AudioEventJsonContext.Default.AudioEventCatalog);
            }

            string[] dependencies = catalog.Media.Values.Concat(catalog.Tracks.Values)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (dependencies.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Empty audio resource ID.");
            var deferred = dependencies.Where(catalog.Deferred).ToArray();
            if (deferred.Any(id => id.IndexOf('\n') >= 0)) throw new InvalidDataException("Invalid deferred resource ID.");
            // Keep the full graph for bundle validation, variant rebinding and mod boundaries.
            // Only the preload traversal skips these edges.
            return new(input.Id, input.Group, Type, FormatVersion, source,
                deferred.Length == 0 ? null : new Dictionary<string, string>
                { ["wind.deferredDependencies"] = string.Join("\n", deferred) }, dependencies);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException
            or NullReferenceException or OverflowException or FormatException)
        {
            throw new InvalidDataException($"Invalid bank '{input.Id}': {error.Message}", error);
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static void ValidateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) ValidateKeys(child);
        if (element.ValueKind != JsonValueKind.Object) return;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in element.EnumerateObject())
        {
            if (!keys.Add(item.Name)) throw new InvalidDataException($"Duplicate audio key '{item.Name}'.");
            ValidateKeys(item.Value);
        }
    }

    private sealed class Sheet
    {
        public int Version { get; init; } = 1;
        public Dictionary<string, Cue> Events { get; init; } = [];
        public Dictionary<string, float> Parameters { get; init; } = [];
        public Dictionary<string, float[]> ParameterRanges { get; init; } = [];
        public Dictionary<string, double> Buses { get; init; } = [];
        public Dictionary<string, int> BusLimits { get; init; } = [];
        public Dictionary<string, Dictionary<string, double>> Snapshots { get; init; } = [];
        public Dictionary<string, string> Tracks { get; init; } = [];
        public Dictionary<string, string> Loading { get; init; } = [];
    }

    private sealed class Cue
    {
        public string? Bus { get; init; }
        public int Priority { get; init; }
        public int MaxInstances { get; init; }
        public int MaxPerObject { get; init; }
        public string Overflow { get; init; } = "reject";
        public uint CooldownMs { get; init; }
        public string? DuckBus { get; init; }
        public double DuckDb { get; init; }
        public uint DuckAttackMs { get; init; }
        public uint DuckReleaseMs { get; init; }
        public bool Music { get; init; }
        public Node? Play { get; init; }
        public Command[] Actions { get; init; } = [];
    }

    private sealed class Command
    {
        public required string Kind { get; init; }
        public Node? Play { get; init; }
        public string? Target { get; init; }
        public string? Group { get; init; }
        public string? Bus { get; init; }
        public double Value { get; init; }
        public bool Global { get; init; }
        public uint DelayMs { get; init; }
        public uint TransitionMs { get; init; }
        public int Curve { get; init; } = 4;
    }

    private sealed partial class Node
    {
        public string? Type { get; init; }
        public string? Sound { get; init; }
        public int Weight { get; init; } = 1;
        public double VolumeDb { get; init; }
        public double[]? PitchSemitones { get; init; }
        public double LowPass { get; init; }
        public double HighPass { get; init; }
        public double Pan { get; init; }
        public int LoopCount { get; init; } = 1;
        public double DurationMs { get; init; }
        public int AvoidRepeat { get; init; }
        public bool Shuffle { get; init; }
        public bool Continuous { get; init; }
        public bool Global { get; init; }
        public int TransitionMode { get; init; }
        public double TransitionMs { get; init; }
        public string? Group { get; init; }
        public bool State { get; init; }
        public string? Default { get; init; }
        public Dictionary<string, Node> Cases { get; init; } = [];
        public Node[] Items { get; init; } = [];
        public Curve[] Curves { get; init; } = [];
    }

    private sealed record Curve(string Parameter, string Property, double[][] Points);

    private sealed partial class Authoring
    {
        private readonly AudioEventCatalog result = new();
        private readonly Dictionary<uint, string> names = [];
        private readonly Dictionary<string, uint> roots = new(StringComparer.OrdinalIgnoreCase);
        private uint next;

        private uint Id(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Missing audio name.");
            uint id = AudioEventPlayer.EventId(name);
            if (id == 0 || names.TryGetValue(id, out string? previous) && !string.Equals(previous, name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Ambiguous audio ID '{name}'.");
            names[id] = name;
            return id;
        }

        private uint Bus(string? name)
        {
            if (name == null) return 0;
            if (name.Count(c => c == '.') >= 128) throw new InvalidDataException("Bus hierarchy too deep.");
            uint id = Id(name);
            if (!result.BusParents.ContainsKey(id))
            {
                result.BusNames[id] = name;
                int separator = name.LastIndexOf('.');
                result.BusParents[id] = separator < 0 ? 0 : Bus(name[..separator]);
            }
            return id;
        }

        internal AudioEventCatalog Build(Sheet sheet)
        {
            result.Version = sheet.Version;
            result.Tracks = sheet.Tracks;
            result.Loading = sheet.Loading;
            foreach (var (name, volume) in sheet.Buses) result.BusVolumesDb.Add(Bus(name), volume);
            foreach (var (name, count) in sheet.BusLimits) result.BusLimits.Add(Bus(name), count);
            foreach (var (name, value) in sheet.Parameters) result.GameParameters.Add(Id(name), value);
            foreach (var (name, bounds) in sheet.ParameterRanges) result.ParameterRanges.Add(Id(name), bounds);
            foreach (var (name, levels) in sheet.Snapshots)
                result.Snapshots.Add(name, levels.ToDictionary(p => Bus(p.Key), p => p.Value));
            foreach (var (name, cue) in sheet.Events)
            {
                result.Names.Add(name, Id(name));
                if (cue.Play != null) roots.Add(name, ++next);
            }
            foreach (var (name, cue) in sheet.Events)
            {
                uint id = Id(name);
                result.Policies.Add(id, new()
                {
                    Priority = cue.Priority, MaxInstances = cue.MaxInstances, MaxPerObject = cue.MaxPerObject,
                    DuckAttackMs = cue.DuckAttackMs, DuckReleaseMs = cue.DuckReleaseMs,
                    Overflow = cue.Overflow, CooldownMs = cue.CooldownMs, Music = cue.Music,
                    DuckBus = Bus(cue.DuckBus), DuckDb = cue.DuckDb, Bus = Bus(cue.Bus)
                });
                List<AudioEventAction> actions = [];
                uint bus = Bus(cue.Bus);
                if (cue.Play != null)
                    actions.Add(new() { Kind = "play", Target = CompileNode(cue.Play, bus, roots[name]) });
                foreach (var command in cue.Actions) actions.Add(CompileAction(command, bus));
                if (actions.Count == 0) throw new InvalidDataException($"Empty event '{name}'.");
                result.Events.Add(id, actions.ToArray());
            }
            return result;
        }

        private AudioEventAction CompileAction(Command action, uint bus)
        {
            if (action.Bus != null && (action.Target != null ||
                action.Kind is not ("play" or "pause" or "resume" or "stop" or "setVolume" or "resetVolume"
                    or "mute" or "unmute" or "setLowPass" or "resetLowPass")))
                throw new InvalidDataException($"Invalid bus target for '{action.Kind}'.");
            if (action.Kind != "play" && action.Play != null)
                throw new InvalidDataException($"Unexpected playback node for '{action.Kind}'.");
            uint target;
            if (action.Kind == "play") target = CompileNode(action.Play ??
                throw new InvalidDataException("A play action needs a node."), action.Bus != null ? Bus(action.Bus) : bus);
            else if (action.Bus != null) target = Bus(action.Bus);
            else if (action.Kind.EndsWith("All", StringComparison.Ordinal)) target = 0;
            else if (action.Kind is "event" or "trigger" or "switch" or "state" or "setParameter" or "resetParameter")
                target = Id(action.Target);
            else if (!roots.TryGetValue(action.Target ?? "", out target))
                throw new InvalidDataException($"Unknown playback target '{action.Target}'.");

            return new()
            {
                Kind = action.Kind, Target = target, TargetIsBus = action.Bus != null && action.Kind != "play",
                Group = action.Kind is "switch" or "state" ? Id(action.Group) : 0,
                Scope = action.Global ? "global" : "gameObject", ParameterValue = action.Value,
                VolumeDb = action.Value, PitchCents = action.Value * 100, LowPassPercent = action.Value,
                DelayMs = action.DelayMs, TransitionMs = action.TransitionMs, TransitionCurve = action.Curve
            };
        }

        private uint CompileNode(Node input, uint bus, uint? root = null)
        {
            uint id = root ?? ++next;
            string kind = input.Type ?? "sound";
            var node = new AudioNode
            {
                Kind = kind == "blend" ? "layer" : kind, OutputBus = bus, VolumeDb = input.VolumeDb,
                LowPassPercent = input.LowPass, HighPassPercent = input.HighPass, Pan = input.Pan,
                LoopCount = input.LoopCount, DurationMs = input.DurationMs,
                Continuous = input.Continuous, Shuffle = input.Shuffle, Global = input.Global,
                AvoidRepeat = input.AvoidRepeat, TransitionMode = input.TransitionMode, TransitionTimeMs = input.TransitionMs,
                RtpcCurves = input.Curves.Select(CompileCurve).ToArray()
            };
            result.Nodes.Add(id, node);
            if (input.PitchSemitones is { } pitch)
            {
                if (pitch.Length != 2) throw new InvalidDataException("Expected [min, max] pitch in semitones.");
                node.PitchRangeCents = new(pitch[0] * 100, pitch[1] * 100);
            }

            switch (kind)
            {
                case "musicSegment" or "musicPlaylist" or "musicSwitch":
                    CompileProgram(node, input, id);
                    break;
                case "sound" when !string.IsNullOrWhiteSpace(input.Sound):
                    result.Media[input.Sound] = node.Media = input.Sound;
                    break;
                case "silent" when input.DurationMs > 0: break;
                case "layer" or "blend" when input.Items.Length > 0:
                    node.Children = input.Items.Select(item => CompileNode(item, 0)).ToArray();
                    break;
                case "random" or "sequence" when input.Items.Length > 0:
                    node.Items = input.Items.Select(item => new AudioPlaylistItem(CompileNode(item, 0), item.Weight)).ToArray();
                    break;
                case "switch" when input.Cases.Count > 0:
                    node.State = input.State;
                    node.Group = Id(input.Group);
                    node.Default = Id(input.Default ?? input.Cases.First().Key);
                    node.Cases = input.Cases.Select(pair => new AudioSwitchCase(Id(pair.Key), [CompileNode(pair.Value, 0)])).ToArray();
                    if (!node.Cases.Any(c => c.Value == node.Default)) throw new InvalidDataException("Unknown switch default.");
                    break;
                default: throw new InvalidDataException($"Unknown or incomplete '{kind}' node.");
            }
            return id;
        }

        private AudioRtpcCurve CompileCurve(Curve curve)
        {
            int property = curve.Property switch
            {
                "volumeDb" => AudioRtpcCurve.Volume, "pitchCents" => AudioRtpcCurve.Pitch,
                "lowPass" => AudioRtpcCurve.LowPass, "highPass" => AudioRtpcCurve.HighPass,
                "pan" => AudioRtpcCurve.Pan,
                _ => throw new InvalidDataException($"Unsupported curve property '{curve.Property}'.")
            };
            return new(Id(curve.Parameter), property, 0, curve.Points.Select(p => p.Length == 2
                ? new AudioRtpcPoint(p[0], p[1], 4) : throw new InvalidDataException("Expected [input, value].")).ToArray());
        }
    }
}
