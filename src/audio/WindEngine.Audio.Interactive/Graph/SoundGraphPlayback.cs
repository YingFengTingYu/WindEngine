using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine.Audio.Decoding;
using WindEngine;

namespace WindEngine.Audio.Interactive;

/// <summary>Runs authored sound containers on the audio device's sample clock.</summary>
internal sealed class SoundGraphPlayback : IPcmSource, IDisposable
{
    private const AudioBus Bus = AudioBus.Direct;
    private readonly AudioEventCatalog catalog;
    private readonly IAudioDevice device;
    private readonly Func<string, Stream> open;
    private readonly string directory;
    private readonly int sampleRate;
    private readonly Random random;
    // Direct output pulls sources from a snapshot, outside the device's
    // registration lock. Graphs sharing playlist order must also share
    // the gate that protects voices, random selection and render state.
    private readonly object playbackGate;
    private readonly Dictionary<uint, PlayOrder> globalOrder;
    private readonly Dictionary<uint, PlayOrder> objectOrder = [];
    private readonly List<Run> runs = [];
    private readonly List<Run> starting = [];
    private readonly object parameterGate = new();
    private Dictionary<uint, double> parameters = [];
    private readonly Dictionary<uint, double> renderParameters = [];
    private volatile bool parametersDirty;
    private AudioVolumeSnapshot volumes = AudioVolumeSnapshot.Empty;
    private float soundVolume = 1;
    private float musicVolume = 1;
    private int startBatchDepth;
    private int mixRevision;
    private bool musicPaused;
    private bool disposed;
    private volatile bool active;

    private enum PlaylistTransition
    {
        Disabled, CrossfadeAmplitude, CrossfadePower, Delay, SampleAccurate, TriggerRate
    }

    public SoundGraphPlayback(AudioEventCatalog catalog, IAudioDevice device, Func<string, Stream> open, string directory,
        int? seed, SoundGraphPlayback? sharesGlobalOrderWith = null)
    {
        if (device.MixFormat.ChannelCount != 2)
            throw new NotSupportedException("Sound containers require a stereo WindEngine mix.");
        this.catalog = catalog;
        this.device = device;
        this.open = open;
        this.directory = directory;
        sampleRate = device.MixFormat.SampleRate;
        random = seed is int value ? new Random(value) : new Random();
        playbackGate = sharesGlobalOrderWith?.playbackGate ?? new();
        globalOrder = sharesGlobalOrderWith?.globalOrder ?? [];
        device.RegisterSource(this, Bus);
    }

    public bool IsActive => active;
    private SpatialMix spatial = new(1, 0, 1);
    internal void SetSpatial(SpatialMix mix)
    {
        lock (playbackGate)
        {
            spatial = mix;
            mixRevision++;
        }
    }

    internal int RunCount { get { lock (playbackGate) return runs.Count; } }
    internal int VoiceCount
    {
        get
        {
            int count = 0;
            lock (playbackGate)
                foreach (var run in runs)
                    if (!musicPaused || !run.MusicVoice) count += run.Root.VoiceCount;
            return count;
        }
    }
    internal void Observe()
    {
        lock (playbackGate)
            foreach (var run in runs) run.Playback?.Observe();
    }

    public AudioVolumeSnapshot EventVolumes
    {
        set
        {
            lock (playbackGate)
            {
                volumes = value;
                mixRevision++;
            }
        }
    }

    public void SetMixLevels(float sound, float music)
    {
        lock (playbackGate)
        {
            soundVolume = sound;
            musicVolume = music;
        }
    }

    public void SetParameters(IReadOnlyDictionary<uint, double> values)
    {
        var snapshot = new Dictionary<uint, double>(values);
        lock (parameterGate)
        {
            parameters = snapshot;
            parametersDirty = true;
        }
    }

    // Objects may publish several parameters per tick. A writer must never
    // wait for the mixer to finish rendering a whole device block.
    internal void SetParameter(uint id, double value)
    {
        lock (parameterGate)
        {
            if (parameters.TryGetValue(id, out double previous) && previous == value) return;
            parameters[id] = value;
            parametersDirty = true;
        }
    }

    // Called under playbackGate. If the writer is busy, keep the last
    // complete parameter set for this block and retry on the next one.
    private void RefreshRenderParameters()
    {
        if (!parametersDirty || !Monitor.TryEnter(parameterGate)) return;
        try
        {
            renderParameters.Clear();
            foreach (var pair in parameters) renderParameters.Add(pair.Key, pair.Value);
            parametersDirty = false;
            mixRevision++;
        }
        finally { Monitor.Exit(parameterGate); }
    }

    public void SetMusicPaused(bool paused)
    {
        lock (playbackGate)
        {
            musicPaused = paused;
            UpdateActivity();
        }
    }

