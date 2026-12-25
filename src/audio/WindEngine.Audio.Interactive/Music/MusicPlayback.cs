using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using System.Collections.Concurrent;
using WindEngine;

namespace WindEngine.Audio.Interactive;

internal sealed class MusicPlayback : IPcmSource, IDisposable
{
    private readonly AudioEventCatalog catalog;
    private readonly IAudioDevice device;
    private readonly ScorePages pages;
    private readonly MusicProgramPlayback.PlaybackHistory history;
    private readonly ConcurrentQueue<EntryNotification>? entryNotifications;
    private List<MusicProgramPlayback> programs = [];
    private List<MusicProgramPlayback>? outgoing;
    private bool priming;
    private long underruns;
    private List<MusicProgramPlayback>? startingPrograms;
    private int startBatchDepth;
    private int entryGeneration;
    private volatile bool active;
    private volatile bool paused;
    private volatile float volume = 1;
    private volatile AudioVolumeSnapshot eventVolumes = AudioVolumeSnapshot.Empty;

    public MusicPlayback(AudioEventCatalog catalog, IAudioDevice device, Func<string, Stream> open, string directory, int? seed,
        ConcurrentQueue<EntryNotification>? entryNotifications = null)
    {
        if (device.MixFormat.ChannelCount != 2)
            throw new NotSupportedException("Interactive music requires a stereo WindEngine mix.");
        this.catalog = catalog;
        this.device = device;
        pages = new(catalog, device.MixFormat, open, directory);
        this.entryNotifications = entryNotifications;
        history = new(seed);
        device.RegisterSource(this, AudioBus.Music);
    }

    public bool IsActive => active && !paused && (!priming || outgoing != null || pages.Primed);
    internal int BufferBytes => pages.AllocatedBytes;
    internal long Underruns => Interlocked.Read(ref underruns);
    internal bool Buffered => pages.Ready;
    internal Exception? DecodeError => pages.Failure;
    internal void PumpOwner() => pages.PumpOwner();
    public AudioVolumeSnapshot EventVolumes { set => eventVolumes = value; }
    private List<MusicProgramPlayback> EventPrograms => startingPrograms ?? programs;
    private volatile int programCount;
    internal int ProgramCount => programCount;
    internal void Capture(List<MusicPosition> positions)
    {
        if (programCount == 0) return;
        device.WithAudioLock(AudioBus.Music, () =>
        {
            foreach (var voice in programs)
                if (voice.Position is { } position) positions.Add(position);
        });
    }

    internal void Observe()
    {
        if (programCount != 0) device.WithAudioLock(AudioBus.Music, ObservePrograms);
    }

    private void ObservePrograms()
    {
        foreach (var voice in programs) voice.Playback?.Observe();
    }

    public float Volume
    {
        get => volume;
        set
        {
            if (!float.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value));
            volume = value;
        }
    }

    public IDisposable BeginStartBatch()
    {
        startBatchDepth++;
        return new StartBatch(this);
    }

    public bool Start(uint root, uint[] route, double decibels, IReadOnlyDictionary<uint, uint> switches,
        IReadOnlyDictionary<uint, uint> states, AudioEventAction? action = null, Action? entryCallback = null)
    {
        var next = new MusicProgramPlayback(catalog, device.MixFormat.SampleRate, pages, history);
        if (!next.PrepareStart(root, route, decibels, switches, states)) return false;

        device.WithAudioLock(AudioBus.Music, () =>
        {
            var entry = entryCallback is null ? null : new EntryNotification(this, entryGeneration + 1, entryCallback);
            next.Start(action, entry);
            if (startBatchDepth > 0)
            {
                // Make roots visible to later event actions without mixing the first root while more PCM is loaded.
                (startingPrograms ??= []).Add(next);
            }
            else
            {
                Replace([next]);
            }
        });
        if (startBatchDepth == 0) device.DiscardBufferedAudio(AudioBus.Music);
        return true;
    }

    public void Refresh(IReadOnlyDictionary<uint, uint> switches, IReadOnlyDictionary<uint, uint> states,
        ReadOnlySpan<uint> groups, bool state)
    {
        var changed = groups.ToArray();
        device.WithAudioLock(AudioBus.Music, () =>
        {
            // Publish the new cue and its page requests together.
            foreach (var voice in EventPrograms) voice.Refresh(switches, states, changed, state);
            UpdateActivity();
        });
    }

    public bool Trigger(uint trigger)
    {
        bool accepted = false;
        device.WithAudioLock(AudioBus.Music, () =>
        {
            foreach (var voice in EventPrograms) accepted |= voice.TryStartStinger(trigger);
            if (accepted) Schedule();
        });
        return accepted;
    }

    public bool Stop(uint? target)
    {
        if (target is uint id) return ApplyPlaybackStop(new AudioEventAction { Kind = "stop", Target = id });

        bool stopped = false;
        device.WithAudioLock(AudioBus.Music, () =>
        {
            stopped = programs.Count > 0 || startingPrograms is { Count: > 0 };
            InvalidateEntries();
            programs.Clear();
            outgoing = null;
            startingPrograms?.Clear();
            programCount = 0;
            active = false;
            Schedule();
        });
        if (stopped) device.DiscardBufferedAudio(AudioBus.Music);
        return stopped;
    }

    public bool ApplyPlaybackStop(AudioEventAction action)
    {
        bool affected = false;
        device.WithAudioLock(AudioBus.Music, () =>
        {
            foreach (var voice in EventPrograms)
                if (action.Only == null || action.Only == voice.Playback) affected |= voice.ApplyPlaybackStop(action, paused);
            startingPrograms?.RemoveAll(static voice => !voice.HasContext);
            if (affected) outgoing = null;
            UpdateActivity();
        });
        if (affected && startingPrograms is null) device.DiscardBufferedAudio(AudioBus.Music);
        return affected;
    }

    public void SetPaused(bool value)
    {
        paused = value;
        if (value) device.DiscardBufferedAudio(AudioBus.Music);
    }

    public bool ApplyPlaybackPause(AudioEventAction action)
    {
        bool affected = false;
        device.WithAudioLock(AudioBus.Music, () =>
        {
            foreach (var voice in EventPrograms)
                if (action.Only == null || action.Only == voice.Playback) affected |= voice.ApplyPlaybackPause(action);
            UpdateActivity();
        });
        if (affected && startingPrograms is null) device.DiscardBufferedAudio(AudioBus.Music);
        return affected;
    }

    public void Dispose()
    {
        var cleanup = new DisposalBatch();
        cleanup.Run(() => Stop(null));
        cleanup.Run(() => device.UnregisterSource(this, AudioBus.Music));
        cleanup.ThrowIfFailed("Music cleanup failed.");
    }

    public void MixInto(float[] destination, int frameCount)
    {
        if (!IsActive) return;
        if (pages.Failure != null)
        {
            foreach (var voice in programs) voice.Playback?.Notify(AudioNotificationKind.PreparationFailed);
            programs.Clear();
            outgoing = null;
            UpdateActivity();
            return;
        }
        float gain = volume;
        var volumes = eventVolumes;
        if (priming && pages.Primed)
        {
            priming = false;
            outgoing = null;
        }
        var voices = outgoing ?? programs;
        int offset = 0;
        while (offset < frameCount)
        {
            // All roots in an event commit the same slice. No partial layers,
            // notification delivery or skipped score time on a cold page.
            int frames = Math.Min(ScorePages.Size / 2, frameCount - offset);
            foreach (var voice in voices) frames = voice.Available(frames);
            if (frames == 0)
            {
                Interlocked.Increment(ref underruns);
                break;
            }
            foreach (var voice in voices)
                voice.MixInto(destination, offset, frames, gain * (voice.Playback?.Volume ?? 1), volumes);
            offset += frames;
            if (offset < frameCount) Schedule();
        }
        UpdateActivity();
    }

    private void Replace(List<MusicProgramPlayback> ready)
    {
        InvalidateEntries();
        if (!priming && active) outgoing = programs;
        programs = ready;
        priming = true;
        UpdateActivity();
    }

    private void Schedule()
    {
        // Dense arrangements trade lookahead for layer count. Shrink all
        // roots together so a quiet layer can never lose its place.
        int window = device.MixFormat.SampleRate * 2;
        while (true)
        {
            foreach (var voice in programs) voice.Schedule(window);
            if (outgoing != null)
                foreach (var voice in outgoing) voice.Schedule(window);
            if (!pages.OverBudget || window <= 1) break;
            pages.ResetRequests();
            window /= 2;
        }
        if (!pages.OverBudget)
            foreach (var voice in programs) voice.WarmStingers();
        pages.Commit();
    }

    private void UpdateActivity()
    {
        for (int i = programs.Count - 1; i >= 0; i--)
            if (!programs[i].HasContext) programs.RemoveAt(i);
        programCount = programs.Count;
        active = programs.Exists(static voice => voice.IsActive);
        if (!active) outgoing = null;
        Schedule();
    }

    private void EndStartBatch()
    {
        if (--startBatchDepth != 0 || startingPrograms is not { } ready) return;
        device.WithAudioLock(AudioBus.Music, () =>
        {
            startingPrograms = null;
            Replace(ready);
        });
        device.DiscardBufferedAudio(AudioBus.Music);
    }

    // A rendered entry can still be queued after its program ends naturally.
    private void InvalidateEntries() => Volatile.Write(ref entryGeneration, entryGeneration + 1);

    internal sealed class EntryNotification(MusicPlayback owner, int generation, Action callback)
    {
        private volatile bool canceled;

        internal void Cancel() => canceled = true;
        internal void Publish() => owner.entryNotifications?.Enqueue(this);

        internal void Deliver()
        {
            if (!canceled && generation == Volatile.Read(ref owner.entryGeneration)) callback();
        }
    }

    private sealed class StartBatch(MusicPlayback owner) : IDisposable
    {
        private MusicPlayback? playback = owner;

        public void Dispose()
        {
            if (playback is not { } current) return;
            playback = null;
            current.EndStartBatch();
        }
    }
}

