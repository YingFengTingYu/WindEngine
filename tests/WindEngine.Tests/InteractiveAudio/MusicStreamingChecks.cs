#nullable enable
using System.Buffers.Binary;
using System.Collections.Concurrent;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Interactive;
using WindEngine.Audio.Decoding;
using MusicPlayback = WindEngine.Audio.Interactive.MusicPlayback;

internal static class MusicStreamingChecks
{
    private const int Rate = 44100;

    internal static void Run()
    {
        CheckLongScore();
        CheckDenseScore();
        CheckOggLoop();
        CheckSlowSwitch();
        CheckLatePreEntry();
        CheckColdStinger();
        CheckReplacement();
        CheckAdpcm();
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static AudioEventCatalog Chart(params string[] names)
    {
        var catalog = new AudioEventCatalog { Version = 1 };
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            catalog.Media.Add(name, name);
            uint id = (uint)i + 1;
            catalog.Nodes[id] = new AudioNode
            {
                Kind = "musicSegment", Children = [id + 100], DurationMs = 5000, ExitMs = 5000
            };
            catalog.Nodes[id + 100] = new AudioNode
            {
                Kind = "musicTrack", Subtracks = 1, Clips = [new() { Media = name, SourceDurationMs = 5000 }]
            };
        }
        return catalog;
    }

    private static void Play(MusicPlayback music, uint id) =>
        Require(music.Start(id, [id], 0, new Dictionary<uint, uint>(), new Dictionary<uint, uint>()), "Post failed.");

    private static void CheckLongScore()
    {
        var chart = Chart("long", "late", "next", "unused");
        chart.Nodes[1].Tempo = 120;
        chart.Nodes[1].BeatsPerBar = 4;
        chart.Nodes[1].Children = [101, 102];
        chart.Nodes[101].Subtracks = 2;
        chart.Nodes[101].Clips =
        [
            new() { Media = "long", SourceDurationMs = 1800000, PlayAtMs = -900000 },
            new() { Subtrack = 1, Media = "unused", SourceDurationMs = 5000 }
        ];
        chart.Nodes[102].Clips = [new() { Media = "late", PlayAtMs = 2300, BeginTrimMs = 100, SourceDurationMs = 5000 }];
        chart.Nodes[10] = new AudioNode { Kind = "musicPlaylist", Playlist = new MusicPlaylistItem
        {
            Id = 10, Items = [new() { Segment = 1 }, new() { Segment = 3 }, new() { Segment = 4 }]
        } };
        chart.Validate();
        var streams = new ConcurrentDictionary<string, GeneratedWave>();
        int owner = Environment.CurrentManagedThreadId;
        using var music = new MusicPlayback(chart, new TestAudioDevice(), name =>
        {
            Require(Environment.CurrentManagedThreadId != owner, "Opening a stem on the posting thread.");
            var stream = new GeneratedWave(name == "long" ? 1800 : 5, name == "long" ? 1000 : name == "late" ? 2000 : 4000);
            Require(streams.TryAdd(name, stream), "An active cursor was reopened.");
            return stream;
        }, "", 4);
        Play(music, 10);
        Wait(music);
        Require(streams.Count == 1 && streams["long"].BytesRead < 256 * 1024, "Read outside the first score window.");
        int peak = 0;
        for (int at = 0; at < 6 * Rate; at += 2205)
        {
            Wait(music);
            peak = Math.Max(peak, music.BufferBytes);
            var mix = new float[2205 * 2];
            music.MixInto(mix, 2205);
            for (int i = 0; i < 2205; i++)
            {
                int t = at + i;
                int expected = t < 5 * Rate ? 1000 + (t + 900 * Rate) % 173 : 4000 + (t - 5 * Rate) % 173;
                if (t >= 24 * Rate / 10 && t < 5 * Rate) expected += 2000 + (t - 23 * Rate / 10) % 173;
                if (mix[i * 2] * 32768 != expected || mix[i * 2 + 1] != mix[i * 2])
                    throw new InvalidOperationException($"Timeline discontinuity at frame {t}: {mix[i * 2] * 32768} / {expected}.");
            }
        }
        Require(peak <= 1024 * 1024 && streams.Count == 3 && music.Underruns == 0, "Unbounded or starved score.");
        Require(SpinWait.SpinUntil(() => streams["long"].Closed && streams["late"].Closed, 5000),
            "Past segments retained their decoders.");
        music.Stop(null);
        Require(music.BufferBytes == 0 && SpinWait.SpinUntil(() => streams["next"].Closed, 5000), "Stop retained buffers.");
        Console.WriteLine($"30-minute stem, 6 s rendered, peak reserved PCM {peak} B, stem input {streams["long"].BytesRead} B.");
    }

