#nullable enable
using WindEngine.Audio.Devices;
using System.Text.Json;
using WindEngine.Audio.Interactive;
using WindEngine;
using WindEngine.Resources;

internal static class MusicEntryChecks
{
    private const int FramesPerMs = 48;
    private const uint BranchGroup = 100;

    internal static void Run()
    {
        CheckPreEntryPauseAndLoop();
        CheckBridgeAndSameTime();
        CheckEmptyAndSilentSegments();
        CheckDelayedAndBatchedEvents();
        CheckStopReplacementAndObjectIsolation();
        Console.WriteLine("Music entry checks passed.");
    }

    private static void CheckPreEntryPauseAndLoop()
    {
        using var test = new Playback();
        int entries = 0;
        int updateThread = Environment.CurrentManagedThreadId;
        test.Play("loop", () =>
        {
            Require(Environment.CurrentManagedThreadId == updateThread, "Entry callbacks run on the Update thread.");
            entries++;
        });
        ExpectSample(test.Device.Read(FramesPerMs), 0, 1000);
        test.Update();
        Require(entries == 0, "Initial pre-entry PCM plays without an Entry Cue.");

        test.Player.SetMusicPaused(true);
        ExpectSample(test.Device.Read(FramesPerMs), 0, 0);
        test.Update();
        Require(entries == 0, "A paused source does not advance to the pending Entry Cue.");

        test.Player.SetMusicPaused(false);
        int discards = test.Device.Discards;
        var entry = Task.Run(() => test.Device.Read(1)).GetAwaiter().GetResult();
        ExpectSample(entry, 0, 1000);
        Require(entries == 0, "Mixing the Entry Cue frame queues the callback without calling it.");
        test.Update();
        Require(entries == 1, "The callback is delivered when Update follows the exact cue frame.");

        int period = 2 * FramesPerMs;
        ExpectSample(test.Device.Read(period - 1), period - 2, 2000);
        test.Update();
        Require(entries == 1, "The next segment's pre-entry overlap does not notify early.");
        test.Device.Read(2 * period + 1);
        test.Update();
        Require(entries == 4, "Each natural loop crossing produces one notification, even in one mix block.");
        test.Update();
        Require(entries == 4 && test.Device.Discards == discards, "Cue delivery is consumed once without discarding PCM.");
    }

    private static void CheckBridgeAndSameTime()
    {
        using var test = new Playback();
        int entries = 0;
        test.Play("branch", () => entries++);
        test.Device.Read(1);
        test.Update();
        Require(entries == 1, "A start at the Entry Cue reports on the first frame.");

        test.Player.SetSwitch(BranchGroup, 1);
        ExpectSample(test.Device.Read(2 * FramesPerMs - 1), FramesPerMs - 1, 4000);
        test.Update();
        Require(entries == 1, "Mixing the transition's pre-entry does not report the bridge cue.");
        ExpectSample(test.Device.Read(1), 0, 3000);
        test.Update();
        Require(entries == 2, "The bridge reports when it becomes current at its Entry Cue.");

        ExpectSample(test.Device.Read(2 * FramesPerMs - 1), FramesPerMs - 1, 5000);
        test.Update();
        Require(entries == 2, "The destination's pre-entry does not report its cue.");
        ExpectSample(test.Device.Read(1), 0, 2000);
        test.Update();
        Require(entries == 3, "The destination reports on its exact Entry Cue after the bridge.");

        test.Player.SetSwitch(BranchGroup, 0);
        test.Play("branch", () => entries++);
        test.Device.Read(FramesPerMs);
        test.Update();
        Require(entries == 4, "The restarted source reports its Entry Cue once.");
        test.Player.SetSwitch(BranchGroup, 2);
        ExpectSample(test.Device.Read(1), 0, 4000);
        test.Update();
        Require(entries == 4, "A Same Time jump past the destination's Entry Cue does not report one.");
    }

    private static void CheckEmptyAndSilentSegments()
    {
        using var test = new Playback();
        int entries = 0;
        test.Play("emptyPlaylist", () => entries++);
        test.Device.Read(FramesPerMs);
        test.Update();
        Require(entries == 0, "An empty playlist has no Entry Cue.");

        test.Play("emptyBranch", () => entries++);
        test.Device.Read(FramesPerMs);
        test.Update();
        Require(entries == 0, "An empty decision branch has no Entry Cue.");
        test.Player.SetSwitch(BranchGroup, 1);
        ExpectSample(test.Device.Read(1), 0, 0);
        test.Update();
        Require(entries == 1, "A real timed segment still reaches its Entry Cue when it has no tracks.");
    }