internal sealed partial class MusicProgramPlayback
{
    private readonly AudioEventCatalog catalog;
    private readonly ScorePages pages;
    private readonly int sampleRate;
    private readonly PlaybackHistory history;
    private readonly Dictionary<(uint Branch, uint Segment), long> lastExitTimes = [];
    private readonly List<Cue> tails = [];
    private MusicPlayback.EntryNotification? entryNotification;
    private Program? program;
    private Cue? current;
    private Change? pending;
    private Change? natural;
    private SwitchRequest? requestedSwitch;
    private bool playingBridge;
    private long clock;
    private bool active;
    private int eventPauseDepth;
    private float eventPauseGain = 1;
    private AudioPlaybackRamp? eventPauseRamp;
    private AudioPlaybackRamp? eventStartRamp;

    internal MusicProgramPlayback(AudioEventCatalog catalog, int sampleRate, ScorePages pages, PlaybackHistory history)
    {
        this.catalog = catalog;
        this.sampleRate = sampleRate;
        this.pages = pages;
        this.history = history;
    }

    private bool EventPaused => eventPauseDepth > 0 && eventPauseGain == 0;
    internal bool IsActive => active && !EventPaused;
    internal bool HasContext => active || program is not null;
    internal MusicPosition? Position
    {
        get
        {
            if (current is not { } cue) return null;
            long local = cue.LocalAt(clock);
            long beat = cue.BeatFrames >= 1 ? (long)Math.Floor((local - cue.Segment.Entry) / cue.BeatFrames) : -1;
            return new(cue.Segment.Id, local, beat, cue.LayerCount(local), pending?.At);
        }
    }
    internal PlayingEvent? Playback { get; private set; }

    internal bool PrepareStart(uint root, uint[] route, double decibels, IReadOnlyDictionary<uint, uint> switches,
        IReadOnlyDictionary<uint, uint> states)
    {
        var selected = Select(root, switches, states);
        if (selected is null) return false;
        program = Prepare(root, route, selected, decibels);
        return true;
    }

    internal void Start(AudioEventAction? action, MusicPlayback.EntryNotification? entry)
    {
        Playback = action?.Playback;
        if (program is not { } plan) return;
        entryNotification = entry;
        if (action is { TransitionMs: > 0 })
            eventStartRamp = new(0, 1, clock, Frames(action.TransitionMs), action.TransitionCurve);
        BeginFromSilence(plan, NextCue(plan));
    }

    internal void Refresh(IReadOnlyDictionary<uint, uint> switches, IReadOnlyDictionary<uint, uint> states,
        ReadOnlySpan<uint> groups, bool state)
    {
        var requested = requestedSwitch?.Program;
        if (program is not { } old || (!ReadsGroups(old, groups, state) &&
            (requested is null || !ReadsGroups(requested, groups, state)))) return;
        var selected = Select(old.Root, switches, states);
        if (selected is null || (requested ?? old).Lineage.SequenceEqual(selected)) return;
        if (old.Lineage.SequenceEqual(selected))
        {
            RestoreNaturalTransition();
            return;
        }

        var plan = Prepare(old.Root, old.Route, selected, old.BaseDb);
        var next = NextCue(plan);
        if (current is null) BeginFromSilence(plan, next);
        else
        {
            requestedSwitch = new SwitchRequest(plan, next);
            if (!TryQueueSwitch() && !playingBridge && !ReferenceEquals(pending, natural)) RestoreNaturalTransition(false);
        }
    }

    private bool TryQueueSwitch()
    {
        if (playingBridge || program is not { } old || current is not { } source || requestedSwitch is not { } request)
            return false;
        var rule = FindRule(old, source, request.Program, request.Cue);
        if (FindSync(old, source, rule) is not SyncPoint sync) return false;
        QueueChange(request.Program, request.Cue, rule, sync);
        return true;
    }

    private void RestoreNaturalTransition(bool clearRequest = true)
    {
        if (clearRequest) requestedSwitch = null;
        if (playingBridge || current is null) return;
        // Preserve the cue already drawn from a sequence or random playlist.
        pending = natural;
        current.FadeOut = pending?.Out ?? default;
        if (pending is null) QueueNaturalContinuation();
    }

