#nullable enable
using WindEngine.Audio.Devices;
using System.Text.Json;
using WindEngine.Audio.Interactive;
using WindEngine;
using WindEngine.Resources;

internal static class MusicTriggerScopeChecks
{
    private const ulong LeftObject = 101, RightObject = 102, PegObject = 103;
    private const uint Trigger = 200;
    private const uint LeftProgram = 301, RightProgram = 302;
    private const uint LeftStinger = 401, RightStinger = 402;
    private const int SampleRate = 48000, FramesPerMs = SampleRate / 1000;
    private const int StingerMs = 4, LeftRepeatMs = 30, RightRepeatMs = 50;
    private const short LeftSample = 3000, RightSample = 7000;

    internal static void Run()
    {
        CheckImmediateScope();
        CheckDelayedGlobalAfterUnregister();
        CheckDelayedObjectWhileRegistered();
        CheckDelayedObjectAfterUnregister();
        CheckRepeatAndStop();
        Console.WriteLine("Music trigger scope checks passed.");
    }

    private static void CheckImmediateScope()
    {
        using var test = new Playback();
        Require(!test.Player.Play("object trigger", PegObject), "A peg has no local music listener.");
        test.Expect(1, 0, 0, "Object trigger on a peg");
        Require(test.Player.Play("global trigger", PegObject), "A peg may dispatch a global trigger.");
        test.Expect(StingerMs, LeftSample, RightSample, "Global trigger on a peg");
    }

    private static void CheckDelayedGlobalAfterUnregister()
    {
        using var test = new Playback();
        Require(test.Player.Play("delayed global trigger", PegObject), "Global trigger was queued.");
        test.Update(9);
        test.Expect(9, 0, 0, "Global trigger before 10 ms");
        Require(test.Player.UnregisterGameObject(PegObject), "The posting peg was unregistered.");
        test.Expect(1, 0, 0, "Unregister does not fire the queued global trigger early");
        test.Update(1);
        test.Expect(StingerMs, LeftSample, RightSample, "Queued global trigger survives unregister");
    }

    private static void CheckDelayedObjectAfterUnregister()
    {
        using var test = new Playback();
        Require(test.Player.Play("delayed object trigger", LeftObject), "Object trigger was queued.");
        test.Update(9);
        test.Expect(9, 0, 0, "Object trigger before 10 ms");
        Require(test.Player.UnregisterGameObject(LeftObject), "The posting listener was unregistered.");
        test.Expect(1, 0, 0, "Unregister does not fire the queued object trigger early");
        test.Update(1);
        test.Expect(StingerMs, 0, 0, "Queued object trigger cannot reach a surviving listener");
        Require(test.Player.Play("global trigger", PegObject), "The other listener is still active.");
        test.Expect(StingerMs, 0, RightSample, "Surviving listener accepts a fresh global trigger");
    }

    private static void CheckDelayedObjectWhileRegistered()
    {
        using var test = new Playback();
        Require(test.Player.Play("delayed object trigger", RightObject), "Object trigger was queued.");
        test.Update(9);
        test.Expect(10, 0, 0, "Object trigger waits for its scheduled update");
        test.Update(1);
        test.Expect(StingerMs, 0, RightSample, "Queued object trigger selects its registered listener");
    }

