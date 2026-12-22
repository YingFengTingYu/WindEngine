#nullable enable
using WindEngine.Audio.Devices;
using System.Text.Json;
using WindEngine.Audio.Interactive;
using WindEngine;
using WindEngine.Resources;

internal static class AudioParameterScopeChecks
{
    private const uint Parameter = 201;
    private const ulong LeftObject = 101, RightObject = 102;
    private const int SampleRate = 48000;
    private const short ToneSample = 8192;
    private const double DefaultAttenuation = 12;

    internal static void Run()
    {
        CheckGlobalAndLocalValues();
        CheckRampsAndReset();
        CheckDelayedActions();
        Console.WriteLine("Audio parameter scope checks passed.");
    }

    private static void CheckGlobalAndLocalValues()
    {
        using var test = new Playback();
        test.Expect(12, 12, "Both registered objects inherit the authored parameter default");
        test.Post("global six", LeftObject);
        test.Expect(6, 6, "A global event set from one object affects both inherited values");
        test.Post("local eighteen", LeftObject);
        test.Expect(18, 6, "A local event changes only its posting object's active voice");
        test.Post("global ten", RightObject);
        test.Expect(18, 10, "A new global value leaves the fixed left override intact");

        test.Post("local plus four", LeftObject);
        test.Expect(22, 10, "Local relative sets add to the posting object's existing override");
        test.Post("local plus four", RightObject);
        test.Expect(22, 14, "Local relative sets work from a currently inherited global value");
        test.Post("global reset", LeftObject);
        test.Expect(22, 14, "Global reset preserves both local overrides");
        test.Post("local reset", RightObject);
        test.Expect(22, 12, "Local reset follows the authored default restored by the global reset");
        test.Post("global six", RightObject);
        test.Expect(22, 6, "An immediate local reset releases ownership for future global changes");
    }

    private static void CheckRampsAndReset()
    {
        using var test = new Playback();
        test.Post("local eighteen", LeftObject);
        test.Post("local ramp to two", LeftObject);
        test.Post("global ramp to eight", LeftObject);
        test.Expect(18, 12, "Concurrent 500 ms local and global ramps start at their own effective values");
        test.Advance(125);
        test.Expect(14, 11, "The local ramp advances separately from the global ramp");
        Require(test.Player.SetGameParameter(Parameter, 9), "Manual global set is accepted");
        test.Expect(14, 9, "Manual global set cancels its own ramp while leaving the local ramp in progress");
        test.Advance(125);
        test.Expect(10, 9, "Only the local ramp continues after the manual global set");
        Require(test.Player.SetGameParameter(Parameter, 16, LeftObject), "Manual local set is accepted");
        test.Advance(500);
        test.Expect(16, 9, "Manual local set cancels its own pending ramp");

        test.Post("local ramp to two", LeftObject);
        test.Advance(125);
        test.Expect(12.5, 9, "A second local ramp has an interpolated effective value");
        test.Post("local plus four", LeftObject);
        test.Advance(500);
        test.Expect(16.5, 9, "An immediate relative action interrupts a local ramp from its effective value");

        test.Post("local ramp reset", LeftObject);
        test.Advance(250);
        test.Expect(12.75, 9, "Local reset ramps toward the currently inherited global value over 500 ms");
        test.Post("global six", RightObject);
        test.Advance(250);
        test.Expect(6, 6, "Completing local reset adopts the latest global value and clears the override");
        test.Post("global ten", RightObject);
        test.Expect(10, 10, "A completed local reset keeps following subsequent global changes");
    }