    private bool ReadsGroups(Program selection, ReadOnlySpan<uint> ids, bool state)
    {
        foreach (uint id in selection.Lineage)
        {
            if (catalog.Nodes[id].Decision is not { } decision) continue;
            foreach (var group in decision.Groups)
            {
                if (group.State == state && group.FixedValue is null && ids.IndexOf(group.Id) >= 0)
                    return true;
            }
        }
        return false;
    }

    internal bool ApplyPlaybackStop(AudioEventAction action, bool paused)
    {
        long duration = paused || EventPaused ? 0 : Frames(action.TransitionMs);
        float startGain = StartGainAt(clock);
        bool affected = false;
        bool endProgram = false;
        if (current is { } cue)
            affected = cue.ApplyPlaybackStop(action, clock, duration, startGain, out endProgram);
        else if (program is { } existing)
            affected = endProgram = catalog.AppliesTo(action, ProgramRoute(existing));

        foreach (var tail in tails) affected |= tail.ApplyPlaybackStop(action, clock, duration, startGain, out _);
        foreach (var stinger in stingers)
            affected |= stinger.Phrase.ApplyPlaybackStop(action, clock, duration, startGain, out _);

        // Pre-entry material can be audible while its source cue is still playing.
        StopPreEntry(pending);
        StopPreEntry(pending?.Following);

        if (endProgram)
        {
            entryNotification?.Cancel();
            if (current is { } source) EndStingerSource(source, clock);
            pending = null;
            natural = null;
            requestedSwitch = null;
            program = null;
        }
        if (current is { } ended && clock >= ended.EndAt && pending is null) current = null;
        tails.RemoveAll(tail => clock >= tail.EndAt);
        stingers.RemoveAll(stinger => clock >= stinger.Phrase.EndAt || !HasStingerSource(stinger));
        active = current is not null || tails.Count > 0 || stingers.Count > 0;
        return affected;

        void StopPreEntry(Change? change)
        {
            if (change is not { PreEntry: true, Cue: { } next } || next.LocalAt(clock) < 0 || clock >= next.Anchor)
                return;
            affected |= next.ApplyPlaybackStop(action, clock, duration, startGain, out _);
            if (endProgram && next.EndAt > clock) tails.Add(next);
        }
    }

    internal bool ApplyPlaybackPause(AudioEventAction action)
    {
        bool matches = current is { } cue ? catalog.AppliesTo(action, cue.Route)
            : program is { } existing ? catalog.AppliesTo(action, ProgramRoute(existing))
            : tails.Any(tail => catalog.AppliesTo(action, tail.Route)) ||
                stingers.Any(stinger => catalog.AppliesTo(action, stinger.Phrase.Route));
        if (!matches) return false;
        if (action.IsPause)
        {
            if (eventPauseDepth == 0) SetEventPauseGain(0, action);
            if (eventPauseDepth < int.MaxValue) eventPauseDepth++;
            return true;
        }
        if (eventPauseDepth == 0) return false;
        eventPauseDepth = action.MasterResume ? 0 : eventPauseDepth - 1;
        if (eventPauseDepth == 0) SetEventPauseGain(1, action);
        return true;
    }

    private static IEnumerable<uint> ProgramRoute(Program owner) => owner.Lineage.AsEnumerable().Reverse().Concat(owner.Route.AsEnumerable().Reverse());

    private float StartGainAt(long frame) => eventStartRamp is { } fade && !fade.IsComplete(frame)
        ? (float)fade.At(frame) : 1;

    private void SetEventPauseGain(float gain, AudioEventAction action)
    {
        long frames = (long)action.TransitionMs * sampleRate / 1000;
        if (frames > 0 && eventPauseGain != gain)
            eventPauseRamp = new(eventPauseGain, gain, clock, frames, action.TransitionCurve);
        else
        {
            eventPauseRamp = null;
            eventPauseGain = gain;
        }
    }

    internal void Schedule(int window)
    {
        if (!active) return;
        long horizon = Math.Min(clock + window, current?.LookAhead(clock, sampleRate) ?? clock + sampleRate);
        current?.Schedule(clock, clock, horizon, pending?.PostExit == true);
        ScheduleChange(pending);
        ScheduleChange(pending?.Following);
        foreach (var tail in tails) tail.Schedule(clock, clock, horizon);
        foreach (var stinger in stingers)
            if (HasStingerSource(stinger)) stinger.Phrase.Schedule(clock, clock, horizon);

        void ScheduleChange(Change? change)
        {
            if (change?.Cue is not { } cue) return;
            long start = change.PreEntry ? cue.AbsoluteAt(0) : cue.Anchor;
            cue.Schedule(clock, Math.Max(clock, start), horizon, change.Following?.PostExit == true);
        }
    }

    internal int Available(int frames)
    {
        if (!IsActive || frames == 0) return frames;
        if (pending is { } change && clock >= change.At)
        {
            if (change.Cue?.Available(clock, 1) == 0)
            {
                // A cold immediate switch must not cut the playing bed. Move
                // to the next valid sync and recompute Same Time from that point.
                if (requestedSwitch is not { } request || playingBridge || current is not { } source ||
                    program is not { } owner || clock >= source.EndAt) return 0;
                var rule = FindRule(owner, source, request.Program, request.Cue);
                long earliest = Math.Min(clock + frames, source.EndAt);
                var sync = FindSync(owner, source, rule.Sync, rule.Cue, earliest);
                if (sync == null) return 0;
                QueueChange(request.Program, request.Cue, rule, sync.Value);
            }
            else ApplyChange(change);
        }
        if (pending is { } next)
        {
            frames = (int)Math.Min(frames, next.At - clock);
            if (next.PreEntry && next.Cue != null) frames = next.Cue.AvailablePreEntry(clock, frames);
            if (next.Following is { PreEntry: true, Cue: { } end }) frames = end.AvailablePreEntry(clock, frames);
        }
        if (current != null) frames = current.Available(clock, frames);
        foreach (var tail in tails) frames = tail.Available(clock, frames);
        foreach (var stinger in stingers)
        {
            if (!HasStingerSource(stinger) || frames == 0) continue;
            int ready = stinger.Phrase.Available(clock, frames);
            // An immediate trigger may race its first read. Start the entire
            // phrase together on the next slice, keeping the score audible.
            stinger.Waiting = ready == 0 && stinger.Immediate && clock == stinger.Phrase.Anchor;
            if (!stinger.Waiting) frames = ready;
        }
        return frames;
    }

