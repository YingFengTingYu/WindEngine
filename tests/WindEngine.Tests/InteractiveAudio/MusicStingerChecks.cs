#nullable enable
using WindEngine.Audio.Devices;
using WindEngine.Audio.Interactive;
using WindEngine;
using MusicPlayback = WindEngine.Audio.Interactive.MusicPlayback;

internal static class MusicStingerChecks
{
    private const uint MasterGroup = 50;
    private const uint Beat = 201, Inherited = 202, CustomCue = 203, NoLookahead = 204, WithLead = 205, Grid = 206, Bar = 207;
    private const int FramesPerMillisecond = 48;

    internal static void Run()
    {
        CheckBeatAndRepeat();
        CheckRouteAndSwitch();
        CheckCueLookahead();
        CheckPreEntryAndTail();
        CheckGridAndBar();
        Console.WriteLine("Music stinger checks passed.");
    }

    private static void CheckBeatAndRepeat()
    {
        using var test = new Playback();
        Require(!test.Music.Trigger(Beat), "A trigger needs a playing music context");
        test.Start();
        test.Read(20);
        Require(test.Music.Trigger(Beat) && !test.Music.Trigger(Beat), "The queued beat holds the repeating stinger's slot");
        var mix = test.Read(81);
        Expect(mix, 79, 1000);
        Expect(mix, 80, 4000);
        Require(!test.Music.Trigger(Beat), "The repeat delay starts at the synchronized entry");
        test.Read(299);
        Require(test.Music.Trigger(Beat) && !test.Music.Trigger(Beat), "The exact repeat boundary accepts one trigger");
        Expect(test.Read(1), 0, 4000);
    }

    private static void CheckRouteAndSwitch()
    {
        using var test = new Playback();
        test.Start();
        Require(test.Music.Trigger(Inherited), "The active segment inherits the root binding");
        Expect(test.Read(80), 0, 5000);
        Require(test.Music.Trigger(Beat), "Queue the old branch's beat before a state switch");
        test.SwitchBranch();
        var newBranch = test.Read(21);
        Expect(newBranch, 0, 1500);
        Expect(newBranch, 20, 1500);
        Require(test.Music.Trigger(Inherited), "The new branch selects its own playlist binding");
        Expect(test.Read(1), 0, 6500);
        Require(!test.Music.Trigger(NoLookahead), "A zero-segment binding suppresses the inherited stinger");
        test.Music.Stop(null);
        Expect(test.Read(1), 0, 0);
    }

    private static void CheckCueLookahead()
    {
        using var test = new Playback();
        test.Start();
        test.Read(560);
        Require(!test.Music.Trigger(NoLookahead), "A missed cue does not defer without lookahead");
        Require(test.Music.Trigger(CustomCue), "A missed cue can schedule in the upcoming playlist segment");
        var mix = test.Read(116);
        Expect(mix, 39, 1000);
        Expect(mix, 40, 2000);
        Expect(mix, 114, 2000);
        Expect(mix, 115, 6000);
    }

    private static void CheckPreEntryAndTail()
    {
        using var test = new Playback();
        test.Start();
        test.Read(90);
        Require(test.Music.Trigger(WithLead), "The timed stinger can wait one more beat for its pre-entry");
        var mix = test.Read(171);
        Expect(mix, 89, 1000);
        Expect(mix, 90, 7000);
        Expect(mix, 110, 7000);
        Expect(mix, 169, 7000);
        Expect(mix, 170, 1000);
    }

    private static void CheckGridAndBar()
    {
        using var test = new Playback();
        test.Start();
        test.Read(30);
        Require(test.Music.Trigger(Grid) && test.Music.Trigger(Bar), "Grid and bar scheduling both accept a trigger");
        var mix = test.Read(171);
        Expect(mix, 19, 1000);
        Expect(mix, 20, 5000);
        Expect(mix, 169, 1000);
        Expect(mix, 170, 6000);
    }

