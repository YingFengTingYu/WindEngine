namespace WindEngine.Audio.Interactive;

internal sealed partial class MusicProgramPlayback
{
    private readonly List<StingerVoice> stingers = [];
    private readonly Dictionary<(uint Trigger, uint Segment), long> lastStingerStarts = [];
    private Cue? warmedCue;
    private readonly List<(string Media, long Source, long Period, long Count)> heads = [];

    internal void WarmStingers()
    {
        if (program is not { } owner || current is not { } cue)
        {
            warmedCue = null;
            return;
        }
        if (!ReferenceEquals(warmedCue, cue))
        {
            heads.Clear();
            warmedCue = cue;
            // Resolve overrides without drawing a random/sequence subtrack
            // before a real trigger. Limit both the work and the retained PCM.
            var seen = new HashSet<uint>();
            Collect(cue.Segment.Id);
            for (int i = owner.Lineage.Length - 1; i >= 0; i--) Collect(owner.Lineage[i]);

            void Collect(uint id)
            {
                foreach (var binding in catalog.Nodes[id].Stingers)
                {
                    if (!seen.Add(binding.Trigger) || binding.Sync != 0 || binding.Segment == 0) continue;
                    var node = catalog.Nodes[binding.Segment];
                    long entry = Frames(node.EntryMs);
                    foreach (uint track in node.Children)
                    foreach (var clip in catalog.Nodes[track].Clips)
                    {
                        if (heads.Count == ScorePages.MaxHeads) return;
                        long first = Math.Max(entry, Frames(clip.PlayAtMs + clip.BeginTrimMs));
                        long last = Frames(clip.PlayAtMs + clip.SourceDurationMs + clip.EndTrimMs);
                        if (first >= entry + ScorePages.Size || first >= last) continue;
                        long period = Math.Max(1, Frames(clip.SourceDurationMs));
                        long source = (first - Frames(clip.PlayAtMs)) % period;
                        heads.Add((clip.Media, source < 0 ? source + period : source, period, last - first));
                    }
                }
            }
        }
        foreach (var (media, source, period, count) in heads) pages.RequestHead(media, source, period, count);
    }

    internal bool TryStartStinger(uint trigger)
    {
        if (program is not { } owner || current is not { } source) return false;
        MusicStinger? binding = FindStinger(owner, source, trigger);
        if (binding is null || binding.Segment == 0) return false;
        var segment = DescribeSegment(binding.Segment);

        var key = (trigger, segment.Id);
        long repeat = Frames(binding.RepeatMs);
        if (repeat > 0 && ((lastStingerStarts.TryGetValue(key, out long last) && clock - last < repeat) ||
            stingers.Any(stinger => stinger.Key == key && stinger.Phrase.Anchor >= clock && HasStingerSource(stinger))))
        {
            return false;
        }

        // For a synchronized phrase, fit its pre-entry material before the chosen musical boundary.
        long earliest = binding.Sync == 0 ? clock : clock + segment.Entry;
        SyncPoint? point = FindSync(owner, source, binding.Sync, binding.Cue, earliest);
        if (point is null || (pending is { } change && point.Value.At > change.At))
        {
            // Look ahead at the cue already chosen by the main program without advancing its playlist.
            if (!binding.PlayInNextSegment || pending is not { Cue: { } next } following) return false;
            point = FindSync(following.NewProgram, next, binding.Sync, binding.Cue, Math.Max(earliest, following.At));
            if (point is null || (following.Following is { } nextChange && point.Value.At > nextChange.At)) return false;
            source = next;
        }

        var phrase = PrepareCue(segment, owner);
        phrase.Start(point.Value.At, segment.Entry, default);
        phrase.EndAt = phrase.AbsoluteAt(segment.Duration);
        stingers.Add(new StingerVoice(key, source, phrase, binding.Sync == 0));
        return true;
    }

    private MusicStinger? FindStinger(Program owner, Cue cue, uint trigger)
    {
        if (Array.Find(catalog.Nodes[cue.Segment.Id].Stingers, entry => entry.Trigger == trigger) is { } local) return local;
        for (int i = owner.Lineage.Length - 1; i >= 0; i--)
        {
            if (Array.Find(catalog.Nodes[owner.Lineage[i]].Stingers, entry => entry.Trigger == trigger) is { } inherited)
                return inherited;
        }
        return null;
    }

    private bool HasStingerSource(StingerVoice stinger) => stinger.Source is null ||
        ReferenceEquals(current, stinger.Source) || ReferenceEquals(pending?.Cue, stinger.Source) ||
        ReferenceEquals(pending?.Following?.Cue, stinger.Source);

    private void EndStingerSource(Cue source, long endedAt)
    {
        for (int i = stingers.Count - 1; i >= 0; i--)
        {
            var stinger = stingers[i];
            if (!ReferenceEquals(stinger.Source, source)) continue;
            if (stinger.Phrase.Anchor > endedAt) stingers.RemoveAt(i);
            else stinger.Source = null;
        }
    }

    private void MixStingers(float[] destination, int sample, float gain, float startGain, AudioVolumeSnapshot volumes)
    {
        for (int i = stingers.Count - 1; i >= 0; i--)
        {
            var stinger = stingers[i];
            Cue phrase = stinger.Phrase;
            if (clock >= phrase.EndAt || !HasStingerSource(stinger))
            {
                stingers.RemoveAt(i);
                continue;
            }
            if (stinger.Waiting)
            {
                phrase.DelayStart();
                continue;
            }
            if (clock == phrase.Anchor)
            {
                stinger.Source = null;
                lastStingerStarts[stinger.Key] = clock;
            }
            phrase.Mix(destination, sample, clock, sampleRate, gain, startGain, volumes);
        }
    }

    private sealed class StingerVoice((uint Trigger, uint Segment) key, Cue source, Cue phrase, bool immediate)
    {
        public bool Immediate { get; } = immediate;
        public bool Waiting { get; set; }
        public (uint Trigger, uint Segment) Key { get; } = key;
        public Cue Phrase { get; } = phrase;
        public Cue? Source { get; set; } = source;
    }
}