    internal void MixInto(float[] destination, int offset, int frameCount, float level, AudioVolumeSnapshot volumes)
    {
        if (!IsActive) return;
        for (int frame = 0; frame < frameCount && active; frame++, clock++)
        {
            if (eventPauseRamp is { } ramp)
            {
                if (ramp.IsComplete(clock))
                {
                    eventPauseGain = (float)ramp.To;
                    eventPauseRamp = null;
                    if (EventPaused) break;
                }
                else eventPauseGain = (float)ramp.At(clock);
            }
            float gain = level * eventPauseGain;
            if (eventStartRamp is { } fade && fade.IsComplete(clock)) eventStartRamp = null;
            float startGain = StartGainAt(clock);
            if (current is { } cue && clock >= cue.EndAt)
            {
                if (pending is null)
                {
                    Playback?.Notify(AudioNotificationKind.Exit, clock, cue.Segment.Id);
                    EndStingerSource(cue, clock);
                    if (program is not null) lastExitTimes.Remove((program.Lineage[^1], cue.Segment.Id));
                    current = null;
                    if (requestedSwitch is null) program = null;
                    if (tails.Count == 0 && stingers.Count == 0)
                    {
                        active = false;
                        break;
                    }
                }
            }

            int sample = (offset + frame) * 2;
            if (Playback?.Publish != null) current?.Report(Playback, clock);
            current?.Mix(destination, sample, clock, sampleRate, gain, startGain, volumes);
            if (pending is { PreEntry: true, Cue: { } next })
                next.MixPreEntry(destination, sample, clock, sampleRate, gain, startGain, volumes);
            if (pending?.Following is { PreEntry: true, Cue: { } end })
                end.MixPreEntry(destination, sample, clock, sampleRate, gain, startGain, volumes);
            MixStingers(destination, sample, gain, startGain, volumes);

            for (int i = tails.Count - 1; i >= 0; i--)
            {
                Cue tail = tails[i];
                if (clock >= tail.EndAt) tails.RemoveAt(i);
                else tail.Mix(destination, sample, clock, sampleRate, gain, startGain, volumes);
            }

            // A cue becomes eligible only as the current segment mixes its authored entry frame.
            if (entryNotification is { } entry && program is not null && current is { } entered &&
                clock == entered.Anchor && clock < entered.EndAt && entered.Entry == entered.Segment.Entry)
                entry.Publish();

            if (current is null && tails.Count == 0 && stingers.Count == 0) active = false;
        }
        Playback?.Advance(clock, sampleRate);
    }

    private void BeginFromSilence(Program nextProgram, Cue? next)
    {
        // A switch can choose an empty playlist or an explicit empty branch.
        // Keep its context while the mixer is idle so the next switch can start a cue.
        program = nextProgram;
        current = next;
        pending = null;
        natural = null;
        requestedSwitch = null;
        playingBridge = false;
        active = current is not null || tails.Count > 0 || stingers.Count > 0;
        if (next is null) return;
        MusicTransitionRule rule = FindRule(null, null, nextProgram, next);
        long entry = DestinationPosition(nextProgram, next.Segment, rule, rule.Entry, new SyncPoint(clock), null);
        long at = clock + (rule is { Entry: MusicEntryMode.EntryCue, PlayPreEntry: true } ? entry : 0);
        next.Start(at, entry, FadeIn(at, rule.FadeInMs, rule.FadeInOffsetMs, rule.FadeInCurve));
        QueueNaturalContinuation();
    }

    private void QueueNaturalContinuation()
    {
        if (program is null || current is null) return;
        var next = NextCue(program);
        if (next is null) return;

        MusicTransitionRule rule = FindRule(program, current, program, next);
        QueueChange(program, next, rule, new SyncPoint(current.EndAt));
        natural = pending;
    }

    private void QueueChange(Program nextProgram, Cue? destination, MusicTransitionRule rule, SyncPoint sync)
    {
        if (current is not { } old) return;
        long at = sync.At;
        var bridge = rule.Segment != 0 ? DescribeSegment(rule.Segment) : null;
        // A transition segment replaces Same Time with Entry Cue.
        var entryMode = bridge is not null && rule.Entry == MusicEntryMode.SameTime ? MusicEntryMode.EntryCue : rule.Entry;
        long destinationEntry = destination is null ? 0
            : DestinationPosition(nextProgram, destination.Segment, rule, entryMode, sync, old);
        Change? following = null;
        Cue? incoming = destination;
        bool destinationPreEntry = entryMode == MusicEntryMode.EntryCue && rule.PlayPreEntry;
        bool preEntry = destinationPreEntry;
        Fader fadeIn = FadeIn(at, rule.FadeInMs, rule.FadeInOffsetMs, rule.FadeInCurve);
        if (bridge is not null)
        {
            incoming = PrepareCue(bridge, nextProgram);
            preEntry = rule.SegmentPreEntry;
            fadeIn = FadeIn(at, rule.SegmentInMs, rule.SegmentInOffsetMs, rule.SegmentInCurve);
            long onBridgeExit = at + bridge.Exit - bridge.Entry;
            destination?.Start(onBridgeExit, destinationEntry,
                FadeIn(onBridgeExit, rule.FadeInMs, rule.FadeInOffsetMs, rule.FadeInCurve));
            following = new Change(onBridgeExit, nextProgram, destination, destinationPreEntry, rule.SegmentPostExit,
                FadeOut(onBridgeExit, rule.SegmentOutMs, rule.SegmentOutOffsetMs, rule.SegmentOutCurve), null);
            destinationEntry = bridge.Entry;
        }

        incoming?.Start(at, destinationEntry, fadeIn);
        if (!ReferenceEquals(program, nextProgram))
        {
            incoming?.JoinPreEntry(clock);
            following?.Cue?.JoinPreEntry(clock);
        }
        old.FadeOut = FadeOut(at, rule.FadeOutMs, rule.FadeOutOffsetMs, rule.FadeOutCurve);
        pending = new Change(at, nextProgram, incoming, preEntry, rule.PlayPostExit, old.FadeOut, following);
    }

    private long DestinationPosition(Program nextProgram, Segment destination, MusicTransitionRule rule,
        MusicEntryMode mode, SyncPoint sync, Cue? source)
    {
        switch (mode)
        {
            case MusicEntryMode.SameTime when source is not null:
                long elapsed = source.LocalAt(sync.At) - source.Segment.Entry;
                return Math.Clamp(destination.Entry + elapsed, destination.Entry, destination.Exit - 1);
            case MusicEntryMode.RandomCue:
                return PickDestinationCue(destination, includeEntry: true, filter: 0);
            case MusicEntryMode.RandomCustomCue:
                if (rule.MatchSourceCue && sync.CueName == 0) return destination.Entry;
                uint filter = rule.MatchSourceCue ? sync.CueName : rule.DestinationCue;
                return PickDestinationCue(destination, includeEntry: false, filter);
            case MusicEntryMode.LastExitTime:
                var key = (Branch: nextProgram.Lineage[^1], Segment: destination.Id);
                long lastExit = source?.Segment.Id == destination.Id && program?.Lineage[^1] == key.Branch && !playingBridge
                    ? source.LocalAt(sync.At) : lastExitTimes.GetValueOrDefault(key, destination.Entry);
                return lastExit >= destination.Entry && lastExit < destination.Exit ? lastExit : destination.Entry;
            default:
                return destination.Entry;
        }
    }

    private long PickDestinationCue(Segment destination, bool includeEntry, uint filter)
    {
        long chosen = destination.Entry;
        int eligible = includeEntry ? 1 : 0;
        foreach (var marker in destination.Markers)
        {
            if (marker.IsEntry || marker.IsExit || marker.Frame < destination.Entry || marker.Frame >= destination.Exit
                || (filter != 0 && marker.Name != filter)) continue;
            eligible++;
            if (eligible == 1 || history.CueRandom.Next(eligible) == 0) chosen = marker.Frame;
        }
        return chosen;
    }