    private static void Expect(float[] pcm, int positionMs, int sample)
    {
        int index = positionMs * FramesPerMillisecond * 2;
        Require(Math.Abs(pcm[index] * 32768 - sample) < .02 && Math.Abs(pcm[index + 1] * 32768 - sample) < .02,
            $"Expected stereo PCM {sample} at {positionMs} ms, got {pcm[index] * 32768}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Playback : IDisposable
    {
        private readonly ProbeDevice device = new();
        private readonly Dictionary<uint, uint> states = [];
        private readonly Dictionary<uint, uint> switches = [];
        private readonly Dictionary<string, byte[]> waves = [];
        internal MusicPlayback Music { get; }

        internal Playback()
        {
            var chart = new AudioEventCatalog { Version = 1 };
            chart.Nodes[1] = new AudioNode
            {
                Kind = "musicSwitch", Tempo = 600, BeatsPerBar = 2, GridMs = 50,
                Decision = new MusicDecision { Groups = [new(MasterGroup, true, null)], Tree = new MusicDecisionItem
                {
                    Children = [new() { Key = 0, Target = 2 }, new() { Key = 22, Target = 3 }]
                } },
                Rules = [new() { Sources = [uint.MaxValue], Destinations = [uint.MaxValue], Sync = 0 }],
                Stingers = [new(Inherited, 32, 0, 0, 0, false), new(NoLookahead, 32, 5, 777, 0, false)]
            };
            chart.Nodes[2] = new AudioNode { Kind = "musicPlaylist", Playlist = new MusicPlaylistItem { Id = 2,
                Items = [new() { Id = 11, Segment = 11 }, new() { Id = 12, Segment = 12 }] } };
            chart.Nodes[3] = new AudioNode { Kind = "musicPlaylist", Playlist = new MusicPlaylistItem { Id = 3, Segment = 21 },
                Stingers = [new(Inherited, 33, 0, 0, 0, false), new(NoLookahead, 0, 0, 0, 0, false)] };
            Segment(11, 1000, 0, 600, 600);
            Segment(12, 2000, 0, 600, 600);
            Segment(21, 1500, 0, 600, 600);
            Segment(31, 3000, 0, 60, 60);
            Segment(32, 4000, 0, 60, 60);
            Segment(33, 5000, 0, 60, 60);
            Segment(34, 6000, 20, 20, 80);
            chart.Nodes[34].StingerTailOnly = true;
            chart.Nodes[11].Stingers = [new(Beat, 31, 3, 0, 300, false), new(CustomCue, 32, 5, 777, 0, true),
                new(WithLead, 34, 3, 0, 0, false), new(Grid, 32, 1, 0, 0, false), new(Bar, 33, 2, 0, 0, false)];
            chart.Nodes[12].Markers = [new(100, 30, 888), new(101, 75, 777)];
            chart.Validate();
            Music = new MusicPlayback(chart, device, name => new MemoryStream(waves[name]), "", seed: 47) { Volume = 1 };

            void Segment(uint id, short pcm, double entry, double exit, double duration)
            {
                uint track = id + 1000;
                string audio = $"tone-{id}.wav";
                chart.Media[audio] = audio;
                waves[audio] = Tone(pcm);
                chart.Nodes[id] = new AudioNode { Kind = "musicSegment", EntryMs = entry, ExitMs = exit, DurationMs = duration,
                    Children = [track] };
                chart.Nodes[track] = new AudioNode { Kind = "musicTrack", Subtracks = 1,
                    Clips = [new MusicClip { Media = audio, SourceDurationMs = duration }] };
            }
        }

        internal void Start() => Require(Music.Start(1, [1], 0, switches, states), "Start the synthetic program");

        internal void SwitchBranch()
        {
            states[MasterGroup] = 22;
            Music.Refresh(switches, states, [MasterGroup], state: true);
        }

        internal float[] Read(int milliseconds)
        {
            MusicStreamingChecks.Wait(Music);
            int frames = milliseconds * FramesPerMillisecond;
            var mix = new float[frames * 2];
            Music.MixInto(mix, frames);
            return mix;
        }

        public void Dispose() => Music.Dispose();

        private static byte[] Tone(short pcm)
        {
            const int samples = 48000;
            using var memory = new MemoryStream();
            using var wave = new BinaryWriter(memory);
            wave.Write("RIFF"u8);
            wave.Write(36 + 2 * samples);
            wave.Write("WAVEfmt "u8);
            wave.Write(16);
            wave.Write((short)1);
            wave.Write((short)1);
            wave.Write(48000);
            wave.Write(96000);
            wave.Write((short)2);
            wave.Write((short)16);
            wave.Write("data"u8);
            wave.Write(samples * 2);
            for (int i = 0; i < samples; i++) wave.Write(pcm);
            return memory.ToArray();
        }
    }

    private sealed class ProbeDevice : IAudioDevice
    {
        public AudioFormat MixFormat => new(48000, 2);
        public void RegisterSource(IPcmSource source, AudioBus bus) { }
        public void UnregisterSource(IPcmSource source, AudioBus bus) { }
        public void WithAudioLock(AudioBus bus, Action action) => action();
        public bool TryWithAudioLock(AudioBus bus, Action action) { action(); return true; }
        public void DiscardBufferedAudio(AudioBus bus) { }
        public void PumpAudio() { }
    }
}