    public IDisposable BeginStartBatch()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        lock (playbackGate) startBatchDepth++;
        return new StartBatch(this);
    }

    public bool Start(uint root, uint[] route, double decibels, double cents, IReadOnlyDictionary<uint, uint> switches,
        IReadOnlyDictionary<uint, uint> states, AudioEventAction play, bool musicVoice, double? ancestorLowPass = null)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        Dictionary<string, Pcm16SoundBuffer> buffers = [];
        lock (playbackGate)
        {
            var visited = new HashSet<Plan>(BclCompat.ReferenceComparer);
            foreach (var run in runs) run.Root.CollectBuffers(buffers, visited);
            foreach (var run in starting) run.Root.CollectBuffers(buffers, visited);
        }

        var preparation = new Preparation(this, switches, states, buffers, []);
        var graph = preparation.Build(root);
        uint[] ancestors = (route.Length > 0 && route[^1] == root ? route[..^1] : route.ToArray());
        Array.Reverse(ancestors);
        var inherit = new Properties(decibels, cents,
            ancestorLowPass ?? ancestors.Sum(id => catalog.Nodes[id].LowPassPercent),
            ancestors.SelectMany(id => catalog.Nodes[id].RtpcCurves).ToArray());

        lock (playbackGate)
        {
            var run = new Run(this, graph, ancestors, inherit, play, musicVoice);
            if (run.Root.Finished) return false;
            (startBatchDepth == 0 ? runs : starting).Add(run);
            UpdateActivity();
            return true;
        }
    }

    public void Refresh(IReadOnlyDictionary<uint, uint> switches, IReadOnlyDictionary<uint, uint> states,
        ReadOnlySpan<uint> groups, bool state)
    {
        if (groups.IsEmpty) return;
        uint[] changed = groups.ToArray();
        List<(Run Run, Plan Plan, HashSet<(uint Id, uint Value, bool Repeated)> Pinned)> relevant = [];
        Dictionary<string, Pcm16SoundBuffer> buffers = [];
        var visited = new HashSet<Plan>(BclCompat.ReferenceComparer);
        lock (playbackGate)
        {
            FindRelevant(runs);
            FindRelevant(starting);
        }

        List<(Run Run, Preparation Preparation)> prepared = [];
        foreach (var (run, prior, pinned) in relevant)
        {
            Dictionary<uint, int> stepItems = [];
            prior.CollectStepItems(stepItems);
            var preparation = new Preparation(this, switches, states, buffers, stepItems);
            preparation.Build(prior.Id);
            foreach (var (id, value, repeated) in pinned) preparation.Build(id, value, repeated);
            prepared.Add((run, preparation));
        }

        lock (playbackGate)
        {
            foreach (var (run, preparation) in prepared)
            {
                if (run.Root.Finished) continue;
                run.Root.Refresh(preparation.Get(run.Root.Plan.Id), preparation);
            }
            UpdateActivity();
        }
        return;

        void FindRelevant(List<Run> list)
        {
            foreach (var run in list)
            {
                run.Root.CollectBuffers(buffers, visited);
                if (!run.Root.ReadsGroups(changed, state)) continue;
                HashSet<(uint Id, uint Value, bool Repeated)> pinned = [];
                run.Root.CollectPinnedSwitches(pinned);
                relevant.Add((run, run.Root.Plan, pinned));
            }
        }
    }

    public bool ApplyPlaybackStop(AudioEventAction action) => ApplyAction(action, stop: true);

    public bool ApplyPlaybackPause(AudioEventAction action) => ApplyAction(action, stop: false);

    private bool ApplyAction(AudioEventAction action, bool stop)
    {
        bool affected = false;
        lock (playbackGate)
        {
            foreach (var run in runs)
                if (action.Only == null || action.Only == run.Playback)
                    affected |= run.Root.Apply(action, stop, musicPaused && run.MusicVoice);
            foreach (var run in starting)
                if (action.Only == null || action.Only == run.Playback)
                    affected |= run.Root.Apply(action, stop, musicPaused && run.MusicVoice);
            starting.RemoveAll(static run => run.Root.Finished);
            UpdateActivity();
        }
        return affected;
    }

    public bool StopAll()
    {
        lock (playbackGate)
        {
            bool stopped = runs.Count != 0 || starting.Count != 0;
            runs.Clear();
            starting.Clear();
            active = false;
            return stopped;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var cleanup = new DisposalBatch();
        cleanup.Run(() => StopAll());
        cleanup.Run(() => device.UnregisterSource(this, Bus));
        cleanup.ThrowIfFailed("Sound graph cleanup failed.");
    }

    public void MixInto(float[] destination, int frameCount)
    {
        // Never wait in the device callback. On contention the next
        // block resumes at the same sample, without losing the voice.
        if (!active || !Monitor.TryEnter(playbackGate)) return;
        try { RenderBlock(destination, frameCount); }
        finally { Monitor.Exit(playbackGate); }
    }

    private void RenderBlock(float[] destination, int frameCount)
    {
        RefreshRenderParameters();
        foreach (var run in runs)
        {
            if (musicPaused && run.MusicVoice || !run.Root.Advancing) continue;
            float level = (run.MusicVoice ? musicVolume : soundVolume) * (run.Playback?.Volume ?? 1) * spatial.Gain;
            int frame = 0;
            for (; frame < frameCount && run.Root.Advancing; frame++)
            {
                Stereo sample = default;
                run.Root.Render(ref sample);
                destination[frame * 2] += sample.Left * level;
                destination[frame * 2 + 1] += sample.Right * level;
            }
            run.Playback?.Advance(run.Frames += frame, sampleRate);
        }
        UpdateActivity();
    }

    private void UpdateActivity()
    {
        runs.RemoveAll(static run => run.Root.Finished);
        foreach (var run in runs)
            if (!(musicPaused && run.MusicVoice) && run.Root.Advancing) { active = true; return; }
        active = false;
    }

    private void EndStartBatch()
    {
        lock (playbackGate)
        {
            if (--startBatchDepth != 0 || starting.Count == 0) return;
            runs.AddRange(starting);
            starting.Clear();
            UpdateActivity();
        }
    }

    private long Frames(double milliseconds) =>
        (long)Math.Round(Math.Clamp(milliseconds, 0, uint.MaxValue) * sampleRate / 1000);

    private PlayOrder Order(uint id, AudioNode node)
    {
        if (node.Reset) return new PlayOrder(node.Items.Length);
        var store = node.Global ? globalOrder : objectOrder;
        if (!store.TryGetValue(id, out var order)) store[id] = order = new PlayOrder(node.Items.Length);
        return order;
    }

    private Pcm16SoundBuffer ReadPcm(string media)
    {
        if (catalog.Bank?.ReadDeferred(media) is { } deferred) return deferred;
        if (catalog.Clips.TryGetValue(media, out var clip)) return clip.Buffer;
        if (catalog.Encoded.TryGetValue(media, out var encoded))
            return PreparedAudioDecoder.Decode(encoded) ?? throw new InvalidDataException($"Invalid audio clip {media}.");
        using var stream = open(directory + catalog.Media[media]);
        using var content = new MemoryStream();
        stream.CopyTo(content);
        var pcm = PreparedAudioDecoder.Decode(content.GetBuffer().AsMemory(0, (int)content.Length));
        return pcm is { FrameCount: > 0 } ? pcm : throw new InvalidDataException($"Invalid prepared sound media '{media}'.");
    }

    private sealed class StartBatch(SoundGraphPlayback owner) : IDisposable
    {
        private SoundGraphPlayback? playback = owner;

        public void Dispose()
        {
            playback?.EndStartBatch();
            playback = null;
        }
    }

    private sealed record Plan(uint Id, AudioNode Model, uint Selected, int? StepItem, bool Repeated, Plan[] Children, Pcm16SoundBuffer? Pcm)
    {
        public bool ReadsGroups(uint[] groups, bool state)
        {
            // A step Switch can also change what a future iteration selects.
            if (Model.Kind == "switch" && Model.State == state && groups.Contains(Model.Group)) return true;
            foreach (var child in Children)
                if (child.ReadsGroups(groups, state)) return true;
            return false;
        }

        public void CollectBuffers(Dictionary<string, Pcm16SoundBuffer> buffers, HashSet<Plan> visited)
        {
            if (!visited.Add(this)) return;
            if (Pcm is { } pcm) buffers.TryAdd(Model.Media, pcm);
            foreach (var child in Children) child.CollectBuffers(buffers, visited);
        }

        public void CollectPinnedSwitches(HashSet<(uint Id, uint Value, bool Repeated)> pinned)
        {
            if (Model.Kind == "switch" && !Model.Continuous)
                pinned.Add((Id, Selected, Repeated));
            foreach (var child in Children) child.CollectPinnedSwitches(pinned);
        }

        public void CollectStepItems(Dictionary<uint, int> items)
        {
            if (StepItem is int index) items.TryAdd(Id, index);
            foreach (var child in Children) child.CollectStepItems(items);
        }
    }

    // Plans contain only the selected Switch branches and the possible next items of the reachable playlists.
    // Preparing a new branch can read files; publishing and mixing one cannot.
    private sealed class Preparation(SoundGraphPlayback owner, IReadOnlyDictionary<uint, uint> switches,
        IReadOnlyDictionary<uint, uint> states, Dictionary<string, Pcm16SoundBuffer> buffers, Dictionary<uint, int> stepItems)
    {
        private readonly Dictionary<(uint Id, uint? Fixed, bool Repeated), Plan> plans = [];

        public Plan Get(uint id) => plans[(id, null, false)];

        public Plan Fixed(Plan fallback) => plans.GetValueOrDefault((fallback.Id, fallback.Selected, fallback.Repeated), fallback);

        public Plan Build(uint id, uint? fixedSelection = null, bool repeated = false)
        {
            var key = (id, fixedSelection, repeated);
            if (plans.TryGetValue(key, out var built)) return built;

            var node = owner.catalog.Nodes[id];
            Pcm16SoundBuffer? pcm = null;
            uint selection = 0;
            int? stepItem = null;
            bool repeatsChildren = repeated || node.Continuous;
            Plan[] children;
            switch (node.Kind)
            {
                case "sound":
                    if (!buffers.TryGetValue(node.Media, out pcm)) buffers.Add(node.Media, pcm = owner.ReadPcm(node.Media));
                    children = [];
                    break;
                case "silent":
                    children = [];
                    break;
                case "layer":
                    children = BuildChildren(node.Children, repeatsChildren);
                    break;
                case "sequence":
                case "random":
                    if (node.Continuous && (uint)node.TransitionMode > (uint)PlaylistTransition.TriggerRate)
                        throw new NotSupportedException($"Sound container {id} uses transition mode {node.TransitionMode}.");
                    if (!repeatsChildren && node.Items.Length > 0)
                    {
                        if (!stepItems.TryGetValue(id, out int index))
                        {
                            lock (owner.playbackGate) index = owner.Order(id, node).Select(node, owner.random);
                            stepItems[id] = index;
                        }
                        stepItem = index;
                        children = [Build(node.Items[index].Id)];
                    }
                    else
                    {
                        children = BuildChildren(node.Items.Select(item => item.Id), repeatsChildren);
                    }
                    break;
                case "switch":
                    var values = node.State ? states : switches;
                    uint value = fixedSelection ?? values.GetValueOrDefault(node.Group, node.Default);
                    var selected = Array.Find(node.Cases, item => item.Value == value)
                        ?? Array.Find(node.Cases, item => item.Value == node.Default);
                    selection = selected?.Value ?? node.Default;
                    children = selected is null ? [] : BuildChildren(selected.Children, repeatsChildren);
                    break;
                default:
                    throw new NotSupportedException($"Sound container {id} contains unsupported node kind '{node.Kind}'.");
            }

            built = new Plan(id, node, selection, stepItem, repeated, children, pcm);
            plans.Add(key, built);
            return built;
        }

        private Plan[] BuildChildren(IEnumerable<uint> ids, bool repeated) => ids.Select(id => Build(id, repeated: repeated)).ToArray();
    }

    private readonly record struct Properties(double Db, double Cents, double LowPass, AudioRtpcCurve[] Curves,
        double HighPass = 0, double Pan = 0);

    private sealed class Run
    {
        public long Frames;
        public SoundGraphPlayback Owner { get; }
        public Voice Root { get; }
        public bool MusicVoice { get; }
        public PlayingEvent? Playback { get; }

        public Run(SoundGraphPlayback owner, Plan plan, uint[] route, Properties inherit, AudioEventAction play, bool musicVoice)
        {
            Owner = owner;
            MusicVoice = musicVoice;
            Playback = play.Playback;
            Root = Create(plan, route, inherit);
            Root.FadeIn(owner.Frames(play.TransitionMs), play.TransitionCurve);
        }

        public Voice Create(Plan plan, uint[] route, Properties inherit)
        {
            return plan.Model.Kind switch
            {
                "sound" => new PcmVoice(this, plan, route, inherit),
                "silent" => new SilenceVoice(this, plan, route, inherit),
                "layer" => new LayerVoice(this, plan, route, inherit),
                "switch" => new SwitchVoice(this, plan, route, inherit),
                _ => new PlaylistVoice(this, plan, route, inherit)
            };
        }
    }

    private struct Stereo
    {
        public float Left;
        public float Right;

        public void Add(Stereo sample, float gain)
        {
            Left += sample.Left * gain;
            Right += sample.Right * gain;
        }
    }

    private struct Fade
    {
        private float from, to;
        private long current, frames;
        private int curve;
        public float Value => current >= frames ? to : (float)AudioInterpolation.Between(from, to, (double)current / frames, curve);
        public bool Complete => current >= frames;
        public bool Ending => to == 0;
        public long Remaining => frames - current;

        public Fade(float value) => from = to = value;

        public void Set(float start, float target, long duration, int shape)
        {
            from = start;
            to = target;
            frames = duration;
            current = 0;
            curve = shape;
        }

        public void Advance()
        {
            if (current < frames) current++;
        }
    }

    private abstract class Voice
    {
        private long delay;
        private int pauseDepth;
        private Fade pause = new(1);
        private Fade eventFade = new(1);
        private Fade overlap = new(1);
        private bool stopped;
        protected Run Run { get; }
        protected SoundGraphPlayback Owner => Run.Owner;
        protected Properties Properties { get; }
        protected uint[] Route { get; }
        public Plan Plan { get; protected set; }
        protected AudioNode Model => Plan.Model;

        protected Voice(Run run, Plan plan, uint[] route, Properties inherit)
        {
            Run = run;
            Plan = plan;
            Route = [plan.Id, ..route];
            var model = plan.Model;
            var random = Owner.random;
            Properties = new Properties(
                inherit.Db + model.VolumeDb + (model.VolumeRangeDb?.Sample(random) ?? 0),
                inherit.Cents + model.PitchCents + (model.PitchRangeCents?.Sample(random) ?? 0),
                inherit.LowPass + model.LowPassPercent + (model.LowPassRange?.Sample(random) ?? 0),
                model.RtpcCurves.Length == 0 ? inherit.Curves : [..model.RtpcCurves, ..inherit.Curves],
                inherit.HighPass + model.HighPassPercent, inherit.Pan + model.Pan);
            delay = Owner.Frames(model.InitialDelayMs + (model.InitialDelayRangeMs?.Sample(random) ?? 0));
        }

        public bool Finished => stopped || (delay == 0 && ContentFinished);
        internal virtual int VoiceCount => this is PcmVoice && Advancing && delay == 0 ? 1 : 0;
        public bool Advancing => !Finished && !(pauseDepth > 0 && pause.Complete) && (delay > 0 || ContentAdvancing);
        public bool Stopped => stopped || eventFade.Ending;
        public long InitialDelay => delay;
        public float OverlapGain => overlap.Value;

        public long Remaining
        {
            get
            {
                if (Finished) return 0;
                if (pauseDepth > 0) return long.MaxValue;
                long content = ContentRemaining;
                long total = content > long.MaxValue - delay ? long.MaxValue : content + delay;
                if (eventFade.Ending) total = Math.Min(total, eventFade.Remaining);
                if (overlap.Ending) total = Math.Min(total, overlap.Remaining);
                return total;
            }
        }

        protected abstract bool ContentFinished { get; }
        protected abstract bool ContentAdvancing { get; }
        protected abstract long ContentRemaining { get; }
        protected abstract void RenderContent(ref Stereo mix);

        public void FadeIn(long frames, int curve)
        {
            if (frames > 0) eventFade.Set(0, 1, frames, curve);
        }

        public void Overlap(float from, float to, long frames, int curve)
        {
            if (to == 0 && (frames == 0 || !Advancing))
            {
                stopped = true;
                return;
            }
            overlap.Set(from, to, frames, curve);
        }

        public void Render(ref Stereo mix)
        {
            if (!Advancing) return;
            bool waiting = delay > 0;
            if (waiting) delay--;
            else
            {
                Stereo dry = default;
                RenderContent(ref dry);
                mix.Add(dry, pause.Value * eventFade.Value * overlap.Value);
            }

            pause.Advance();
            if (eventFade.Ending || !waiting) eventFade.Advance();
            overlap.Advance();
            if (eventFade.Ending && eventFade.Complete || overlap.Ending && overlap.Complete) stopped = true;
        }

        public bool Apply(AudioEventAction action, bool stop, bool externallyPaused)
        {
            if (!Finished && AppliesToSubtree(action))
            {
                long frames = Owner.Frames(action.TransitionMs);
                if (stop)
                {
                    if (!Advancing || externallyPaused || frames == 0) stopped = true;
                    else if (!eventFade.Ending || frames < eventFade.Remaining)
                        eventFade.Set(eventFade.Value, 0, frames, action.TransitionCurve);
                }
                else if (action.IsPause)
                {
                    if (pauseDepth == 0) pause.Set(pause.Value, 0, frames, action.TransitionCurve);
                    if (pauseDepth < int.MaxValue) pauseDepth++;
                }
                else
                {
                    if (pauseDepth == 0) return ApplyToChildren(action, stop, externallyPaused);
                    pauseDepth = action.MasterResume ? 0 : pauseDepth - 1;
                    if (pauseDepth == 0) pause.Set(pause.Value, 1, frames, action.TransitionCurve);
                    // A global resume may also release a pause previously applied to a child.
                    if (action.MasterResume) ApplyToChildren(action, stop, externallyPaused);
                }
                return true;
            }
            return ApplyToChildren(action, stop, externallyPaused);
        }

        public virtual bool AppliesToSubtree(AudioEventAction action) => Owner.catalog.AppliesTo(action, Route);
        protected virtual bool ApplyToChildren(AudioEventAction action, bool stop, bool externallyPaused) => false;
        public virtual void Refresh(Plan plan, Preparation preparation) => Plan = plan;
        public virtual bool ReadsGroups(uint[] groups, bool state) => Plan.ReadsGroups(groups, state);

        public virtual void CollectBuffers(Dictionary<string, Pcm16SoundBuffer> buffers, HashSet<Plan> visited) =>
            Plan.CollectBuffers(buffers, visited);

        public virtual void CollectPinnedSwitches(HashSet<(uint Id, uint Value, bool Repeated)> pinned) =>
            Plan.CollectPinnedSwitches(pinned);

        protected int Loops()
        {
            if (Model.LoopCount == 0) return 0;
            long variation = Model.LoopCountMinDelta == Model.LoopCountMaxDelta ? Model.LoopCountMinDelta :
                Owner.random.NextInt64(Model.LoopCountMinDelta, (long)Model.LoopCountMaxDelta + 1);
            return (int)Math.Clamp(Model.LoopCount + variation, 1, int.MaxValue);
        }
    }

    private sealed class PcmVoice : Voice
    {
        private readonly Pcm16SoundBuffer pcm;
        private readonly MusicClipLowPass filter = new();
        private float highPass, previousLeft, previousRight, pan;
        private readonly double length;
        private int loops;
        private double cursor;
        private double step;
        private double lowPass;
        private float gain;
        private int revision = -1;
        private long frame;
        private bool finished;

        public PcmVoice(Run run, Plan plan, uint[] route, Properties inherit) : base(run, plan, route, inherit)
        {
            pcm = plan.Pcm!;
            length = pcm.FrameCount;
            loops = Loops();
            UpdateProperties();
        }

        protected override bool ContentFinished => finished;
        protected override bool ContentAdvancing => !finished;
        protected override long ContentRemaining
        {
            get
            {
                if (loops == 0) return long.MaxValue;
                UpdateProperties();
                return (long)Math.Ceiling((length * loops - cursor) / step);
            }
        }

        private Dictionary<uint, double>? lastParameters;
        private void UpdateProperties()
        {
            var parameters = Run.Playback?.Parameters;
            if (revision == Owner.mixRevision && ReferenceEquals(lastParameters, parameters)) return;
            lastParameters = parameters;
            revision = Owner.mixRevision;
            var offsets = Owner.volumes;
            double db = Properties.Db + offsets.At(Owner.catalog, Route);
            double cents = Properties.Cents + offsets.PitchAt(Owner.catalog, Route);
            double filterPercent = Properties.LowPass + offsets.LowPassAt(Owner.catalog, Route);
            double high = Properties.HighPass + offsets.HighPassAt(Owner.catalog, Route);
            double balance = Properties.Pan + Owner.spatial.Pan;
            foreach (var curve in Properties.Curves)
            {
                double input = Owner.renderParameters.TryGetValue(curve.Parameter, out double value)
                    ? value : Owner.catalog.GameParameters.GetValueOrDefault(curve.Parameter);
                double amount = curve.Evaluate(parameters?.GetValueOrDefault(curve.Parameter, input) ?? input);
                if (curve.PropertyId == AudioRtpcCurve.Volume) db += amount;
                else if (curve.PropertyId == AudioRtpcCurve.Pitch) cents += amount;
                else if (curve.PropertyId == AudioRtpcCurve.LowPass) filterPercent += amount;
                else if (curve.PropertyId == AudioRtpcCurve.HighPass) high += amount;
                else if (curve.PropertyId == AudioRtpcCurve.Pan) balance += amount;
            }

            gain = (float)(Math.Pow(10, Math.Clamp(db, -120, 48) / 20) * offsets.MuteGainAt(Owner.catalog, Route));
            step = Owner.spatial.Rate * Math.Pow(2, Math.Clamp(cents, -2400, 2400) / 1200) * pcm.Format.SampleRate / Owner.sampleRate;
            lowPass = Math.Clamp(filterPercent, 0, 100);
            pan = (float)Math.Clamp(balance, -1, 1);
            // One-pole high-pass, logarithmic cutoff from 20 Hz to 16 kHz, zero bypasses it.
            double hz = Math.Min(Owner.sampleRate * .45, 20 * Math.Pow(800, Math.Clamp(high, 0, 100) / 100));
            highPass = high <= 0 ? 0 : (float)(1 - Math.Exp(-2 * Math.PI * hz / Owner.sampleRate));
            if (highPass == 0) previousLeft = previousRight = 0;
        }

        protected override void RenderContent(ref Stereo mix)
        {
            UpdateProperties();
            int index = (int)cursor;
            int next = index + 1 < length ? index + 1 : loops == 1 ? index : 0;
            float fraction = (float)(cursor - index);
            int channels = pcm.Format.ChannelCount;
            var samples = pcm.Samples;
            float left = Sample(samples, index * channels, next * channels, fraction);
            float right = channels == 1 ? left : Sample(samples, index * channels + 1, next * channels + 1, fraction);
            // After bypass, the discontinuous frame index resets the filter's
            // history before the next low-pass coefficient takes effect.
            if (lowPass > 0) filter.Process(ref left, ref right, frame, Owner.sampleRate, lowPass);
            frame++;
            if (highPass > 0)
            {
                previousLeft += highPass * (left - previousLeft);
                previousRight += highPass * (right - previousRight);
                left -= previousLeft;
                right -= previousRight;
            }
            mix.Left += left * gain * Math.Min(1, 1 - pan);
            mix.Right += right * gain * Math.Min(1, 1 + pan);

            cursor += step;
            if (cursor < length) return;
            int periods = (int)(cursor / length);
            if (loops > 0)
            {
                loops -= periods;
                if (loops <= 0)
                {
                    finished = true;
                    return;
                }
            }
            cursor -= periods * length;
        }

        private static float Sample(ReadOnlySpan<short> samples, int index, int next, float fraction) =>
            (samples[index] + (samples[next] - samples[index]) * fraction) / 32768f;
    }

    private sealed class SilenceVoice : Voice
    {
        private long remaining;

        public SilenceVoice(Run run, Plan plan, uint[] route, Properties inherit) : base(run, plan, route, inherit)
        {
            long frames = Owner.Frames(Model.DurationMs + (Model.DurationRangeMs?.Sample(Owner.random) ?? 0));
            int loops = Loops();
            remaining = frames == 0 ? 0 : loops == 0 ? long.MaxValue : frames > long.MaxValue / loops ? long.MaxValue : frames * loops;
        }

        protected override bool ContentFinished => remaining == 0;
        protected override bool ContentAdvancing => remaining != 0;
        protected override long ContentRemaining => remaining;

        protected override void RenderContent(ref Stereo mix)
        {
            if (remaining != long.MaxValue) remaining--;
        }
    }

    private abstract class CompositeVoice(Run run, Plan plan, uint[] route, Properties inherit) : Voice(run, plan, route, inherit)
    {
        protected List<Voice> Voices { get; } = [];
        internal override int VoiceCount
        {
            get
            {
                if (!Advancing || InitialDelay > 0) return 0;
                int count = 0;
                foreach (var voice in Voices) count += voice.VoiceCount;
                return count;
            }
        }

        protected Voice Spawn(Plan child)
        {
            var voice = Run.Create(child, Route, Properties);
            Voices.Add(voice);
            return voice;
        }

        protected override bool ContentAdvancing => Voices.Exists(static voice => voice.Advancing);

        protected override long ContentRemaining
        {
            get
            {
                long remaining = 0;
                foreach (var voice in Voices) remaining = Math.Max(remaining, voice.Remaining);
                return remaining;
            }
        }

        protected override void RenderContent(ref Stereo mix)
        {
            foreach (var voice in Voices) voice.Render(ref mix);
            Voices.RemoveAll(static voice => voice.Finished);
        }

        public override bool AppliesToSubtree(AudioEventAction action)
        {
            if (!base.AppliesToSubtree(action)) return false;
            if (action.Exceptions.Length == 0 && !action.TargetIsBus) return true;
            foreach (var voice in Voices)
                if (!voice.Finished && !voice.AppliesToSubtree(action)) return false;
            return true;
        }

        protected override bool ApplyToChildren(AudioEventAction action, bool stop, bool externallyPaused)
        {
            bool affected = false;
            foreach (var voice in Voices) affected |= voice.Apply(action, stop, externallyPaused);
            Voices.RemoveAll(static voice => voice.Finished);
            return affected;
        }

        public override bool ReadsGroups(uint[] groups, bool state) =>
            base.ReadsGroups(groups, state) || Voices.Exists(voice => voice.ReadsGroups(groups, state));

        public override void CollectBuffers(Dictionary<string, Pcm16SoundBuffer> buffers, HashSet<Plan> visited)
        {
            base.CollectBuffers(buffers, visited);
            foreach (var voice in Voices) voice.CollectBuffers(buffers, visited);
        }

        public override void CollectPinnedSwitches(HashSet<(uint Id, uint Value, bool Repeated)> pinned)
        {
            base.CollectPinnedSwitches(pinned);
            foreach (var voice in Voices) voice.CollectPinnedSwitches(pinned);
        }

        protected void RefreshChild(Voice voice, Plan plan, Preparation preparation)
        {
            foreach (var child in plan.Children)
            {
                if (child.Id != voice.Plan.Id) continue;
                voice.Refresh(child, preparation);
                return;
            }
        }
    }

    private sealed class LayerVoice : CompositeVoice
    {
        public LayerVoice(Run run, Plan plan, uint[] route, Properties inherit) : base(run, plan, route, inherit)
        {
            foreach (var child in plan.Children) Spawn(child);
        }

        protected override bool ContentFinished => Voices.TrueForAll(static voice => voice.Finished);

        public override void Refresh(Plan plan, Preparation preparation)
        {
            base.Refresh(plan, preparation);
            foreach (var voice in Voices) RefreshChild(voice, plan, preparation);
        }
    }

    private sealed class SwitchVoice : CompositeVoice
    {
        private readonly List<Voice> selected = [];

        public SwitchVoice(Run run, Plan plan, uint[] route, Properties inherit) : base(run, plan, route, inherit)
        {
            foreach (var child in plan.Children) selected.Add(Spawn(child));
        }

        protected override bool ContentFinished => !Model.Continuous && Voices.TrueForAll(static voice => voice.Finished);

        protected override long ContentRemaining => Model.Continuous ? long.MaxValue : base.ContentRemaining;

        protected override void RenderContent(ref Stereo mix)
        {
            base.RenderContent(ref mix);
            selected.RemoveAll(static voice => voice.Finished);
        }

        protected override bool ApplyToChildren(AudioEventAction action, bool stop, bool externallyPaused)
        {
            bool affected = base.ApplyToChildren(action, stop, externallyPaused);
            selected.RemoveAll(static voice => voice.Finished);
            return affected;
        }

        public override void Refresh(Plan plan, Preparation preparation)
        {
            if (!Model.Continuous)
                plan = preparation.Fixed(Plan);
            bool changed = plan.Selected != Plan.Selected;
            base.Refresh(plan, preparation);
            if (!changed)
            {
                foreach (var voice in selected) RefreshChild(voice, plan, preparation);
                return;
            }

            for (int index = selected.Count - 1; index >= 0; index--)
            {
                var voice = selected[index];
                var transition = TransitionFor(voice.Plan.Id);
                if (transition?.ContinueAcrossSwitch == true && plan.Children.Any(child => child.Id == voice.Plan.Id))
                {
                    RefreshChild(voice, plan, preparation);
                    continue;
                }

                int mode = transition?.Mode ?? 1;
                if (mode == 1)
                    voice.Overlap(voice.OverlapGain, 0, Owner.Frames(transition?.FadeOutMs ?? 0), 4);
                else if (mode != 0)
                    throw new NotSupportedException($"Switch container {Plan.Id} uses behavior {mode} for child {voice.Plan.Id}.");
                selected.RemoveAt(index);
            }

            foreach (var child in plan.Children)
            {
                var transition = TransitionFor(child.Id);
                if (transition?.FirstOnly == true || selected.Exists(voice => voice.Plan.Id == child.Id)) continue;
                var voice = Spawn(child);
                long fade = Owner.Frames(transition?.FadeInMs ?? 0);
                if (fade > 0) voice.Overlap(0, 1, fade, 4);
                selected.Add(voice);
            }
            Voices.RemoveAll(static voice => voice.Finished);
        }

        private AudioSwitchTransition? TransitionFor(uint id) =>
            Array.Find(Model.SwitchTransitions, transition => transition.Child == id);
    }

    private sealed class PlaylistVoice : CompositeVoice
    {
        private readonly PlayOrder? order;
        private long selections;
        private Voice? current;
        private long cadence;
        private long gap;
        private long transition;
        private long played;

        public PlaylistVoice(Run run, Plan plan, uint[] route, Properties inherit) : base(run, plan, route, inherit)
        {
            if (plan.StepItem is null) order = Owner.Order(plan.Id, plan.Model);
            if (plan.Children.Length == 0) return;
            int loops = Loops();
            selections = !Model.Continuous ? 1 : loops == 0 ? long.MaxValue : (long)loops * plan.Children.Length;
            Next();
        }

        protected override bool ContentFinished => selections == 0 && Voices.TrueForAll(static voice => voice.Finished);

        protected override bool ContentAdvancing => base.ContentAdvancing || (selections != 0 && current is null);

        protected override long ContentRemaining => selections == 0 ? base.ContentRemaining : long.MaxValue;

        private PlaylistTransition Mode => Model.Continuous ? (PlaylistTransition)Model.TransitionMode : PlaylistTransition.Disabled;

        private Voice Next()
        {
            if (selections != long.MaxValue) selections--;
            int index = order?.Select(Model, Owner.random) ?? 0;
            current = Spawn(Plan.Children[index]);
            played = 0;
            var mode = Mode;
            if (selections > 0 && (mode is PlaylistTransition.CrossfadeAmplitude or PlaylistTransition.CrossfadePower
                or PlaylistTransition.Delay or PlaylistTransition.TriggerRate))
            {
                transition = Owner.Frames(Model.TransitionTimeMs + (Model.TransitionTimeRangeMs?.Sample(Owner.random) ?? 0));
                if (mode == PlaylistTransition.TriggerRate) cadence = transition + current.InitialDelay;
            }
            return current;
        }

        protected override bool ApplyToChildren(AudioEventAction action, bool stop, bool externallyPaused)
        {
            bool affected = base.ApplyToChildren(action, stop, externallyPaused);
            if (stop && current is { Stopped: true })
            {
                selections = 0;
                if (current.Finished) current = null;
            }
            return affected;
        }

        protected override void RenderContent(ref Stereo mix)
        {
            var mode = Mode;
            if (mode == PlaylistTransition.TriggerRate)
            {
                // A zero trigger interval allows simultaneous onsets. Bound the
                // work per sample for an infinite list with a zero interval.
                for (int triggers = 0; selections > 0 && cadence == 0 && triggers < Plan.Children.Length; triggers++)
                    Next();
                if (cadence > 0) cadence--;
            }
            else if (gap > 0)
            {
                gap--;
            }
            else
            {
                // Sample-accurate children are already decoded. Select the next
                // voice on the first output frame after the previous one finishes.
                // A zero-duration item cannot consume a sample. Bound the work for an
                // infinitely repeating list containing only zero-duration items.
                for (int skipped = 0; selections > 0 && (current is null || current.Finished) && skipped < Plan.Children.Length; skipped++)
                {
                    Next();
                    if (mode == PlaylistTransition.Delay && current!.Finished && transition > 0)
                    {
                        gap = transition - 1;
                        break;
                    }
                }

                // GuideEnterPeg requests 1500 ms fades for 750 and 1333 ms
                // clips. Never crossfade a clip on its first sample, or
                // start another overlap while its predecessor is playing.
                // Measuring actual played frames also follows pitch changes.
                if (selections > 0 && (mode is PlaylistTransition.CrossfadeAmplitude or PlaylistTransition.CrossfadePower) &&
                    transition > 0 && Voices.Count == 1 &&
                    current is { Finished: false, Stopped: false, InitialDelay: 0, Remaining: > 0 and var length } outgoing &&
                    length <= transition && length <= played)
                {
                    bool equalPower = mode == PlaylistTransition.CrossfadePower;
                    outgoing.Overlap(outgoing.OverlapGain, 0, length, equalPower ? 7 : 4);
                    Next().Overlap(0, 1, length, equalPower ? 1 : 4);
                }
            }

            if (current is { InitialDelay: 0, Advancing: true }) played++;
            base.RenderContent(ref mix);
            if (current is not { Finished: true } ended) return;
            current = null;
            if (ended.Stopped)
            {
                selections = 0;
                return;
            }
            if (mode == PlaylistTransition.Delay) gap = transition;
        }

        public override void Refresh(Plan plan, Preparation preparation)
        {
            base.Refresh(plan, preparation);
            foreach (var voice in Voices) RefreshChild(voice, plan, preparation);
        }
    }

    private sealed class PlayOrder(int count)
    {
        private int next;
        private int step = 1;
        private readonly bool[] shuffled = new bool[count];
        private readonly Queue<int> recent = new();
        private int shuffledCount;

        public int Select(AudioNode node, Random random)
        {
            if (node.Kind == "sequence")
            {
                int selected = next;
                if (count > 1)
                {
                    if (node.Reverse && (next == count - 1 || next == 0 && step < 0)) step = -step;
                    next = (next + step) % count;
                }
                return selected;
            }

            long weight = 0;
            int available = 0;
            bool respectRecent = true;
            CountChoices();
            if (available == 0)
            {
                respectRecent = false;
                CountChoices();
            }

            bool uniform = weight == 0;
            long target = random.NextInt64(uniform ? available : weight);
            int choice = 0;
            for (int i = 0; i < count; i++)
            {
                if (!Eligible(i)) continue;
                target -= uniform ? 1 : node.Items[i].Weight;
                if (target >= 0) continue;
                choice = i;
                break;
            }

            if (node.Shuffle)
            {
                shuffled[choice] = true;
                if (++shuffledCount == count)
                {
                    Array.Clear(shuffled, 0, shuffled.Length);
                    shuffledCount = 0;
                }
            }

            recent.Enqueue(choice);
            while (recent.Count > Math.Min(node.AvoidRepeat, count - 1)) recent.Dequeue();
            return choice;

            bool Eligible(int index) => (!node.Shuffle || !shuffled[index]) && (!respectRecent || !recent.Contains(index));

            void CountChoices()
            {
                for (int i = 0; i < count; i++)
                {
                    if (!Eligible(i)) continue;
                    available++;
                    weight += node.Items[i].Weight;
                }
            }
        }
    }
}