    private void ApplyChange(Change change)
    {
        if (current is { } old)
        {
            Playback?.Notify(AudioNotificationKind.Exit, clock, old.Segment.Id);
            EndStingerSource(old, change.At);
            if (program is not null && !playingBridge)
            {
                // Keep the committed sync position, independent of how long the outgoing tail plays.
                var key = (program.Lineage[^1], old.Segment.Id);
                long exit = old.LocalAt(change.At);
                if (exit >= old.Segment.Entry && exit < old.Segment.Exit) lastExitTimes[key] = exit;
                else lastExitTimes.Remove(key);
            }
            long fadeEnd = change.Out.Start + change.Out.Duration;
            long limit = change.PostExit ? old.AbsoluteAt(old.Segment.Duration) : old.EndAt;
            long stop = change.Out.Duration > 0 ? Math.Max(change.At, fadeEnd)
                : change.PostExit && change.At == old.EndAt ? limit : change.At;
            old.EndAt = Math.Min(limit, stop);
            if (old.EndAt > clock) tails.Add(old);
        }

        current = change.Cue;
        if (change.Following == null && current != null)
            Playback?.Notify(AudioNotificationKind.TransitionCompleted, clock, current.Segment.Id);
        program = change.NewProgram;
        pending = change.Following;
        playingBridge = pending is not null;
        natural = null;
        if (ReferenceEquals(requestedSwitch?.Program, program)) requestedSwitch = null;
        if (current is null)
        {
            if (requestedSwitch is { } request)
            {
                BeginFromSilence(request.Program, request.Cue);
                return;
            }
            active = tails.Count > 0 || stingers.Count > 0;
            return;
        }
        if (pending is not null) current.FadeOut = pending.Out;
        else if (!TryQueueSwitch()) QueueNaturalContinuation();
    }

    private MusicTransitionRule FindRule(Program? source, Cue? outgoing, Program destination, Cue? incoming)
    {
        foreach (uint id in (source ?? destination).Lineage.AsEnumerable().Reverse())
        {
            foreach (var rule in catalog.Nodes[id].Rules.AsEnumerable().Reverse())
            {
                if (Matches(rule.Sources, source?.Lineage, outgoing?.Segment.Id ?? 0)
                    && Matches(rule.Destinations, destination.Lineage, incoming?.Segment.Id ?? 0))
                {
                    return rule;
                }
            }
        }
        return new MusicTransitionRule();
    }

    private static bool Matches(uint[] ids, uint[]? lineage, uint currentSegment) =>
        ids.Contains(uint.MaxValue) || ids.Contains(currentSegment) || lineage is not null && ids.Any(lineage.Contains);

    private SyncPoint? FindSync(Program owner, Cue cue, MusicTransitionRule rule) =>
        FindSync(owner, cue, rule.Sync, rule.Cue, clock);

    private SyncPoint? FindSync(Program owner, Cue cue, int syncType, uint cueFilter, long earliest)
    {
        long entry = cue.Segment.Entry;
        long position = Math.Max(entry, cue.LocalAt(earliest));
        long exit = cue.Segment.Exit;
        long? result;
        uint name = 0;
        if (position > exit) return null;
        switch (syncType)
        {
            case 0:
                return new SyncPoint(earliest);
            case 1:
            case 2:
            case 3:
                AudioNode meter = owner.Lineage.AsEnumerable().Reverse().Prepend(cue.Segment.Id).Select(id => catalog.Nodes[id])
                    .FirstOrDefault(node => node.Tempo > 0 || node.GridMs > 0) ?? catalog.Nodes[cue.Segment.Id];
                double beat = meter.Tempo > 0 ? 60000 / meter.Tempo : 0;
                double period = (syncType switch
                {
                    1 => meter.GridMs,
                    2 => beat * Math.Max(1, meter.BeatsPerBar),
                    _ => beat
                }) * sampleRate / 1000;
                long from = entry + (syncType == 1 ? Frames(meter.GridOffsetMs) : 0);
                // Round each boundary from the entry cue so fractional frames do not accumulate drift.
                if (!double.IsFinite(period) || period < 1)
                {
                    result = exit;
                    break;
                }
                double index = Math.Max(0, Math.Floor((position - from) / period));
                double boundary = from + Math.Round(index * period);
                if (boundary < position) boundary = from + Math.Round((index + 1) * period);
                result = boundary <= exit ? (long)boundary : null;
                break;
            case 4:
            case 5:
                result = syncType == 4 && cueFilter == 0 ? exit : null;
                foreach (var marker in cue.Segment.Markers)
                {
                    if (marker.IsEntry || (syncType == 5 && marker.IsExit)
                        || marker.Frame < position || marker.Frame > exit || (cueFilter != 0 && cueFilter != marker.Name))
                        continue;
                    if (result is long found && (found < marker.Frame || (found == marker.Frame && name != 0))) continue;
                    result = marker.Frame;
                    name = marker.Name;
                }
                break;
            case 6:
                result = position == entry ? entry : null;
                break;
            case 8:
                return null;
            default:
                result = exit;
                break;
        }
        return result is long sync && sync <= exit ? new SyncPoint(Math.Max(earliest, cue.AbsoluteAt(sync)), name) : null;
    }

    private uint[]? Select(uint root, IReadOnlyDictionary<uint, uint> switches, IReadOnlyDictionary<uint, uint> states)
    {
        List<uint> path = [];
        for (uint id = root; ; )
        {
            path.Add(id);
            var node = catalog.Nodes[id];
            if (node.Decision is not { } decision)
                return node.Kind is "musicPlaylist" or "musicSegment" ? path.ToArray() : null;

            uint? next = Choose(decision, decision.Tree, 0);
            if (next is null or 0) return path.ToArray();
            id = next.Value;
        }

        uint? Choose(MusicDecision decision, MusicDecisionItem item, int depth)
        {
            if (item.Empty) return null;
            if (item.Children.Length == 0) return item.Target;
            MusicGameSync parameter = decision.Groups[depth];
            uint value = parameter.FixedValue ?? (parameter.State ? states : switches).GetValueOrDefault(parameter.Id);
            foreach (uint key in value == 0 ? [0u] : new[] { value, 0u })
            {
                var matches = new List<(uint Target, long Weight)>();
                foreach (var child in item.Children)
                {
                    if (child.Key != key) continue;
                    if (Choose(decision, child, depth + 1) is not uint target) continue;
                    if (!decision.Weighted) return target;
                    if (child.Probability >= 100 || history.RouteRandom.Next(100) < child.Probability)
                        matches.Add((target, Math.Max(1, child.Weight)));
                }

                if (matches.Count == 0) continue;
                long draw = history.RouteRandom.NextInt64(matches.Sum(item => item.Weight));
                foreach (var match in matches)
                {
                    draw -= match.Weight;
                    if (draw < 0) return match.Target;
                }
            }
            return null;
        }
    }

