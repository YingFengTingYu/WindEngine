using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using System.Collections.Concurrent;
using System.Text.Json;
using WindEngine;
using WindEngine.Resources;

namespace WindEngine.Audio.Interactive;

/// <summary>Runs a prepared event catalog on the application's resource and audio thread.</summary>
public sealed partial class AudioEventPlayer : IDisposable
{
    private readonly ResourceManager resources;
    private readonly AudioPackage? package;
    private readonly AudioEventCatalog catalog;
    private readonly Dictionary<string, uint> names;
    private readonly ILookup<uint, ParameterSwitchBinding> parameterSwitches;
    private readonly Dictionary<uint, uint> states = new();
    private readonly Dictionary<uint, PlaylistPosition> playlists = new();
    private readonly Dictionary<uint, bool> soundGraphNodes = [];
    private readonly SortedList<(TimeSpan Time, long Order), ScheduledAudioAction> scheduled = new();
    private readonly List<PausedResumeAction> pausedResumes = [];
    private readonly ConcurrentQueue<MusicPlayback.EntryNotification> musicEntries = new();
    private readonly List<PlayingSound> sounds = [];
    private readonly Random random;
    private readonly Random propertyRandom;
    private MusicPlayback? music;
    private SoundGraphPlayback? soundGraph;
    private Func<SoundGraphPlayback>? createSoundGraph;
    private Func<MusicPlayback>? createMusic;
    private MusicOverride? musicOverride;
    private bool gameMusicPaused;
    private TimeSpan clock;
    private long nextOrder;
    private bool disposed;

    private AudioEventPlayer(ResourceManager resources, AudioPackage? package, AudioEventCatalog catalog, int? randomSeed)
    {
        this.resources = resources;
        this.package = package;
        this.catalog = catalog;
        names = new(catalog.Names, StringComparer.OrdinalIgnoreCase);
        parameterSwitches = catalog.ParameterSwitches.ToLookup(binding => binding.Parameter);
        knownParameters = catalog.GameParameters.Keys
            .Concat(catalog.ParameterSwitches.Select(binding => binding.Parameter))
            .Concat(catalog.Nodes.Values.SelectMany(node => node.RtpcCurves).Select(curve => curve.Parameter))
            .Concat(catalog.Events.Values.SelectMany(actions => actions)
                .Where(action => action.Kind is "setParameter" or "resetParameter").Select(action => action.Target))
            .ToHashSet();
        foreach (var binding in catalog.ParameterSwitches)
        {
            if (catalog.GameParameters.TryGetValue(binding.Parameter, out float initial))
                basicObject.Switches[binding.Group] = binding.SwitchAt(initial);
        }
        random = randomSeed is int seed ? new Random(seed) : new Random();
        propertyRandom = randomSeed is int propertySeed ? new Random(unchecked(propertySeed + 1)) : new Random();
    }

    public static AudioEventPlayer Load(ResourceManager resources, Func<string, Stream> open,
        string manifestPath = "audio/events.json", int? randomSeed = null, IAudioDevice? musicDevice = null,
        string? mediaDirectory = null)
    {
        BclCompat.ThrowIfNull(resources);
        BclCompat.ThrowIfNull(open);
        using var stream = open(manifestPath);
        var catalog = JsonSerializer.Deserialize(stream, AudioEventJsonContext.Default.AudioEventCatalog)
            ?? throw new InvalidDataException("Missing audio catalog.");
        catalog.Validate();
        int separator = manifestPath.LastIndexOf('/');
        string directory = mediaDirectory ?? manifestPath[..(separator + 1)];
        var package = new AudioPackage(catalog.Media, open, directory);
        var player = new AudioEventPlayer(resources, package, catalog, randomSeed);
        resources.Mount(package);
        try
        {
            if (musicDevice is not null)
            {
                player.createSoundGraph = () => new SoundGraphPlayback(catalog, musicDevice, open, directory, randomSeed, player.soundGraph);
                player.soundGraph = player.createSoundGraph();
                player.basicObject.Graph = player.soundGraph;
                player.soundGraph.SetParameters(player.CurrentParameters());
            }
            if (musicDevice is not null &&
                catalog.Nodes.Values.Any(node => node.Kind is "musicSegment" or "musicPlaylist" or "musicSwitch"))
            {
                player.createMusic = () => new MusicPlayback(catalog, musicDevice, open, directory, randomSeed, player.musicEntries);
                player.music = player.createMusic();
                player.basicObject.Music = player.music;
            }

            return player;
        }
        catch (Exception error)
        {
            throw DisposalBatch.Preserve(error, player.Dispose);
        }
    }