    private static void CheckDelayedAndBatchedEvents()
    {
        using var test = new Playback();
        int entries = 0;
        test.Play("delayed", () => entries++);
        test.Update(4);
        ExpectSample(test.Device.Read(1), 0, 0);
        test.Update(1);
        ExpectSample(test.Device.Read(1), 0, 1000);
        Require(entries == 0, "A delayed program queues its callback without invoking it while mixing.");
        test.Update();
        Require(entries == 1, "Callback context survives a delayed nested event and a delayed play action.");

        test.Play("batch", () => entries++);
        test.Device.Read(1);
        test.Update();
        Require(entries == 3, "All roots started in the same event batch can deliver their own Entry Cues.");
    }

    private static void CheckStopReplacementAndObjectIsolation()
    {
        using var test = new Playback();
        const ulong firstObject = 1, secondObject = 2;
        int first = 0, second = 0;
        test.Player.RegisterGameObject(firstObject);
        test.Player.RegisterGameObject(secondObject);
        test.Play("instant", () => first++, firstObject);
        test.Play("instant", () => second++, secondObject);
        test.Device.Read(1);
        Require(test.Player.Play("instant", firstObject), "An ordinary post replaces the program on the same object.");
        test.Device.Read(1);
        test.Update();
        Require(first == 0 && second == 1, "Replacement discards the old callback and leaves the other object's callback intact.");

        test.Play("instant", () => first++, firstObject);
        test.Device.Read(1);
        Require(test.Player.Play("stop", firstObject), "The targeted stop reaches the playing program.");
        test.Update();
        Require(first == 0, "A stopped program loses its queued notification even during its fade.");

        test.Play("instant", () => first++, firstObject);
        test.Device.Read(2 * FramesPerMs + 1);
        test.Update();
        Require(first == 1, "A naturally completed program can deliver its queued notification.");

        test.Play("instant", () => first++, firstObject);
        test.Device.Read(1);
        test.Player.UnregisterGameObject(firstObject);
        test.Player.RegisterGameObject(firstObject);
        test.Play("instant", () => first += 10, firstObject);
        test.Device.Read(1);
        test.Update();
        Require(first == 11, "Reusing an object ID after disposal delivers only the new playback's callback.");

        test.Play("instant", () => first++, firstObject);
        test.Device.Read(2 * FramesPerMs + 1);
        test.Player.StopAll();
        test.Update();
        Require(first == 11, "StopAll clears even a queued entry from a program that just finished.");
    }