    private Program Prepare(uint root, uint[] route, uint[] path, double decibels)
    {
        double gain = decibels + path.Where(id => catalog.Nodes[id].Kind != "musicSegment").Sum(id => catalog.Nodes[id].VolumeDb);
        return new Program(root, route, path, decibels, gain, catalog.Nodes[path[^1]].Playlist);
    }

    private Segment DescribeSegment(uint id)
    {
        AudioNode node = catalog.Nodes[id];
        if (node.Kind != "musicSegment") throw new InvalidDataException($"Music playlist references non-segment {id}.");
        long entry = Frames(node.EntryMs);
        return new Segment(id, entry, Math.Max(entry + 1, Frames(node.ExitMs)), Math.Max(entry + 1, Frames(node.DurationMs)),
            node.Markers.Select(marker => new Marker(marker.Id, Frames(marker.PositionMs), marker.Name))
                .OrderBy(marker => marker.Frame).ToArray());
    }

    private Cue? NextCue(Program requested)
    {
        requested.Iterator ??= EnumerateProgram(requested).GetEnumerator();
        return requested.Iterator.MoveNext() ? PrepareCue(DescribeSegment(requested.Iterator.Current), requested) : null;
    }

    private IEnumerable<uint> EnumerateProgram(Program plan)
    {
        if (plan.Playlist is null)
        {
            if (catalog.Nodes[plan.Lineage[^1]].Kind == "musicSegment") yield return plan.Lineage[^1];
        }
        else
        {
            foreach (uint id in Enumerate(plan.Playlist)) yield return id;
        }
    }

    private IEnumerable<uint> Enumerate(MusicPlaylistItem item)
    {
        if (item.Empty) yield break;
        MusicPlaylistItem[] children = item.Items.Where(child => child.HasSegments()).ToArray();
        if (item.Segment == 0 && children.Length == 0) yield break;

        for (int repeat = 0; item.Loop == 0 || repeat < item.Loop; repeat++)
        {
            if (item.Segment != 0)
            {
                yield return item.Segment;
                continue;
            }
            if (item.Mode == 0)
            {
                foreach (var child in children)
                    foreach (uint id in Enumerate(child))
                        yield return id;
            }
            else
            {
                if (!history.PlaylistOrders.TryGetValue(item.Id, out var order))
                    history.PlaylistOrders.Add(item.Id, order = new PlayOrder());

                if (item.Mode == 1)
                {
                    var step = children[order.Next];
                    order.Next = (order.Next + 1) % children.Length;
                    foreach (uint id in Enumerate(step)) yield return id;
                }
                else
                {
                    var child = SelectRandom(item, children, order);
                    foreach (uint id in Enumerate(child)) yield return id;
                }
            }
        }
    }

    private MusicPlaylistItem SelectRandom(MusicPlaylistItem item, MusicPlaylistItem[] children, PlayOrder order)
    {
        int count = children.Length;
        if (order.Shuffled.Count == count) order.Shuffled.Clear();
        var available = Enumerable.Range(0, count).Where(i => !item.Shuffle || !order.Shuffled.Contains(i)).ToArray();
        var eligible = available.Where(i => !order.Recent.Contains(i)).ToArray();
        if (eligible.Length == 0) eligible = available;
        long weight = eligible.Sum(i => (long)children[i].Weight);
        int chosen = eligible[0];
        if (weight == 0) chosen = eligible[history.PlaylistRandom.Next(eligible.Length)];
        else
        {
            long draw = history.PlaylistRandom.NextInt64(weight);
            foreach (int candidate in eligible)
            {
                draw -= children[candidate].Weight;
                if (draw >= 0) continue;
                chosen = candidate;
                break;
            }
        }
        if (item.Shuffle) order.Shuffled.Add(chosen);
        order.Recent.Enqueue(chosen);
        while (order.Recent.Count > Math.Min(item.AvoidRepeat, count - 1)) order.Recent.Dequeue();
        return children[chosen];
    }

    private Cue PrepareCue(Segment segment, Program owner)
    {
        List<MixedClip> tracks = [];
        uint[] cueRoute = [segment.Id, .. ProgramRoute(owner)];
        var model = catalog.Nodes[segment.Id];
        foreach (uint id in model.Children)
        {
            var track = catalog.Nodes[id];
            if (track.Subtracks == 0) continue;
            int subtrack = 0;
            if (track.Mode == 1) subtrack = history.PlaylistRandom.Next(track.Subtracks);
            if (track.Mode == 2)
            {
                subtrack = history.SequenceTracks.GetValueOrDefault(id);
                history.SequenceTracks[id] = (subtrack + 1) % track.Subtracks;
            }
            double decibels = owner.Decibels + model.VolumeDb + track.VolumeDb;
            uint[] route = [id, .. cueRoute];
            foreach (var clip in track.Clips)
            {
                if (clip.Subtrack != subtrack) continue;
                var span = new Clip(Frames(clip.PlayAtMs), Frames(clip.PlayAtMs + clip.BeginTrimMs),
                    Frames(clip.PlayAtMs + clip.SourceDurationMs + clip.EndTrimMs),
                    Math.Max(1, Frames(clip.SourceDurationMs)), clip.Media, clip.Automation, clip.LowPassAutomation);
                tracks.Add(new MixedClip(span, decibels, route, Playback));
            }
        }
        var meter = cueRoute.Select(id => catalog.Nodes.GetValueOrDefault(id)).FirstOrDefault(node => node?.Tempo > 0);
        return new Cue(catalog, pages, segment, cueRoute, tracks.ToArray())
        {
            BeatFrames = meter != null ? 60d * sampleRate / meter.Tempo : 0,
            BeatsPerBar = Math.Max(1, meter?.BeatsPerBar ?? 1)
        };
    }

    private long Frames(double milliseconds) => checked((long)Math.Round(milliseconds * sampleRate / 1000));
    private Fader FadeIn(long at, int time, int offset, int curve) => new(at + Frames(offset), Frames(time), curve, false);
    private Fader FadeOut(long at, int time, int offset, int curve) => new(at + Frames(offset - (long)time), Frames(time), curve, true);
    private static float Gain(double decibels) => (float)Math.Pow(10, Math.Clamp(decibels, -120, 48) / 20);

    private static double Ease(double x, int curve) => curve switch
    {
        0 => Math.Pow(x, 1.0 / 3),
        1 => Math.Sin(x * Math.PI / 2),
        2 => Math.Sqrt(x),
        3 => x < .5 ? (1 - Math.Sqrt(1 - 4 * x * x)) / 2 : (1 + Math.Sqrt(1 - 4 * (x - 1) * (x - 1))) / 2,
        5 => x * x * (3 - 2 * x),
        6 => x * x,
        7 => 1 - Math.Cos(x * Math.PI / 2),
        8 => x * x * x,
        9 => x >= 1 ? 1 : 0,
        _ => x
    };

    private sealed class Cue(AudioEventCatalog catalog, ScorePages pages, Segment segment, uint[] route, MixedClip[] clips)
    {
        private readonly bool hasLowPass = clips.Any(clip => clip.LowPass is not null);