    private static void CheckDenseScore()
    {
        const int layers = 52;
        var chart = Chart(Enumerable.Range(1, layers).Select(i => $"layer{i}").ToArray());
        chart.Nodes[1].Children = Enumerable.Range(101, layers).Select(n => (uint)n).ToArray();
        chart.Nodes[1].Tempo = 120;
        chart.Nodes[1].BeatsPerBar = 4;
        using var music = new MusicPlayback(chart, new TestAudioDevice(), _ => new GeneratedWave(5, 100), "", 7);
        Play(music, 1);
        Wait(music);
        var pcm = new float[20000];
        music.MixInto(pcm, 10000);
        Require(music.BufferBytes is > 0 and <= (16 << 20) && music.Underruns == 0, "Dense score exceeded its page budget.");
        for (int i = 0; i < pcm.Length; i++)
            Require(pcm[i] * 32768 == layers * (100 + i / 2 % 173), "Budget pressure dropped a layer.");
    }

    private static void CheckOggLoop()
    {
        byte[] ogg = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "ogg-endian.ogg"));
        var native = OggPcmDecoder.Decode(ogg, new(48000, 2))!;
        var scratch = new float[ScoreDecoder.PageFrames * 2];
        using (var cursor = new ScoreDecoder(new MemoryStream(ogg), new(48000, 2)))
        {
            foreach (int start in new[] { 24576, 8192, 16384, 89000, 0, 143040, 24576 })
            {
                var page = cursor.Read(start, scratch);
                int length = Math.Min(ScoreDecoder.PageFrames, native.FrameCount - start);
                Require(native.Samples.Slice(2 * start, length * 2).SequenceEqual(page.Samples), "Vorbis seek shifted the overlap.");
            }
        }
        var reference = OggPcmDecoder.Decode(ogg, new(Rate, 2))!;
        var chart = Chart("ogg");
        chart.Nodes[1].DurationMs = chart.Nodes[1].ExitMs = 3700;
        chart.Nodes[101].Clips = [new()
        {
            Media = "ogg", SourceDurationMs = 3000, PlayAtMs = 200, BeginTrimMs = -200, EndTrimMs = 500
        }];
        chart.Nodes[2] = new AudioNode { Kind = "musicPlaylist", Playlist = new() { Id = 2, Segment = 1, Loop = 0 } };
        chart.Validate();
        using var music = new MusicPlayback(chart, new TestAudioDevice(), _ => new MemoryStream(ogg), "", 4);
        Play(music, 2);
        int audible = 0;
        for (int at = 0; at < 8 * Rate; at += 2205)
        {
            Wait(music);
            var mix = new float[2205 * 2];
            music.MixInto(mix, 2205);
            for (int i = 0; i < 2205; i++)
            {
                int local = (at + i) % (37 * Rate / 10);
                int source = (local + 3 * Rate - Rate / 5) % (3 * Rate);
                if (Math.Abs(mix[i * 2] * 32768 - reference.Samples[source * 2]) > 1 || mix[i * 2] != mix[i * 2 + 1])
                    throw new InvalidOperationException($"Resampled Ogg phase mismatch at {at + i}, source {source}.");
                if (Math.Abs(mix[i * 2]) > .01) audible++;
            }
        }
        Require(audible > Rate && music.Underruns == 0, "Missing Ogg PCM or unplanned silence.");
    }

    private static void CheckColdStinger()
    {
        var chart = Chart("bed", "phrase", "second");
        chart.Nodes[1].Stingers = [new(42, 2, 0, 0, 0, false)];
        chart.Nodes[2].Children = [102, 103];
        using var blocked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var music = new MusicPlayback(chart, new TestAudioDevice(), name =>
        {
            if (name == "second")
            {
                blocked.Set();
                Require(release.Wait(5000), "A cold phrase blocked the device.");
            }
            return new GeneratedWave(5, name == "bed" ? 1000 : 2000);
        }, "", 7);
        Play(music, 1);
        Require(blocked.Wait(5000) && music.IsActive, "Immediate stinger was not prefetched behind the backing.");
        music.MixInto(new float[200], 100);
        Require(music.Trigger(42), "Stinger not accepted.");
        var mix = new float[200];
        music.MixInto(mix, 100);
        Require(mix[0] * 32768 == 1100 && music.Underruns == 0, "Stinger starved the backing or played only one layer.");
        release.Set();
        Wait(music);
        Array.Clear(mix);
        music.MixInto(mix, 100);
        Require(mix[0] * 32768 == 5027, "The deferred phrase did not enter with both layers.");
    }

    private static void CheckSlowSwitch()
    {
        var chart = Chart("old", "new");
        chart.Nodes[10] = new AudioNode
        {
            Kind = "musicSwitch", Decision = new() { Groups = [new(100, false, null)], Tree = new()
                { Children = [new() { Key = 0, Target = 1 }, new() { Key = 1, Target = 2 }] } },
            Rules = [new() { Sources = [1], Destinations = [2], Sync = 0, Entry = MusicEntryMode.SameTime }]
        };
        chart.Validate();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var music = new MusicPlayback(chart, new TestAudioDevice(), name =>
        {
            if (name == "new")
            {
                entered.Set();
                Require(release.Wait(5000), "Switch blocked on input.");
            }
            return new GeneratedWave(5, name == "old" ? 1000 : 2000);
        }, "", 7);
        Play(music, 10);
        Wait(music);
        music.MixInto(new float[17000], 8500);
        music.Refresh(new Dictionary<uint, uint> { [100] = 1 }, new Dictionary<uint, uint>(), [100], false);
        Require(entered.Wait(5000), "No switch work scheduled.");
        var pcm = new float[512];
        music.MixInto(pcm, 256);
        Require(pcm[0] * 32768 == 1000 + 8500 % 173, "Late switch muted the outgoing bed.");
        release.Set();
        Wait(music);
        Array.Clear(pcm);
        music.MixInto(pcm, 256);
        Require(pcm[0] * 32768 == 2000 + 8756 % 173 && music.Underruns == 0, "Same Time lost alignment.");
    }

    private static void CheckReplacement()
    {
        var chart = Chart("slow", "other", "replacement");
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var slow = new GeneratedWave(5, 1000);
        using var music = new MusicPlayback(chart, new TestAudioDevice(), name =>
        {
            if (name != "slow") return new GeneratedWave(5, name == "other" ? 2000 : 3000);
            entered.Set();
            Require(release.Wait(5000), "Start blocked on input.");
            return slow;
        }, "", 7);
        using (music.BeginStartBatch()) { Play(music, 1); Play(music, 2); }
        Require(entered.Wait(5000), "No worker.");
        var mix = new float[512];
        music.MixInto(mix, 256);
        var positions = new List<MusicPosition>();
        music.Capture(positions);
        Require(positions.Count == 2 && positions.All(p => p.LocalFrame == 0) && mix.All(s => s == 0), "Partial batch.");
        Play(music, 3);
        release.Set();
        Wait(music);
        music.MixInto(mix, 256);
        Require(mix[0] * 32768 == 3000 && slow.Closed, "A cancelled producer published stale PCM.");
        music.Stop(null);
        Require(music.BufferBytes == 0 && music.ProgramCount == 0, "A stopped program retained PCM.");
    }

    private static void CheckLatePreEntry()
    {
        var chart = Chart("lead", "pickup", "second");
        chart.Nodes[10] = new AudioNode
        {
            Kind = "musicSwitch", Decision = new() { Groups = [new(100, false, null)], Tree = new()
                { Children = [new() { Key = 0, Target = 1 }, new() { Key = 1, Target = 2 }] } },
            Rules = [new() { Sources = [1], Destinations = [2], Sync = 7, PlayPreEntry = true }]
        };
        chart.Nodes[2].EntryMs = 3000;
        chart.Nodes[2].Children = [102, 103];
        chart.Validate();
        using var blocked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var music = new MusicPlayback(chart, new TestAudioDevice(), name =>
        {
            if (name == "second")
            {
                blocked.Set();
                Require(release.Wait(5000), "A late pre-entry blocked mixing.");
            }
            return new GeneratedWave(5, name == "lead" ? 1000 : 2000);
        }, "", 0);
        Play(music, 10);
        for (int i = 0; i < 27; i++)
        {
            Wait(music);
            music.MixInto(new float[8820], 4410);
        }
        music.Refresh(new Dictionary<uint, uint> { [100] = 1 }, new Dictionary<uint, uint>(), [100], false);
        Require(blocked.Wait(5000), "No pre-entry read.");
        for (int i = 27; i < 51; i++)
        {
            if (i == 28) release.Set();
            if (i > 27) Wait(music);
            var mix = new float[8820];
            music.MixInto(mix, 4410);
            for (int j = 0; j < 4410; j++)
            {
                int frame = i * 4410 + j;
                int expected = i < 50 ? 1000 + frame % 173 : 0;
                if (i > 27) expected += 2 * (2000 + (frame - 2 * Rate) % 173);
                Require(mix[j * 2] * 32768 == expected, "Late pre-entry shifted the backing, incoming layers or entry cue.");
            }
        }
        Require(music.Underruns == 0, "Pre-entry starved the mix.");
    }

    private static void CheckAdpcm()
    {
        byte[] encoded = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "ms-adpcm-sine.wav"));
        var reference = WavPcmDecoder.Decode(encoded, new(Rate, 2))!;
        using var decoder = new ScoreDecoder(new MemoryStream(encoded), new(Rate, 2));
        var scratch = new float[ScoreDecoder.PageFrames * 2];
        foreach (int start in new[] { 0, 1000, 37 })
        {
            var page = decoder.Read(start, scratch);
            Require(page.FrameCount > 0, "ADPCM output was empty.");
            for (int i = 0; i < page.Samples.Length; i++)
                Require(Math.Abs(page.Samples[i] - reference.Samples[start * 2 + i]) <= 2, "ADPCM seek mismatch.");
        }
    }

    // A seekable, generated WAV with no backing sample array.
    private sealed class GeneratedWave(int seconds, int level) : Stream
    {
        private readonly byte[] header = Header(seconds);
        internal long BytesRead;
        internal volatile bool Closed;
        public override bool CanRead => !Closed;
        public override bool CanWrite => false;
        public override bool CanSeek => !Closed;
        public override long Length => 44 + seconds * Rate * 2L;
        public override long Position { get; set; }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
        public override long Seek(long offset, SeekOrigin origin) => Position = offset +
            (origin == SeekOrigin.Current ? Position : origin == SeekOrigin.End ? Length : 0);

        private static byte[] Header(int seconds)
        {
            var data = AudioTests.Wave(0);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 36 + seconds * Rate * 2);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(40), seconds * Rate * 2);
            return data;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            Require(!Closed, "Read after disposal.");
            int n = (int)Math.Min(Length - Position, buffer.Length);
            for (int i = 0; i < n; i++, Position++)
            {
                long index = Position - 44;
                buffer[i] = index < 0 ? header[Position] : (byte)((level + index / 2 % 173) >> ((int)(index % 2) * 8));
            }
            BytesRead += n;
            return n;
        }
    }

    // Offline fixtures pull many callbacks' worth of PCM in one call.
    internal static void Wait(MusicPlayback music)
    {
        if (!SpinWait.SpinUntil(() => music.Buffered, 5000)) throw new TimeoutException("Score did not prime.");
        if (music.DecodeError is { } failure) throw failure;
    }
}
