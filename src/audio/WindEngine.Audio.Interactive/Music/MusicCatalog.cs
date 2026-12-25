namespace WindEngine.Audio.Interactive;

internal sealed record MusicMarker(uint Id, double PositionMs, uint Name);
internal interface IMusicEnvelopePoint<T>
{
    double Seconds { get; }
    double Value { get; }
    int Curve { get; }
    T WithTime(double seconds);
}

internal sealed record MusicAutomationPoint(double Seconds, double Decibels, int Curve) : IMusicEnvelopePoint<MusicAutomationPoint>
{
    double IMusicEnvelopePoint<MusicAutomationPoint>.Value => Decibels;
    MusicAutomationPoint IMusicEnvelopePoint<MusicAutomationPoint>.WithTime(double seconds) => this with { Seconds = seconds };
}

internal sealed record MusicLowPassPoint(double Seconds, double Percent, int Curve) : IMusicEnvelopePoint<MusicLowPassPoint>
{
    double IMusicEnvelopePoint<MusicLowPassPoint>.Value => Percent;
    MusicLowPassPoint IMusicEnvelopePoint<MusicLowPassPoint>.WithTime(double seconds) => this with { Seconds = seconds };
}

internal sealed record MusicStinger(uint Trigger, uint Segment, int Sync, uint Cue, int RepeatMs, bool PlayInNextSegment);

internal sealed class MusicClip
{
    // A picosecond is well below a sample and covers timestamp round-off in v88 envelopes.
    private const double AutomationTimeToleranceSeconds = 1e-12;

    public int Subtrack { get; set; }
    public string Media { get; set; } = "";
    public double PlayAtMs { get; set; }
    public double BeginTrimMs { get; set; }
    public double EndTrimMs { get; set; }
    public double SourceDurationMs { get; set; }
    public MusicAutomationPoint[][] Automation { get; set; } = [];
    public MusicLowPassPoint[][] LowPassAutomation { get; set; } = [];

    internal (long Source, long Period, long Count)? EntryWindow(double entryMs, int rate)
    {
        long Frames(double ms) => checked((long)Math.Round(ms * rate / 1000));
        long entry = Frames(entryMs);
        long first = Math.Max(entry, Frames(PlayAtMs + BeginTrimMs));
        long last = Frames(PlayAtMs + SourceDurationMs + EndTrimMs);
        if (first >= entry + ScorePages.Size || first >= last) return null;
        long period = Math.Max(1, Frames(SourceDurationMs));
        long source = (first - Frames(PlayAtMs)) % period;
        return (source < 0 ? source + period : source, period, last - first);
    }

    public bool ValidateAndNormalize(int subtracks)
    {
        if (Subtrack < 0 || Subtrack >= subtracks || !double.IsFinite(PlayAtMs) || !double.IsFinite(BeginTrimMs)
            || !double.IsFinite(EndTrimMs) || !double.IsFinite(SourceDurationMs) || SourceDurationMs <= 0
            || SourceDurationMs + EndTrimMs <= BeginTrimMs)
        {
            return false;
        }

        return ValidateAutomation(Automation, double.NegativeInfinity, double.PositiveInfinity)
            && ValidateAutomation(LowPassAutomation, 0, 100);
    }

    private static bool ValidateAutomation<T>(T[][] envelopes, double min, double max) where T : IMusicEnvelopePoint<T>
    {
        foreach (var envelope in envelopes)
        {
            double previous = double.NegativeInfinity;
            for (int i = 0; i < envelope.Length; i++)
            {
                var point = envelope[i];
                if (!double.IsFinite(point.Seconds) || previous - point.Seconds > AutomationTimeToleranceSeconds
                    || !double.IsFinite(point.Value) || point.Value < min || point.Value > max || point.Curve is < 0 or > 9)
                {
                    return false;
                }
                if (point.Seconds < previous) envelope[i] = point.WithTime(previous);
                else previous = point.Seconds;
            }
        }
        return true;
    }
}

internal sealed class MusicPlaylistItem
{
    public uint Id { get; set; }
    public uint Segment { get; set; }
    public int Loop { get; set; } = 1;
    public uint Weight { get; set; } = 1;
    public int Mode { get; set; }
    public bool Shuffle { get; set; }
    public int AvoidRepeat { get; set; }
    public bool Empty { get; set; }
    public MusicPlaylistItem[] Items { get; set; } = [];

    public bool Validate(int depth = 0) => depth <= 64 && Loop >= 0 && AvoidRepeat >= 0 &&
        (Empty ? Segment == 0 && Items.Length == 0 && Mode is >= 0 and <= 3
            : Items.Length == 0 ? Segment != 0 : Mode is >= 0 and <= 3 && Items.All(item => item.Validate(depth + 1)));

    public bool HasSegments() => Items.Length == 0 ? Segment != 0 : Items.Any(item => item.HasSegments());
    public IEnumerable<uint> Segments() =>
        Items.Length == 0 ? (Segment == 0 ? [] : [Segment]) : Items.SelectMany(item => item.Segments());
}

internal sealed record MusicGameSync(uint Id, bool State, uint? FixedValue);

internal sealed class MusicDecision
{
    public MusicGameSync[] Groups { get; set; } = [];
    public bool Continuous { get; set; }
    public bool Weighted { get; set; }
    public MusicDecisionItem Tree { get; set; } = null!;
}

internal sealed class MusicDecisionItem
{
    public uint Key { get; set; }
    public uint Target { get; set; }
    public int Weight { get; set; } = 1;
    public int Probability { get; set; } = 100;
    public bool Empty { get; set; }
    public MusicDecisionItem[] Children { get; set; } = [];

    public bool Validate(int groups, int depth) => depth <= groups && groups <= 32 && Weight >= 0 &&
        Probability is >= 0 and <= 100 && (Empty ? Target == 0 && Children.Length == 0
            : Children.Length == 0 ? Target != 0 || depth == groups
            : Target == 0 && Children.All(item => item.Validate(groups, depth + 1)));

    public IEnumerable<uint> Targets() => Target != 0 ? [Target] : Children.SelectMany(item => item.Targets());
}

internal enum MusicEntryMode
{
    EntryCue,
    SameTime,
    RandomCue,
    RandomCustomCue,
    LastExitTime
}

internal sealed class MusicTransitionRule
{
    public uint[] Sources { get; set; } = [];
    public uint[] Destinations { get; set; } = [];
    public int Sync { get; set; } = 7;
    public uint Cue { get; set; }
    public MusicEntryMode Entry { get; set; }
    public uint DestinationCue { get; set; }
    public bool MatchSourceCue { get; set; }
    public int FadeOutMs { get; set; }
    public int FadeOutCurve { get; set; } = 4;
    public int FadeOutOffsetMs { get; set; }
    public int FadeInMs { get; set; }
    public int FadeInCurve { get; set; } = 4;
    public int FadeInOffsetMs { get; set; }
    public bool PlayPostExit { get; set; }
    public bool PlayPreEntry { get; set; }
    public uint Segment { get; set; }
    public bool SegmentPreEntry { get; set; }
    public bool SegmentPostExit { get; set; }
    public int SegmentInMs { get; set; }
    public int SegmentOutMs { get; set; }
    public int SegmentInCurve { get; set; } = 4;
    public int SegmentOutCurve { get; set; } = 4;
    public int SegmentInOffsetMs { get; set; }
    public int SegmentOutOffsetMs { get; set; }
}