    public static uint EventId(string name) => AudioEventNames.Hash(name);

    public bool Play(string eventName) => Play(ResolveEvent(eventName), BasicGameObjectId);

    public bool Play(uint eventId) => Play(eventId, BasicGameObjectId);

    public bool Play(string eventName, ulong gameObjectId) => Play(ResolveEvent(eventName), gameObjectId);

    public bool Play(uint eventId, ulong gameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (draining) return false;
        if (catalog.Policies.ContainsKey(eventId)) return Post(eventId, gameObjectId) != null;
        ReleaseFinished();
        return PostEvent(eventId, musicVoice: false, GetObject(gameObjectId));
    }

    public bool PlayMusicVoice(string eventName)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (draining) return false;
        ReleaseFinished();
        return PostEvent(ResolveEvent(eventName), musicVoice: true, basicObject);
    }

    /// <summary>Posts an event and delivers its music programs' mixed segment Entry Cues in Update.</summary>
    public bool PlayMusicWithEntryCallback(string eventName, ulong gameObjectId, Action callback)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        BclCompat.ThrowIfNull(callback);
        if (draining) return false;
        ReleaseFinished();
        return PostEvent(ResolveEvent(eventName), musicVoice: false, GetObject(gameObjectId), callback);
    }

    private uint ResolveEvent(string name) => AudioEventNames.Resolve(names, name);

    public void SetSwitch(uint groupId, uint valueId) => SetSwitch(groupId, valueId, BasicGameObjectId);

    public void SetSwitch(uint groupId, uint valueId, ulong gameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        SetObjectSwitch(GetObject(gameObjectId), groupId, valueId);
    }

    private void SetObjectSwitch(AudioObjectPlayback scope, uint groupId, uint valueId)
    {
        if (scope.Switches.TryGetValue(groupId, out uint previous) && valueId == previous) return;
        scope.Switches[groupId] = valueId;
        RefreshObject(scope, [groupId], state: false);
    }

    public void SetState(uint groupId, uint valueId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (states.TryGetValue(groupId, out uint previous) && valueId == previous) return;
        states[groupId] = valueId;
        foreach (var scope in AllObjects()) RefreshObject(scope, [groupId], state: true);
    }

    public void SetMusicPaused(bool paused)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        gameMusicPaused = paused;
        PauseGameObjects();
    }

    /// <summary>Pauses the game music in place and opens an independent event playback scope.</summary>
    public MusicOverride BeginMusicOverride()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (draining) throw new InvalidOperationException("The bank is draining.");
        if (musicOverride is not null) throw new InvalidOperationException("A music override is already active.");
        var context = CreateScope();
        foreach (var pair in basicObject.Switches) context.Switches[pair.Key] = pair.Value;
        musicOverride = new MusicOverride(this, context);
        ApplyVolumeActions();
        PauseGameObjects();
        return musicOverride;
    }

    private void EndMusicOverride(MusicOverride scope)
    {
        if (!ReferenceEquals(musicOverride, scope)) return;
        musicOverride = null;
        try
        {
            ReleaseObject(scope.Scope);
        }
        finally
        {
            PauseGameObjects();
        }
    }

    private void RefreshObject(AudioObjectPlayback scope, ReadOnlySpan<uint> groups, bool state)
    {
        scope.Music?.Refresh(scope.Switches, states, groups, state);
        scope.Graph?.Refresh(scope.Switches, states, groups, state);
    }

    public void Update(TimeSpan elapsed)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        foreach (var follower in followers) follower.RefreshSpatial();
        if (disposed) return;
        ApplyOutputLevels();
        ReleaseFinished();
        TimeSpan end = clock + elapsed;
        while (scheduled.Count > 0 && scheduled.Keys[0].Time <= end)
        {
            var due = scheduled.Keys[0];
            var post = scheduled.Values[0];
            scheduled.RemoveAt(0);
            if (!post.Scope.Active && !post.Action.IsGlobal) continue;
            clock = due.Time;
            AdvancePlaybackPauses();
            AdvancePlaybackFades();
            AdvanceParameters();
            AdvanceVolumeActions();
            try { Execute(post.Action, post.MusicVoice, post.Scope, post.EntryCallback); }
            catch (Exception error) when (post.Action.Playback != null)
            {
                var failed = post.Action.Playback;
                failed.Notify(AudioNotificationKind.PreparationFailed);
                throw DisposalBatch.Preserve(error, () => Stop(failed, 0));
            }
        }
        clock = end;
        if (catalog.Bank?.HasOwnerScores == true)
            foreach (var scope in AllObjects()) scope.Music?.PumpOwner();
        AdvanceTrack();
        AdvancePlaybackPauses();
        AdvancePlaybackFades();
        AdvanceParameters();
        AdvanceVolumeActions();
        while (musicEntries.TryDequeue(out var entry)) entry.Deliver();
        CollectEvents();
        while (notifications.TryDequeue(out var notification)) Notification?.Invoke(notification);
        TryDrain();
    }

    public void StopAll()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        scheduled.Clear();
        pausedResumes.Clear();
        parked.Clear();
        lastPosted.Clear();
        while (events.Count > 0) Finish(events[^1], AudioNotificationKind.Stopped);
        var cleanup = new DisposalBatch();
        cleanup.Run(StopMusic);
        cleanup.Dispose(musicOverride);
        foreach (var scope in GameObjects())
        {
            cleanup.Run(() => scope.Music?.Stop(null));
            cleanup.Run(() => StopSounds(scope));
        }
        musicEntries.Clear();
        cleanup.ThrowIfFailed("Some audio events could not stop cleanly.");
    }

    public void Dispose()
    {
        if (disposed) return;
        var cleanup = new DisposalBatch();
        cleanup.Run(StopAll);
        foreach (var scope in GameObjects()) cleanup.Run(() => ReleaseObject(scope));
        registeredObjects.Clear();
        music = null;
        soundGraph = null;
        createMusic = null;
        createSoundGraph = null;
        service?.DetachPlayer(this, TickAttached);
        voicePool?.Detach(catalog.BusLimits);
        if (lifetime != null) cleanup.Run(lifetime.Cancel);
        cleanup.Dispose(lifetime);
        if (package != null) cleanup.Run(() => resources.Unmount(package.Name));
        cleanup.Dispose(bankLease);
        bankLease = null;
        disposed = true;
        cleanup.ThrowIfFailed("Audio event bundle cleanup failed.");
    }

    private bool PostEvent(uint id, bool musicVoice, AudioObjectPlayback scope, Action? entryCallback = null,
        PlayingEvent? playback = null)
    {
        if (!catalog.Events.TryGetValue(id, out var actions)) return false;
        if (scope.Music == null && createMusic != null || scope.Graph == null && createSoundGraph != null)
        {
            bool effects = false, score = false;
            foreach (var action in actions)
            {
                if (action.Kind == "event") { effects = score = true; break; }
                if (action.Kind != "play") continue;
                if (IsSoundGraph(action.Target)) effects = true;
                else
                {
                    score = true;
                    if (catalog.Nodes[action.Target].Kind is "layer" or "switch" or "sequence" or "random") effects = true;
                }
            }
            EnsureOutputs(scope, effects, score);
        }
        using var musicBatch = scope.Music?.BeginStartBatch();
        using var soundBatch = scope.Graph?.BeginStartBatch();
        bool handled = false;
        foreach (var definition in actions)
        {
            var action = playback == null ? definition : definition with { Playback = playback };
            uint delay = action.DelayRangeMs?.Sample(action.DelayMs, propertyRandom) ?? action.DelayMs;
            if (delay == 0)
            {
                handled |= Execute(action, musicVoice, scope, entryCallback);
            }
            else
            {
                var post = new ScheduledAudioAction(action, musicVoice, scope, entryCallback, nextOrder++);
                scheduled.Add((clock + TimeSpan.FromMilliseconds(delay), post.Order), post);
                handled = true;
            }
        }
        // Publish before the audio thread can render the first sample of this batch.
        if (handled && playback is { Started: false })
        {
            playback.Started = true;
            playback.Notify(AudioNotificationKind.Started);
        }
        return handled;
    }

    private bool Execute(AudioEventAction action, bool musicVoice, AudioObjectPlayback scope, Action? entryCallback)
    {
        switch (action.Kind)
        {
            case "play":
                return PlayNode(action.Target, new List<uint>(), 0, 0, musicVoice, scope, ResolveTransition(action), entryCallback);
            case "event":
                return PostEvent(action.Target, musicVoice, scope, entryCallback, action.Playback);
            case "trigger":
                bool triggered = false;
                foreach (var listener in action.IsGlobal ? AllObjects() : Enumerable.Repeat(scope, 1))
                    triggered |= listener.Music?.Trigger(action.Target) ?? false;
                return triggered;
            case "setParameter":
            case "resetParameter":
                return ExecuteParameterAction(action, scope);
            case "setVolume":
            case "resetVolume":
            case "resetVolumeAll":
                SetEventProperty(action, scope, EventProperty.Volume);
                return true;
            case "setPitch":
            case "resetPitch":
            case "resetPitchAll":
                SetEventProperty(action, scope, EventProperty.Pitch);
                return true;
            case "setLowPass":
            case "resetLowPass":
            case "resetLowPassAll":
                SetEventProperty(action, scope, EventProperty.LowPass);
                return true;
            case "mute":
            case "unmute":
                SetEventMute(action, scope);
                return true;
            case "switch":
                SetObjectSwitch(scope, action.Group, action.Target);
                return true;
            case "state":
                SetState(action.Group, action.Target);
                return true;
            case "stop":
            case "stopAll":
                return ApplyPlaybackControl(ResolveTransition(action), scope, stop: true);
            case "pause":
            case "pauseAll":
            case "resume":
            case "resumeAll":
                return ApplyPlaybackControl(action, scope, stop: false);
            default:
                return false;
        }
    }

    private bool ApplyPlaybackControl(AudioEventAction action, AudioObjectPlayback scope, bool stop)
    {
        bool handled = action.IncludePendingResume && action.IsPause && PausePendingResumes(action, scope);
        if (stop && action.Only == null) handled |= StopPendingPlays(action, scope);
        if (action.IsResume && action.Only == null) handled |= RestartPendingResumes(action, scope);
        foreach (var target in action.IsGlobal ? AllObjects() : Enumerable.Repeat(scope, 1))
        {
            handled |= stop
                ? ApplyPlaybackStop(action, target) | (target.Music?.ApplyPlaybackStop(action) ?? false) |
                  (target.Graph?.ApplyPlaybackStop(action) ?? false)
                : ApplyPlaybackPause(action, target) | (target.Music?.ApplyPlaybackPause(action) ?? false) |
                  (target.Graph?.ApplyPlaybackPause(action) ?? false);
        }
        return handled;
    }

    private bool StopPendingPlays(AudioEventAction action, AudioObjectPlayback scope)
    {
        // A delayed Play already belongs to its target and game object. A
        // matching Stop must remove it before it can construct a future voice.
        // Preserve delayed property/trigger/resume actions and their ordering.
        int before = scheduled.Count;
        for (int i = before - 1; i >= 0; --i)
        {
            var item = scheduled.Values[i];
            if (item.Action.Kind == "play" && (action.IsGlobal || ReferenceEquals(scope, item.Scope)) &&
                catalog.AppliesTo(action, [item.Action.Target])) scheduled.RemoveAt(i);
        }
        int removed = parked.RemoveAll(item => item.Post.Action.Kind == "play" &&
            (action.IsGlobal || ReferenceEquals(scope, item.Post.Scope)) && catalog.AppliesTo(action, [item.Post.Action.Target]));
        return removed != 0 || before != scheduled.Count;
    }

    private bool PausePendingResumes(AudioEventAction action, AudioObjectPlayback scope)
    {
        bool handled = false;
        foreach (var paused in pausedResumes)
        {
            if (!MatchesPendingResume(action, scope, paused.Post)) continue;
            if (paused.Depth < int.MaxValue) paused.Depth++;
            handled = true;
        }
        for (int i = scheduled.Count - 1; i >= 0; --i)
        {
            var post = scheduled.Values[i];
            if (!MatchesPendingResume(action, scope, post)) continue;
            var due = scheduled.Keys[i];
            scheduled.RemoveAt(i);
            pausedResumes.Add(new(post, due.Time - clock));
            handled = true;
        }
        return handled;
    }

    private bool RestartPendingResumes(AudioEventAction action, AudioObjectPlayback scope)
    {
        bool handled = false;
        for (int i = pausedResumes.Count - 1; i >= 0; i--)
        {
            var paused = pausedResumes[i];
            if (!MatchesPendingResume(action, scope, paused.Post)) continue;
            handled = true;
            if (!action.MasterResume && --paused.Depth != 0) continue;
            scheduled.Add((clock + paused.DelayLeft, paused.Post.Order), paused.Post);
            pausedResumes.RemoveAt(i);
        }
        return handled;
    }

    private bool MatchesPendingResume(AudioEventAction action, AudioObjectPlayback scope, ScheduledAudioAction post) =>
        post.Action.IsResume && (action.IsGlobal || ReferenceEquals(scope, post.Scope)) &&
        catalog.AppliesTo(action, [post.Action.Target]);

    private AudioEventAction ResolveTransition(AudioEventAction action) => action.TransitionRangeMs is { } range
        ? action with { TransitionMs = range.Sample(action.TransitionMs, propertyRandom), TransitionRangeMs = null }
        : action;

    private bool PlayNode(uint id, List<uint> route, double decibels, double cents, bool musicVoice, AudioObjectPlayback scope,
        AudioEventAction playAction, Action? entryCallback)
    {
        AudioNode node = catalog.Nodes[id];
        if (!scope.Active) return false;
        if (IsSoundGraph(id) &&
            scope.Graph is { } graph)
            return graph.Start(id, route.ToArray(), decibels, cents, scope.Switches, states, playAction, musicVoice);
        route.Add(id);
        decibels += node.VolumeDb + (node.VolumeRangeDb?.Sample(propertyRandom) ?? 0);
        cents += node.PitchCents + (node.PitchRangeCents?.Sample(propertyRandom) ?? 0);
        try
        {
            switch (node.Kind)
            {
                case "sound":
                    return PlaySound(node.Media, route, decibels, cents, musicVoice, scope, playAction);
                case "sequence":
                case "random":
                    if (node.Items.Length == 0) return false;
                    int index = SelectItem(id, node);
                    return PlayNode(node.Items[index].Id, route, decibels, cents, musicVoice, scope, playAction, entryCallback);
                case "switch":
                    var values = node.State ? states : scope.Switches;
                    uint value = values.GetValueOrDefault(node.Group, node.Default);
                    var selected = Array.Find(node.Cases, item => item.Value == value)
                        ?? Array.Find(node.Cases, item => item.Value == node.Default);
                    return selected is not null && PlayChildren(selected.Children, route, decibels, cents, musicVoice, scope,
                        playAction, entryCallback);
                case "layer":
                    return PlayChildren(node.Children, route, decibels, cents, musicVoice, scope, playAction, entryCallback);
                case "musicSegment":
                case "musicPlaylist":
                case "musicSwitch":
                    return scope.Music?.Start(id, route.ToArray(), decibels - node.VolumeDb, scope.Switches, states,
                        playAction, entryCallback) ?? false;
                default:
                    return false;
            }
        }
        finally
        {
            route.RemoveAt(route.Count - 1);
        }
    }

    private bool IsSoundGraph(uint id)
    {
        if (soundGraphNodes.TryGetValue(id, out bool supported)) return supported;
        var node = catalog.Nodes[id];
        supported = node.Kind switch
        {
            "sound" or "silent" => true,
            "sequence" or "random" => node.Items.All(item => IsSoundGraph(item.Id)),
            "switch" => node.Cases.All(item => item.Children.All(IsSoundGraph)),
            "layer" => node.Children.All(IsSoundGraph),
            _ => false
        };
        soundGraphNodes.Add(id, supported);
        return supported;
    }

    private bool PlayChildren(uint[] children, List<uint> route, double decibels, double cents, bool musicVoice,
        AudioObjectPlayback scope, AudioEventAction playAction, Action? entryCallback)
    {
        bool played = false;
        foreach (uint child in children) played |= PlayNode(child, route, decibels, cents, musicVoice, scope, playAction, entryCallback);
        return played;
    }

    private int SelectItem(uint id, AudioNode node)
    {
        if (node.Reset) playlists.Remove(id);
        if (!playlists.TryGetValue(id, out var position))
        {
            position = new PlaylistPosition();
            playlists.Add(id, position);
        }
        int count = node.Items.Length;
        if (node.Kind == "sequence")
        {
            int index = position.Next;
            if (count > 1)
            {
                if (node.Reverse && (index == count - 1 || index == 0 && position.Step < 0))
                    position.Step = -position.Step;

                position.Next = (index + position.Step) % count;
            }
            return index;
        }

        var choices = Enumerable.Range(0, count)
            .Where(i => (!node.Shuffle || !position.Shuffled.Contains(i)) && !position.Recent.Contains(i))
            .ToArray();
        if (choices.Length == 0)
        {
            choices = Enumerable.Range(0, count).Where(i => !node.Shuffle || !position.Shuffled.Contains(i)).ToArray();
        }
        long total = choices.Sum(i => (long)node.Items[i].Weight);
        int selected = choices[0];
        if (total == 0)
        {
            selected = choices[random.Next(choices.Length)];
        }
        else
        {
            long value = random.NextInt64(total);
            foreach (int i in choices)
            {
                value -= node.Items[i].Weight;
                if (value >= 0) continue;
                selected = i;
                break;
            }
        }
        if (node.Shuffle)
        {
            position.Shuffled.Add(selected);
            if (position.Shuffled.Count == count) position.Shuffled.Clear();
        }
        position.Recent.Enqueue(selected);
        while (position.Recent.Count > Math.Min(node.AvoidRepeat, count - 1)) position.Recent.Dequeue();
        return selected;
    }

    private bool PlaySound(string media, List<uint> route, double decibels, double cents, bool musicVoice, AudioObjectPlayback scope,
        AudioEventAction playAction)
    {
        var lease = resources.Get<SoundClip>(new ResourceId(package!.Name, media)).Load();
        SoundInstance? voice = null;
        bool retained = false;
        try
        {
            voice = lease.Value.CreateReusableInstance();
            voice.Priority = playAction.Playback?.Policy.Priority ?? 0;
            var sound = new PlayingSound(voice, lease, route.AsEnumerable().Reverse().ToArray(), decibels, cents, musicVoice, scope,
                route.SelectMany(id => catalog.Nodes[id].RtpcCurves).ToArray()) { Playback = playAction.Playback };
            if (playAction.TransitionMs > 0)
            {
                sound.EventGain = 0;
                sound.EventFade = new(0, 1, clock.Ticks, playAction.TransitionMs * TimeSpan.TicksPerMillisecond, playAction.TransitionCurve);
            }
            ApplyVoiceProperties(sound);
            if (!voice.Play(looping: false)) return false;
            sounds.Add(sound);
            retained = true;
            return true;
        }
        finally
        {
            if (!retained)
            {
                try { voice?.Release(); }
                finally { lease.Dispose(); }
            }
        }
    }

    private void ReleaseFinished()
    {
        for (int i = sounds.Count - 1; i >= 0; i--)
        {
            var voice = sounds[i].Voice;
            if (!voice.IsPaused && !voice.IsPlaying()) ReleaseSound(i);
        }
    }

    private bool ApplyPlaybackPause(AudioEventAction action, AudioObjectPlayback scope)
    {
        bool affected = false;
        foreach (var sound in sounds)
        {
            if (action.Only != null && action.Only != sound.Playback) continue;
            if (!ReferenceEquals(sound.Scope, scope) || !catalog.AppliesTo(action, sound.Route)) continue;
            if (action.IsPause)
            {
                if (sound.PauseDepth == 0)
                {
                    if (!sound.Voice.IsPlaying()) continue;
                    SetSoundPauseGain(sound, 0, action);
                }
                if (sound.PauseDepth < int.MaxValue) sound.PauseDepth++;
                affected = true;
            }
            else if (sound.PauseDepth > 0)
            {
                sound.PauseDepth = action.MasterResume ? 0 : sound.PauseDepth - 1;
                if (sound.PauseDepth == 0)
                {
                    sound.Voice.Resume();
                    SetSoundPauseGain(sound, 1, action);
                }
                affected = true;
            }
        }
        return affected;
    }

    private void SetSoundPauseGain(PlayingSound sound, double target, AudioEventAction action)
    {
        if (action.TransitionMs > 0 && sound.PauseGain != target)
        {
            sound.PauseRamp = new(sound.PauseGain, target, clock.Ticks,
                action.TransitionMs * TimeSpan.TicksPerMillisecond, action.TransitionCurve);
            return;
        }
        sound.PauseRamp = null;
        WriteSoundPauseGain(sound, target);
        if (target == 0) sound.Voice.Pause();
    }

    private void AdvancePlaybackPauses()
    {
        foreach (var sound in sounds)
        {
            if (sound.PauseRamp is not { } ramp) continue;
            if (!ramp.IsComplete(clock.Ticks))
            {
                WriteSoundPauseGain(sound, ramp.At(clock.Ticks));
                continue;
            }
            sound.PauseRamp = null;
            WriteSoundPauseGain(sound, ramp.To);
            if (ramp.To == 0) sound.Voice.Pause();
        }
    }

    private void WriteSoundPauseGain(PlayingSound sound, double value)
    {
        sound.PauseGain = value;
        ApplyVoiceProperties(sound);
    }

    private bool ApplyPlaybackStop(AudioEventAction action, AudioObjectPlayback scope)
    {
        bool handled = false;
        var cleanup = new DisposalBatch();
        for (int i = sounds.Count - 1; i >= 0; i--)
        {
            var sound = sounds[i];
            if (action.Only != null && action.Only != sound.Playback) continue;
            if (!ReferenceEquals(sound.Scope, scope) || !catalog.AppliesTo(action, sound.Route)) continue;
            handled = true;
            if (action.TransitionMs == 0 || sound.Voice.IsPaused)
            {
                int index = i;
                cleanup.Run(() => ReleaseSound(index));
                continue;
            }
            long duration = action.TransitionMs * TimeSpan.TicksPerMillisecond;
            if (sound.EventFade is { To: 0 } fade && fade.Start + fade.Duration <= clock.Ticks + duration) continue;
            sound.EventFade = new(sound.EventGain, 0, clock.Ticks, duration, action.TransitionCurve);
        }
        cleanup.ThrowIfFailed("Some sound leases could not release cleanly.");
        return handled;
    }

    private void AdvancePlaybackFades()
    {
        for (int i = sounds.Count - 1; i >= 0; i--)
        {
            var sound = sounds[i];
            if (sound.EventFade is not { } fade) continue;
            if (fade.IsComplete(clock.Ticks))
            {
                if (fade.To == 0)
                {
                    ReleaseSound(i);
                    continue;
                }
                sound.EventFade = null;
                sound.EventGain = fade.To;
            }
            else sound.EventGain = fade.At(clock.Ticks);
            ApplyVoiceProperties(sound);
        }
    }

    private void StopSounds(AudioObjectPlayback scope)
    {
        var cleanup = new DisposalBatch();
        cleanup.Run(() => scope.Graph?.StopAll());
        for (int i = sounds.Count - 1; i >= 0; i--)
        {
            var sound = sounds[i];
            if (!ReferenceEquals(sound.Scope, scope)) continue;
            int index = i;
            cleanup.Run(() => ReleaseSound(index));
        }
        cleanup.ThrowIfFailed("Some sound leases could not release cleanly.");
    }

    private void ReleaseSound(int index)
    {
        var sound = sounds[index];
        sounds.RemoveAt(index);
        try
        {
            sound.Voice.Release();
        }
        finally
        {
            sound.Lease.Dispose();
        }
    }

    private sealed record PlayingSound(SoundInstance Voice, ResourceLease<SoundClip> Lease, uint[] Route,
        double Decibels, double Cents, bool MusicVoice, AudioObjectPlayback Scope, AudioRtpcCurve[] Curves)
    {
        public int PauseDepth;
        public PlayingEvent? Playback;
        public double PauseGain = 1;
        public AudioPlaybackRamp? PauseRamp;
        public double EventGain = 1;
        public AudioPlaybackRamp? EventFade;
    }

    private sealed record ScheduledAudioAction(AudioEventAction Action, bool MusicVoice, AudioObjectPlayback Scope,
        Action? EntryCallback, long Order);

    private sealed record PausedResumeAction(ScheduledAudioAction Post, TimeSpan DelayLeft)
    {
        public int Depth = 1;
    }

    /// <summary>A music program and associated voices that can be stopped without changing game music.</summary>
    public sealed class MusicOverride : IDisposable
    {
        private AudioEventPlayer? owner;
        internal AudioObjectPlayback Scope { get; }
        internal MusicPlayback? Playback => Scope.Music;
        internal SoundGraphPlayback? SoundPlayback => Scope.Graph;

        internal MusicOverride(AudioEventPlayer owner, AudioObjectPlayback scope)
        {
            this.owner = owner;
            Scope = scope;
        }

        public bool Play(string eventName)
        {
            var player = owner ?? throw new ObjectDisposedException(nameof(MusicOverride));
            if (player.draining) return false;
            player.ReleaseFinished();
            return player.PostEvent(player.ResolveEvent(eventName), musicVoice: true, Scope);
        }

        public void Dispose()
        {
            var player = owner;
            owner = null;
            player?.EndMusicOverride(this);
        }
    }

    private sealed class PlaylistPosition
    {
        public int Next;
        public int Step = 1;
        public HashSet<int> Shuffled { get; } = [];
        public Queue<int> Recent { get; } = new();
    }

    private sealed class AudioPackage : IResourcePackage
    {
        private readonly Func<string, Stream> open;

        internal AudioPackage(Dictionary<string, string> entries, Func<string, Stream> open, string directory)
        {
            this.open = open;
            List<ResourceDescriptor> descriptors = [];
            foreach (var (id, path) in entries)
            {
                bool supported = path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase);
                if (Path.IsPathRooted(path) || path.Contains('\\') || path.Contains(':') ||
                    !supported ||
                    path.Split('/').Any(part => part is "" or "." or ".."))
                {
                    throw new InvalidDataException($"Invalid prepared audio path '{path}' in audio catalog.");
                }
                descriptors.Add(new ResourceDescriptor(new ResourceId(Name, id), "wind.sound", 1, "events", directory + path));
            }
            Descriptors = descriptors.AsReadOnly();
        }

        public string Name { get; } = "audio-" + Guid.NewGuid().ToString("N");
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; }

        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained)
        {
            using var stream = open(descriptor.Path);
            return ResourcePayload.ReadFrom(stream);
        }

        public void Dispose() { }
    }
}
