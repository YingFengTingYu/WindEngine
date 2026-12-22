namespace WindEngine.Audio.Interactive.Build;

public sealed partial class AudioBankCompiler
{
    private sealed partial class Node
    {
        public double EntryMs { get; init; }
        public double? ExitMs { get; init; }
        public double Tempo { get; init; }
        public double GridMs { get; init; }
        public int BeatsPerBar { get; init; } = 4;
        public string Sync { get; init; } = "exit";
        public string? Marker { get; init; }
        public Dictionary<string, double> Markers { get; init; } = [];
        public Stem[] Tracks { get; init; } = [];
        public Dictionary<string, Accent> Stingers { get; init; } = [];
    }

    private sealed record Stem(string Media, double VolumeDb = 0, Curve[]? Curves = null,
        double StartMs = 0, double? DurationMs = null);
    private sealed record Accent(Node Segment, string Sync = "beat", string? Marker = null, int CooldownMs = 0);

    private sealed partial class Authoring
    {
        private static int Sync(string name, string? marker) => name switch
        {
            "immediate" => 0, "grid" => 1, "bar" => 2, "beat" => 3,
            "marker" when marker != null => 5, "exit" => 7,
            _ => throw new InvalidDataException($"Unknown music sync or missing marker '{name}'.")
        };

        private void CompileProgram(AudioNode output, Node input, uint id)
        {
            output.Tempo = input.Tempo;
            output.GridMs = input.GridMs;
            output.BeatsPerBar = input.BeatsPerBar;
            if (input.BeatsPerBar < 1 || input.GridMs < 0 || input.Tempo < 0 || input.TransitionMs > int.MaxValue)
                throw new InvalidDataException("Invalid music meter or transition.");
            CheckCurves(output.RtpcCurves);
            switch (input.Type)
            {
                case "musicSegment":
                    output.EntryMs = input.EntryMs;
                    output.ExitMs = input.ExitMs ?? input.DurationMs;
                    output.Markers = input.Markers.Select(pair => pair.Value >= 0 && pair.Value < input.DurationMs
                        ? new MusicMarker(Id(pair.Key), pair.Value, Id(pair.Key))
                        : throw new InvalidDataException($"Marker '{pair.Key}' outside segment.")).ToArray();
                    output.Children = input.Tracks.Select(Track).ToArray();
                    break;
                case "musicPlaylist":
                    if (input.Items.Length == 0) throw new InvalidDataException("Empty music playlist.");
                    output.Playlist = new MusicPlaylistItem
                    {
                        Id = id, Loop = input.LoopCount,
                        Items = input.Items.Select(item => new MusicPlaylistItem
                        {
                            Segment = Segment(item), Loop = item.LoopCount
                        }).ToArray()
                    };
                    break;
                case "musicSwitch":
                    if (input.Cases.Count == 0) throw new InvalidDataException("Empty music switch.");
                    var cases = new List<MusicDecisionItem>();
                    foreach (var (name, child) in input.Cases)
                    {
                        if (child.Type is not ("musicSegment" or "musicPlaylist" or "musicSwitch"))
                            throw new InvalidDataException("Music cases must reference music programs.");
                        cases.Add(new() { Key = Id(name), Target = CompileNode(child, 0) });
                    }
                    if (input.Default != null)
                    {
                        var found = cases.Find(c => c.Key == Id(input.Default)) ??
                            throw new InvalidDataException("Missing default music case.");
                        cases.Add(new() { Key = 0, Target = found.Target });
                    }
                    output.Decision = new()
                    {
                        Continuous = true, Groups = [new(Id(input.Group), input.State, null)],
                        Tree = new() { Children = cases.ToArray() }
                    };
                    break;
            }
            if (input.Type != "musicSegment")
            {
                output.Rules = [new()
                {
                    Sources = [uint.MaxValue], Destinations = [uint.MaxValue],
                    Sync = Sync(input.Sync, input.Marker), Cue = input.Marker == null ? 0 : Id(input.Marker),
                    FadeInMs = (int)input.TransitionMs, FadeOutMs = (int)input.TransitionMs
                }];
            }
            output.Stingers = input.Stingers.Select(s => new MusicStinger(Id(s.Key), Segment(s.Value.Segment),
                Sync(s.Value.Sync, s.Value.Marker), s.Value.Marker == null ? 0 : Id(s.Value.Marker),
                s.Value.CooldownMs, true)).ToArray();

            uint Segment(Node child) => child.Type == "musicSegment" ? CompileNode(child, 0)
                : throw new InvalidDataException("Expected a music segment.");

            static void CheckCurves(AudioRtpcCurve[] curves)
            {
                if (curves.Any(c => c.PropertyId is not (AudioRtpcCurve.Volume or AudioRtpcCurve.LowPass or AudioRtpcCurve.HighPass)))
                    throw new InvalidDataException("Music curves support gain, low pass and high pass.");
            }

            uint Track(Stem stem)
            {
                if (string.IsNullOrWhiteSpace(stem.Media) || stem.StartMs < 0 || stem.StartMs >= input.DurationMs)
                    throw new InvalidDataException("Invalid music layer.");
                var curves = (stem.Curves ?? []).Select(CompileCurve).ToArray();
                CheckCurves(curves);
                uint track = ++next;
                string key = "track/" + stem.Media;
                result.Media[key] = stem.Media;
                result.Nodes.Add(track, new()
                {
                    Kind = "musicTrack", VolumeDb = stem.VolumeDb, RtpcCurves = curves, Subtracks = 1,
                    Clips = [new() { Media = key, PlayAtMs = stem.StartMs,
                        SourceDurationMs = stem.DurationMs ?? input.DurationMs - stem.StartMs }]
                });
                return track;
            }
        }
    }
}