        public Segment Segment { get; } = segment;
        public long Entry { get; private set; } = segment.Entry;
        public long Anchor { get; private set; }
        public long EndAt { get; set; }
        public Fader FadeIn { get; private set; }
        public Fader FadeOut { get; set; }
        public uint[] Route { get; } = route;
        internal double BeatFrames { get; init; }
        internal int LayerCount(long local)
        {
            int result = 0;
            foreach (var layer in clips)
                if (local >= layer.Clip.Start && local < layer.Clip.End && AbsoluteAt(local) < layer.StopAt) result++;
            return result;
        }
        internal int BeatsPerBar { get; init; }
        private int nextMarker;

        internal void Report(PlayingEvent playback, long frame)
        {
            long local = LocalAt(frame);
            if (local == Segment.Entry) playback.Notify(AudioNotificationKind.Entry, frame, Segment.Id);
            while (nextMarker < Segment.Markers.Length && Segment.Markers[nextMarker].Frame <= local)
            {
                var marker = Segment.Markers[nextMarker++];
                if (marker.Frame == local) playback.Notify(AudioNotificationKind.Marker, frame, marker.Id);
            }
            if (BeatFrames < 1 || local < Segment.Entry) return;
            long delta = local - Segment.Entry;
            long beat = (long)Math.Round(delta / BeatFrames);
            if ((long)Math.Round(beat * BeatFrames) != delta) return;
            playback.Notify(AudioNotificationKind.Beat, frame, (uint)beat);
            if (beat % BeatsPerBar == 0) playback.Notify(AudioNotificationKind.Bar, frame, (uint)(beat / BeatsPerBar));
        }

        public void Start(long at, long entry, Fader fadeIn)
        {
            Anchor = at;
            nextMarker = 0;
            Entry = entry;
            EndAt = AbsoluteAt(Segment.Exit);
            FadeIn = fadeIn;
        }

        public long AbsoluteAt(long local) => Anchor + local - Entry;
        public long LocalAt(long frame) => frame - Anchor + Entry;

        // Authored bars are measured from the segment entry, never the start
        // of a file. Keep the rest of this bar and the next, bounded even for
        // a slow meter. Unmetered material uses one second of its timeline.
        internal long LookAhead(long clock, int rate)
        {
            double bar = BeatFrames * BeatsPerBar;
            if (!double.IsFinite(bar) || bar < 1) return clock + rate;
            long elapsed = LocalAt(clock) - Segment.Entry;
            double boundary = Math.Round((Math.Floor(elapsed / bar) + 2) * bar);
            return clock + (long)Math.Clamp(boundary - elapsed, rate, rate * 2d);
        }

        internal void Schedule(long clock, long start, long horizon, bool postExit = false)
        {
            long from = Math.Max(0, LocalAt(start));
            long limit = postExit ? AbsoluteAt(Segment.Duration) : EndAt;
            long until = Math.Min(horizon, limit);
            if (start >= until) return;
            foreach (var layer in clips)
            {
                var clip = layer.Clip;
                long first = Math.Max(from, clip.Start);
                // Bring a newly joining layer's first two pages in before
                // the normal window reaches it, including non-zero trims.
                long ahead = first > from && horizon - clock > 2 * ScorePages.Size
                    ? Math.Min(limit, horizon + 2 * ScorePages.Size) : until;
                long last = Math.Min(clip.End, LocalAt(Math.Min(ahead, layer.StopAt)));
                if (last > first)
                    pages.Request(clip.Media, clip.SourceAt(first), clip.Period, last - first, AbsoluteAt(first) - clock);
            }
        }

        private bool joining;

        // A live decision may arrive after the destination's pre-entry
        // began. Keep the source running while that pickup primes. Bind
        // every incoming layer at the current offset, without moving Anchor.
        internal void JoinPreEntry(long clock) => joining = clock >= AbsoluteAt(0);

        internal int AvailablePreEntry(long clock, int frames)
        {
            int ready = Available(clock, frames);
            if (joining && ready == 0 && clock < Anchor) return frames;
            joining = false;
            return ready;
        }

        internal void DelayStart()
        {
            Anchor++;
            EndAt++;
        }

        // Bind pages once per contiguous run. Stop at every layer onset,
        // page boundary or loop so the mixer never waits for the producer.
        internal int Available(long frame, int frames)
        {
            if (frame >= EndAt || frames == 0) return frames;
            long local = LocalAt(frame);
            if (local < 0) return (int)Math.Min(frames, -local);
            frames = (int)Math.Min(frames, EndAt - frame);
            foreach (var layer in clips)
            {
                var clip = layer.Clip;
                layer.Page = null;
                if (frame >= layer.StopAt || local >= clip.End) continue;
                if (local < clip.Start)
                {
                    frames = (int)Math.Min(frames, clip.Start - local);
                    continue;
                }
                long source = clip.SourceAt(local);
                layer.Page = pages.Find(clip.Media, source);
                if (layer.Page == null) return 0;
                frames = (int)Math.Min(frames, Math.Min(clip.Period - source, ScorePages.Size - source % ScorePages.Size));
            }
            return frames;
        }

        public bool ApplyPlaybackStop(AudioEventAction action, long clock, long duration, float startGain, out bool allStopping)
        {
            if (clips.Length == 0)
            {
                allStopping = catalog.AppliesTo(action, Route);
                if (allStopping) EndAt = Math.Min(EndAt, clock + duration);
                return allStopping;
            }

            bool affected = false;
            long lastStop = clock;
            foreach (var layer in clips)
            {
                if (catalog.AppliesTo(action, layer.Route))
                {
                    layer.Stop(clock, duration, action.TransitionCurve, startGain);
                    affected = true;
                }
                lastStop = Math.Max(lastStop, layer.StopAt);
            }
            allStopping = affected && lastStop != long.MaxValue;
            if (allStopping) EndAt = Math.Min(EndAt, lastStop);
            return affected;
        }

        public void MixPreEntry(float[] destination, int index, long frame, int sampleRate, float volume, float startGain,
            AudioVolumeSnapshot volumes)
        {
            if (!joining && frame < Anchor) Mix(destination, index, frame, sampleRate, volume, startGain, volumes);
        }

        public void Mix(float[] destination, int index, long frame, int sampleRate, float volume, float startGain,
            AudioVolumeSnapshot volumes)
        {
            long local = LocalAt(frame);
            if (local < 0 || frame >= EndAt) return;
            float level = volume * FadeIn.At(frame) * FadeOut.At(frame);
            if (level <= 0 && !hasLowPass) return;
            foreach (var layer in clips)
            {
                if (frame >= layer.StopAt) continue;
                Clip clip = layer.Clip;
                var lowPass = layer.LowPass;
                if (local < clip.Start || local >= clip.End || (level <= 0 && lowPass is null)) continue;
                int source = (int)(clip.SourceAt(local) % ScorePages.Size);
                var page = layer.Page!;
                if (source >= page.FrameCount) continue;

                ReadOnlySpan<short> pcm = page.Samples;
                int sample = source * 2;
                float left = pcm[sample];
                float right = pcm[sample + 1];
                double time = 0;
                if (lowPass is not null || clip.Automation.Length != 0) time = (local - clip.Start) / (double)sampleRate;
                if (lowPass is not null)
                {
                    double percent = layer.LowPassAt(catalog, volumes);
                    foreach (var envelope in clip.LowPassAutomation) percent += EnvelopeAt(envelope, time);
                    lowPass.Process(ref left, ref right, local, sampleRate, Math.Clamp(percent, 0, 100));
                }

                if (level <= 0) continue;
                float gain = level * layer.EventGainAt(frame, startGain) * layer.GainFor(catalog, volumes);
                layer.HighPass(ref left, ref right, sampleRate);
                foreach (var envelope in clip.Automation) gain *= Gain(EnvelopeAt(envelope, time));
                destination[index] += left * (gain / 32768);
                destination[index + 1] += right * (gain / 32768);
            }
        }