    private static void ExpectSample(float[] samples, int frame, short expected)
    {
        float actual = samples[2 * frame] * 32768;
        Require(Math.Abs(actual - expected) < .02f, $"Expected PCM {expected} at frame {frame}, got {actual}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Playback : IDisposable
    {
        private readonly ResourceManager resources = new();
        internal ProbeDevice Device { get; } = new();
        internal AudioEventPlayer Player { get; }

        internal Playback()
        {
            var catalog = new AudioEventCatalog { Version = 1 };
            var files = new Dictionary<string, byte[]>();
            Segment(11, 1000, 1, 3);
            Segment(21, 2000, 1, 5);
            Segment(22, 4000, 1, 5);
            Segment(23, 3000, 1, 3);
            catalog.Nodes[31] = new AudioNode { Kind = "musicSegment", ExitMs = 2, DurationMs = 2 };
            catalog.Nodes[10] = new AudioNode
            {
                Kind = "musicPlaylist", Playlist = new MusicPlaylistItem { Id = 10, Segment = 11, Loop = 0 },
                Rules = [new() { Sources = [uint.MaxValue], Destinations = [uint.MaxValue], PlayPreEntry = true }]
            };
            catalog.Nodes[20] = new AudioNode
            {
                Kind = "musicSwitch",
                Decision = Decision(new() { Key = 0, Target = 11 }, new() { Key = 1, Target = 21 }, new() { Key = 2, Target = 22 }),
                Rules =
                [
                    new() { Sources = [11], Destinations = [21], Segment = 23, PlayPreEntry = true, SegmentPreEntry = true },
                    new() { Sources = [11], Destinations = [22], Sync = 0, Entry = MusicEntryMode.SameTime }
                ]
            };
            catalog.Nodes[30] = new AudioNode
            {
                Kind = "musicPlaylist", Playlist = new MusicPlaylistItem { Id = 30, Empty = true }
            };
            catalog.Nodes[32] = new AudioNode
            {
                Kind = "musicSwitch", Decision = Decision(new MusicDecisionItem { Key = 1, Target = 31 })
            };
            catalog.Nodes[40] = new AudioNode { Kind = "layer", Children = [11] };
            Event("loop", PlayAction(10));
            Event("branch", PlayAction(20));
            Event("emptyPlaylist", PlayAction(30));
            Event("emptyBranch", PlayAction(32));
            Event("instant", PlayAction(11));
            Event("stop", new AudioEventAction { Kind = "stop", Target = 11, TransitionMs = 1 });
            uint nested = Event("nested", PlayAction(40) with { DelayMs = 3 });
            Event("delayed", new AudioEventAction { Kind = "event", Target = nested, DelayMs = 2 });
            Event("batch", PlayAction(11), PlayAction(31));
            files.Add("events.json", JsonSerializer.SerializeToUtf8Bytes(catalog, AudioEventJsonContext.Default.AudioEventCatalog));
            Player = AudioEventPlayer.Load(resources, path => new MemoryStream(files[path]), "events.json", randomSeed: 0,
                musicDevice: Device);

            void Segment(uint id, short pcm, int entry, int exit)
            {
                uint track = id + 1000;
                string name = $"tone-{id}.wav";
                catalog.Media.Add(name, name);
                files.Add(name, Tone(pcm, exit * FramesPerMs));
                catalog.Nodes[id] = new AudioNode { Kind = "musicSegment", EntryMs = entry, ExitMs = exit, DurationMs = exit,
                    Children = [track] };
                catalog.Nodes[track] = new AudioNode { Kind = "musicTrack", Subtracks = 1,
                    Clips = [new MusicClip { Media = name, SourceDurationMs = exit }] };
            }

            uint Event(string name, params AudioEventAction[] actions)
            {
                uint id = AudioEventPlayer.EventId(name);
                catalog.Names.Add(name, id);
                catalog.Events.Add(id, actions);
                return id;
            }
        }

        private static MusicDecision Decision(params MusicDecisionItem[] branches) => new()
        {
            Groups = [new(BranchGroup, false, null)], Tree = new MusicDecisionItem { Children = branches }
        };

        private static AudioEventAction PlayAction(uint target) => new() { Kind = "play", Target = target };

        internal void Play(string name, Action callback, ulong objectId = AudioEventPlayer.BasicGameObjectId) =>
            Require(Player.PlayMusicWithEntryCallback(name, objectId, callback), $"The {name} event was accepted.");

        internal void Update(int milliseconds = 0) => Player.Update(TimeSpan.FromMilliseconds(milliseconds));

        public void Dispose()
        {
            Player.Dispose();
            resources.Dispose();
        }

        private static byte[] Tone(short pcm, int frames)
        {
            using var memory = new MemoryStream();
            using var wave = new BinaryWriter(memory);
            wave.Write("RIFF"u8);
            wave.Write(36 + 2 * frames);
            wave.Write("WAVEfmt "u8);
            wave.Write(16);
            wave.Write((short)1);
            wave.Write((short)1);
            wave.Write(48000);
            wave.Write(96000);
            wave.Write((short)2);
            wave.Write((short)16);
            wave.Write("data"u8);
            wave.Write(2 * frames);
            for (int i = 0; i < frames; i++) wave.Write(pcm);
            return memory.ToArray();
        }
    }

    private sealed class ProbeDevice : IAudioDevice
    {
        private readonly object musicLock = new();
        private readonly HashSet<IPcmSource> sources = [];
        public AudioFormat MixFormat => new(48000, 2);
        internal int Discards { get; private set; }

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music) sources.Add(source);
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music) sources.Remove(source);
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            lock (musicLock) action();
        }

        public bool TryWithAudioLock(AudioBus bus, Action action) { WithAudioLock(bus, action); return true; }
        public void DiscardBufferedAudio(AudioBus bus) { if (bus == AudioBus.Music) Discards++; }
        public void PumpAudio() { }

        internal float[] Read(int frames)
        {
            foreach (var music in sources.OfType<MusicPlayback>()) MusicStreamingChecks.Wait(music);
            var pcm = new float[2 * frames];
            lock (musicLock)
            {
                foreach (var source in sources)
                    if (source.IsActive) source.MixInto(pcm, frames);
            }
            return pcm;
        }
    }
}