    private static void CheckRepeatAndStop()
    {
        using var test = new Playback();
        Require(test.Player.Play("object trigger", LeftObject), "Object trigger reached its own program.");
        test.Expect(StingerMs, LeftSample, 0, "Object trigger selects the posting listener");

        Require(test.Player.Play("global trigger", PegObject), "Only the right program is ready to repeat.");
        test.Expect(StingerMs, 0, RightSample, "Left repeat timer does not block the right listener");

        Require(!test.Player.Play("global trigger", PegObject), "Both programs are within their own repeat windows.");
        test.Expect(LeftRepeatMs - 2 * StingerMs, 0, 0, "No stinger repeats early");

        Require(test.Player.Play("global trigger", PegObject), "The left repeat accepts its exact boundary.");
        test.Expect(StingerMs, LeftSample, 0, "The right program keeps its later deadline");
        Require(test.Player.Play("stop program", LeftObject), "The left program stopped.");

        test.Expect(RightRepeatMs - LeftRepeatMs, 0, 0, "No phrase plays before the right repeat deadline");
        Require(test.Player.Play("global trigger", PegObject), "The right program remains available after left stops.");
        test.Expect(StingerMs, 0, RightSample, "Only the surviving program starts a stinger");
        Require(!test.Player.Play("object trigger", LeftObject), "A stopped listener has no binding to schedule.");
        Require(test.Player.Play("stop program", RightObject), "The right program stopped.");
        Require(!test.Player.Play("global trigger", PegObject), "No listener has a playing music program.");
        test.Expect(StingerMs, 0, 0, "Stopped programs stay silent");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Playback : IDisposable
    {
        private readonly ResourceManager resources = new();
        private readonly ProbeDevice device = new();
        internal AudioEventPlayer Player { get; }

        internal Playback()
        {
            var catalog = new AudioEventCatalog { Version = 1 };
            var files = new Dictionary<string, byte[]>();
            AddProgram(LeftProgram, LeftStinger, LeftRepeatMs);
            AddProgram(RightProgram, RightStinger, RightRepeatMs);
            AddStinger(LeftStinger, LeftSample, 0);
            AddStinger(RightStinger, 0, RightSample);
            AddEvent("left backing", new() { Kind = "play", Target = LeftProgram });
            AddEvent("right backing", new() { Kind = "play", Target = RightProgram });
            AddEvent("object trigger", new() { Kind = "trigger", Target = Trigger, Scope = "gameObject" });
            AddEvent("global trigger", new() { Kind = "trigger", Target = Trigger, Scope = "global" });
            AddEvent("delayed object trigger", new() { Kind = "trigger", Target = Trigger, Scope = "gameObject", DelayMs = 10 });
            AddEvent("delayed global trigger", new() { Kind = "trigger", Target = Trigger, Scope = "global", DelayMs = 10 });
            AddEvent("stop program", new() { Kind = "stopAll", Scope = "gameObject" });
            files["events.json"] = JsonSerializer.SerializeToUtf8Bytes(catalog, AudioEventJsonContext.Default.AudioEventCatalog);
            Player = AudioEventPlayer.Load(resources, path => new MemoryStream(files[path]), "events.json", randomSeed: 13,
                musicDevice: device);
            Require(Player.RegisterGameObject(LeftObject) && Player.RegisterGameObject(RightObject) &&
                Player.RegisterGameObject(PegObject), "All synthetic game objects were registered.");
            Require(Player.Play("left backing", LeftObject) && Player.Play("right backing", RightObject),
                "The two silent music backings started on their own objects.");

            void AddProgram(uint id, uint stinger, int repeatMs)
            {
                catalog.Nodes.Add(id, new AudioNode
                {
                    Kind = "musicSegment", ExitMs = 1000, DurationMs = 1000,
                    Stingers = [new(Trigger, stinger, 0, 0, repeatMs, false)]
                });
            }

            void AddStinger(uint id, short left, short right)
            {
                uint track = id + 1000;
                string file = $"tone-{id}.wav";
                files.Add(file, Wave(left, right));
                catalog.Media.Add(file, file);
                catalog.Nodes.Add(id, new AudioNode
                {
                    Kind = "musicSegment", ExitMs = StingerMs, DurationMs = StingerMs, Children = [track]
                });
                catalog.Nodes.Add(track, new AudioNode
                {
                    Kind = "musicTrack", Subtracks = 1,
                    Clips = [new() { Media = file, SourceDurationMs = StingerMs }]
                });
            }

            void AddEvent(string name, AudioEventAction action)
            {
                uint id = AudioEventPlayer.EventId(name);
                catalog.Names.Add(name, id);
                catalog.Events.Add(id, [action]);
            }
        }

        internal void Update(int milliseconds) => Player.Update(TimeSpan.FromMilliseconds(milliseconds));

        internal void Expect(int milliseconds, short left, short right, string description)
        {
            float[] mix = device.Read(milliseconds * FramesPerMs);
            for (int sample = 0; sample < mix.Length; sample += 2)
            {
                float actualLeft = mix[sample] * 32768, actualRight = mix[sample + 1] * 32768;
                if (!(Math.Abs(actualLeft - left) < .02f && Math.Abs(actualRight - right) < .02f))
                    throw new InvalidOperationException($"{description}, frame {sample / 2}: expected PCM ({left}, {right}), got ({actualLeft}, {actualRight}).");
            }
        }

        public void Dispose()
        {
            Player.Dispose();
            resources.Dispose();
        }

        private static byte[] Wave(short left, short right)
        {
            const int frames = StingerMs * FramesPerMs;
            const short channels = 2, frameBytes = channels * sizeof(short);
            using var memory = new MemoryStream();
            using var wave = new BinaryWriter(memory);
            wave.Write("RIFF"u8);
            wave.Write(36 + frames * frameBytes);
            wave.Write("WAVEfmt "u8);
            wave.Write(16);
            wave.Write((short)1);
            wave.Write(channels);
            wave.Write(SampleRate);
            wave.Write(SampleRate * frameBytes);
            wave.Write(frameBytes);
            wave.Write((short)16);
            wave.Write("data"u8);
            wave.Write(frames * frameBytes);
            for (int i = 0; i < frames; i++)
            {
                wave.Write(left);
                wave.Write(right);
            }
            return memory.ToArray();
        }
    }

    private sealed class ProbeDevice : IAudioDevice
    {
        private readonly HashSet<IPcmSource> musicSources = [];
        public AudioFormat MixFormat => new(SampleRate, 2);

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music) musicSources.Add(source);
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music) musicSources.Remove(source);
        }

        public void WithAudioLock(AudioBus bus, Action action) => action();
        public bool TryWithAudioLock(AudioBus bus, Action action) { action(); return true; }
        public void DiscardBufferedAudio(AudioBus bus) { }
        public void PumpAudio() { }

        internal float[] Read(int frames)
        {
            foreach (var music in musicSources.OfType<MusicPlayback>()) MusicStreamingChecks.Wait(music);
            var pcm = new float[frames * 2];
            foreach (var source in musicSources)
                if (source.IsActive) source.MixInto(pcm, frames);
            return pcm;
        }
    }
}