        private static double EnvelopeAt<T>(T[] points, double time) where T : IMusicEnvelopePoint<T>
        {
            if (points.Length == 0) return 0;
            if (time <= points[0].Seconds) return points[0].Value;
            for (int i = 1; i < points.Length; i++)
            {
                var next = points[i];
                if (time > next.Seconds) continue;
                var previous = points[i - 1];
                double amount = (time - previous.Seconds) / (next.Seconds - previous.Seconds);
                return previous.Value + (next.Value - previous.Value) * Ease(amount, previous.Curve);
            }
            return points[^1].Value;
        }
    }

    private readonly record struct Fader(long Start, long Duration, int Curve, bool Out)
    {
        public float At(long frame)
        {
            if (Duration <= 0) return 1;
            double fraction = Ease(Math.Clamp((frame - Start) / (double)Duration, 0, 1), Curve);
            return (float)(Out ? 1 - fraction : fraction);
        }
    }

    internal sealed class PlaybackHistory(int? seed)
    {
        internal readonly Random RouteRandom = seed is int fixedSeed ? new Random(fixedSeed) : new Random();
        internal readonly Random PlaylistRandom = seed is int orderSeed ? new Random(unchecked(orderSeed + 1)) : new Random();
        internal readonly Random CueRandom = seed is int cueSeed ? new Random(unchecked(cueSeed + 2)) : new Random();
        internal readonly Dictionary<uint, int> SequenceTracks = [];
        internal readonly Dictionary<uint, PlayOrder> PlaylistOrders = [];
    }

    internal sealed class PlayOrder
    {
        public int Next;
        public readonly Queue<int> Recent = new();
        public readonly HashSet<int> Shuffled = [];
    }

    private sealed record Program(uint Root, uint[] Route, uint[] Lineage, double BaseDb, double Decibels,
        MusicPlaylistItem? Playlist)
    {
        public IEnumerator<uint>? Iterator { get; set; }
    }

    private sealed record Segment(uint Id, long Entry, long Exit, long Duration, Marker[] Markers);
    private sealed record Clip(long Origin, long Start, long End, long Period, string Media,
        MusicAutomationPoint[][] Automation, MusicLowPassPoint[][] LowPassAutomation)
    {
        internal long SourceAt(long local)
        {
            long source = (local - Origin) % Period;
            return source < 0 ? source + Period : source;
        }
    }
    private sealed record Change(long At, Program NewProgram, Cue? Cue, bool PreEntry, bool PostExit, Fader Out, Change? Following);
    private sealed record SwitchRequest(Program Program, Cue? Cue);
    private readonly record struct SyncPoint(long At, uint CueName = 0);
    private readonly record struct Marker(uint Id, long Frame, uint Name)
    {
        public bool IsEntry => Id is 0 or 43573010;
        public bool IsExit => Id is 1 or 1539036744;
    }
    private sealed class MixedClip(Clip clip, double decibels, uint[] route, PlayingEvent? playing)
    {
        private AudioVolumeSnapshot? lastVolumes;
        private Dictionary<uint, double>? lastParameters;
        private double highPassPercent;
        private float highStateLeft, highStateRight, highCoefficient;
        private float gain = Gain(decibels);
        private double lowPassPercent;
        private AudioPlaybackRamp? stopRamp;
        public Clip Clip { get; } = clip;
        public Pcm16SoundBuffer? Page;
        public MusicClipLowPass LowPass { get; } = new();
        public uint[] Route { get; } = route;
        public long StopAt { get; private set; } = long.MaxValue;

        public void Stop(long clock, long duration, int curve, float startGain)
        {
            long end = clock + duration;
            if (end >= StopAt) return;
            stopRamp = duration > 0 ? new(EventGainAt(clock, startGain), 0, clock, duration, curve) : null;
            StopAt = end;
        }

        public float EventGainAt(long frame, float startGain) => stopRamp is { } ramp ? (float)ramp.At(frame) : startGain;

        public float GainFor(AudioEventCatalog catalog, AudioVolumeSnapshot volumes)
        {
            RefreshProperties(catalog, volumes);
            return gain;
        }

        public double LowPassAt(AudioEventCatalog catalog, AudioVolumeSnapshot volumes)
        {
            RefreshProperties(catalog, volumes);
            return lowPassPercent;
        }

        private void RefreshProperties(AudioEventCatalog catalog, AudioVolumeSnapshot volumes)
        {
            var parameters = playing?.Parameters;
            if (ReferenceEquals(lastVolumes, volumes) && ReferenceEquals(lastParameters, parameters)) return;
            lastParameters = parameters;
            double db = decibels + volumes.At(catalog, Route);
            lowPassPercent = volumes.LowPassAt(catalog, Route);
            highPassPercent = volumes.HighPassAt(catalog, Route);
            foreach (uint id in Route)
            {
                if (!catalog.Nodes.TryGetValue(id, out var node)) continue;
                lowPassPercent += node.LowPassPercent;
                highPassPercent += node.HighPassPercent;
                foreach (var curve in node.RtpcCurves)
                {
                    double input = catalog.GameParameters.GetValueOrDefault(curve.Parameter);
                    input = volumes.Parameters?.GetValueOrDefault(curve.Parameter, input) ?? input;
                    double value = curve.Evaluate(parameters?.GetValueOrDefault(curve.Parameter, input) ?? input);
                    if (curve.PropertyId == AudioRtpcCurve.Volume) db += value;
                    if (curve.PropertyId == AudioRtpcCurve.LowPass) lowPassPercent += value;
                    if (curve.PropertyId == AudioRtpcCurve.HighPass) highPassPercent += value;
                }
            }
            highCoefficient = 0;
            gain = Gain(db) * (float)volumes.MuteGainAt(catalog, Route);
            lastVolumes = volumes;
        }

        internal void HighPass(ref float left, ref float right, int rate)
        {
            if (highPassPercent <= 0) { highStateLeft = highStateRight = 0; return; }
            if (highCoefficient == 0)
            {
                double hz = Math.Min(rate * .45, 20 * Math.Pow(800, Math.Min(1, highPassPercent / 100)));
                highCoefficient = (float)(1 - Math.Exp(-2 * Math.PI * hz / rate));
            }
            highStateLeft += highCoefficient * (left - highStateLeft);
            highStateRight += highCoefficient * (right - highStateRight);
            left -= highStateLeft;
            right -= highStateRight;
        }
    }
}