    private static void CheckDelayedActions()
    {
        using var test = new Playback();
        test.Post("delayed local", RightObject);
        test.Advance(99);
        test.Expect(12, 12, "The local action waits for its exact 100 ms deadline");
        test.Advance(1);
        test.Expect(12, 24, "A due local action reaches its original live object");
        test.Post("local reset", RightObject);

        test.Post("delayed local", LeftObject);
        test.Post("delayed global", LeftObject);
        test.Advance(99);
        Require(test.Player.UnregisterGameObject(LeftObject), "The posting object is unregistered before both actions are due");
        test.Expect(null, 12, "Unregistering the source silences only its own registered voice");
        Require(test.Player.RegisterGameObject(LeftObject), "The same ID can be registered for a fresh object");
        test.Post("left tone", LeftObject);
        test.Advance(1);
        test.Expect(12, 12, "A due local action from the retired object does not reach a reused ID");
        test.Advance(99);
        test.Expect(12, 12, "The later global action has not fired early");
        test.Advance(1);
        test.Expect(7, 7, "A due global action survives origin unregister and updates live objects");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Playback : IDisposable
    {
        private readonly ResourceManager resources = new();
        private readonly Mixer device = new();
        internal AudioEventPlayer Player { get; }

        internal Playback()
        {
            var catalog = new AudioEventCatalog { Version = 1, GameParameters = { [Parameter] = (float)DefaultAttenuation } };
            var sharedCurve = new AudioRtpcCurve(Parameter, AudioRtpcCurve.Volume, 0, [new(0, 0, 4), new(40, -40, 4)]);
            catalog.Media.Add("left", "left.wav");
            catalog.Media.Add("right", "right.wav");
            catalog.Nodes.Add(1, new AudioNode { Kind = "sound", Media = "left", LoopCount = 0, RtpcCurves = [sharedCurve] });
            catalog.Nodes.Add(2, new AudioNode { Kind = "sound", Media = "right", LoopCount = 0, RtpcCurves = [sharedCurve] });
            Add("left tone", new AudioEventAction { Kind = "play", Target = 1 });
            Add("right tone", new AudioEventAction { Kind = "play", Target = 2 });
            Add("global six", Set(6, "global"));
            Add("global ten", Set(10, "global"));
            Add("local eighteen", Set(18, "gameObject"));
            Add("local plus four", Set(4, "gameObject") with { Relative = true });
            Add("global reset", Reset("global"));
            Add("local reset", Reset("gameObject"));
            Add("local ramp to two", Set(2, "gameObject") with { TransitionMs = 500 });
            Add("global ramp to eight", Set(8, "global") with { TransitionMs = 500 });
            Add("local ramp reset", Reset("gameObject") with { TransitionMs = 500 });
            Add("delayed local", Set(24, "gameObject") with { DelayMs = 100 });
            Add("delayed global", Set(7, "global") with { DelayMs = 200 });

            var files = new Dictionary<string, byte[]>
            {
                ["events.json"] = JsonSerializer.SerializeToUtf8Bytes(catalog, AudioEventJsonContext.Default.AudioEventCatalog),
                ["left.wav"] = Tone(left: ToneSample, right: 0),
                ["right.wav"] = Tone(left: 0, right: ToneSample)
            };
            Player = AudioEventPlayer.Load(resources, path => new MemoryStream(files[path]), "events.json", musicDevice: device);
            Require(Player.RegisterGameObject(LeftObject) && Player.RegisterGameObject(RightObject), "Both probe objects register");
            Post("left tone", LeftObject);
            Post("right tone", RightObject);

            void Add(string name, AudioEventAction action)
            {
                uint id = AudioEventPlayer.EventId(name);
                catalog.Names.Add(name, id);
                catalog.Events.Add(id, [action]);
            }
        }

        private static AudioEventAction Set(double value, string scope) =>
            new() { Kind = "setParameter", Target = Parameter, ParameterValue = value, Scope = scope };

        private static AudioEventAction Reset(string scope) =>
            new() { Kind = "resetParameter", Target = Parameter, Scope = scope };

        internal void Post(string name, ulong id) => Require(Player.Play(name, id), $"The '{name}' event was accepted");
        internal void Advance(int milliseconds) => Player.Update(TimeSpan.FromMilliseconds(milliseconds));

        internal void Expect(double? leftDb, double? rightDb, string message)
        {
            var (left, right) = device.ReadFrame();
            double expectedLeft = Expected(leftDb), expectedRight = Expected(rightDb);
            Require(Math.Abs(left - expectedLeft) < .03 && Math.Abs(right - expectedRight) < .03,
                $"{message}. Expected PCM ({expectedLeft:F3}, {expectedRight:F3}), got ({left:F3}, {right:F3}).");

            static double Expected(double? attenuation) => attenuation is double db ? ToneSample * Math.Pow(10, -db / 20) : 0;
        }

        public void Dispose()
        {
            Player.Dispose();
            resources.Dispose();
        }

        private static byte[] Tone(short left, short right)
        {
            const int channels = 2, frames = 32, bytesPerFrame = channels * sizeof(short);
            using var memory = new MemoryStream();
            using var wave = new BinaryWriter(memory);
            wave.Write("RIFF"u8);
            wave.Write(36 + frames * bytesPerFrame);
            wave.Write("WAVEfmt "u8);
            wave.Write(16);
            wave.Write((short)1);
            wave.Write((short)channels);
            wave.Write(SampleRate);
            wave.Write(SampleRate * bytesPerFrame);
            wave.Write((short)bytesPerFrame);
            wave.Write((short)16);
            wave.Write("data"u8);
            wave.Write(frames * bytesPerFrame);
            for (int i = 0; i < frames; i++)
            {
                wave.Write(left);
                wave.Write(right);
            }
            return memory.ToArray();
        }
    }

    private sealed class Mixer : IAudioDevice
    {
        private readonly HashSet<IPcmSource> sources = [];
        public AudioFormat MixFormat => new(SampleRate, 2);
        public void RegisterSource(IPcmSource source, AudioBus bus) => sources.Add(source);
        public void UnregisterSource(IPcmSource source, AudioBus bus) => sources.Remove(source);
        public void WithAudioLock(AudioBus bus, Action action) => action();
        public bool TryWithAudioLock(AudioBus bus, Action action) { action(); return true; }
        public void DiscardBufferedAudio(AudioBus bus) { }
        public void PumpAudio() { }

        internal (double Left, double Right) ReadFrame()
        {
            var stereo = new float[2];
            foreach (var source in sources)
                if (source.IsActive) source.MixInto(stereo, 1);
            return (stereo[0] * 32768, stereo[1] * 32768);
        }
    }
}
