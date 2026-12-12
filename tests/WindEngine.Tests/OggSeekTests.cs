using System.Diagnostics;
using NVorbis;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

internal static class OggSeekTests
{
    private const int Rate = 48000;
    private const int Tail = Rate / 1000;
    private const int Block = Tail * 2;

    internal static void Run()
    {
        // A stuck seek holds the music lock, so even disposal must stay in the child.
        var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(OggSeekTests).Assembly.Location);
        start.ArgumentList.Add("--ogg-seek-worker");
        using var child = Process.Start(start);
        if (!child.WaitForExit(15000))
        {
            child.Kill(entireProcessTree: true);
            throw new TimeoutException("Ogg end seek did not release the music lock or finish decoding.");
        }
        Check(child.ExitCode == 0, $"Ogg end seek failed with exit code {child.ExitCode}.");
    }

    internal static void Worker()
    {
        Verify("ogg-endian.ogg", 3 * Rate);
        // 11 ms of 440 Hz mono sine at 48 kHz, encoded with libvorbis. One overlap packet and one trimmed packet.
        Verify("ogg-short.ogg", 528);
    }

    private static void Verify(string name, int frames)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", name));
        using var reader = new VorbisReader(new MemoryStream(file, writable: false)) { ClipSamples = false };
        float[] reference = new float[frames];
        Check(reader.TotalSamples == frames && reader.ReadSamples(reference) == frames, "Incomplete sequential Ogg reference.");

        foreach (bool loop in new[] { false, true })
        {
            using var output = new Output();
            using var audio = new AudioService(output);
            using var track = audio.LoadMusic(file, ".ogg");
            track.Play(loop);
            track.Pause();
            var nearEnd = track.Duration - TimeSpan.FromMilliseconds(1);
            for (int i = 0; i < 3; i++)
                Check(track.TrySeek(nearEnd) && track.Position == nearEnd && track.IsPaused, "Paused end seek failed.");

            Check(Task.Run(() => output.TryWithAudioLock(AudioBus.Music, () => { })).GetAwaiter().GetResult(),
                "Music lock unavailable on another thread after seek.");
            Check(output.Pull().All(x => x == 0) && track.Position == nearEnd, "Paused track advanced.");
            track.Resume();
            float[] pcm = output.Pull();
            for (int i = 0; i < Block; i++)
            {
                float expected = i < Tail ? reference[frames - Tail + i] : loop ? reference[i - Tail] : 0;
                Check(pcm[2 * i] == expected && pcm[2 * i + 1] == expected, $"Wrong PCM at frame {i}, loop={loop}.");
            }
            Check(track.IsPlaying == loop && track.Position == (loop ? TimeSpan.FromMilliseconds(1) : track.Duration),
                "Wrong playback state after crossing the last sample.");

            if (!loop) track.Play(false);
            Check(track.TrySeek(track.Duration) && track.Position == track.Duration, "Cannot seek to EOF.");
            Check(track.TrySeek(TimeSpan.Zero) && track.Position == TimeSpan.Zero, "Cannot rewind from EOF.");
            float[] start = output.Pull();
            for (int i = 0; i < Block; i++)
                Check(start[2 * i] == reference[i] && start[2 * i + 1] == reference[i], "Rewind lost PCM.");
        }

        float[] window = new float[Block];
        reader.SamplePosition = reader.TotalSamples;
        Check(reader.ReadSamples(window) == 0 && reader.IsEndOfStream && reader.SamplePosition == frames,
            "Exact EOF returned data or moved the cursor.");
        foreach (int remaining in new[] { Tail, 1, Tail })
        {
            reader.SeekTo(remaining, SeekOrigin.End);
            Check(reader.ReadSamples(window) == remaining && reader.SamplePosition == reader.TotalSamples &&
                  window.AsSpan(0, remaining).SequenceEqual(reference.AsSpan(^remaining)) && reader.ReadSamples(window) == 0,
                $"Expected exactly {remaining} valid frames from the last packet.");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Output : BufferedAudioDevice, IDisposable
    {
        private readonly BufferedPcmBus music = new(new(Rate, 2), Block, Block, 2 * Block, false);
        protected override IMusicBus Music => music;
        public override AudioFormat MixFormat => new(Rate, 2);
        internal float[] Pull()
        {
            PumpAudio();
            float[] pcm = new float[Block * 2];
            MixInto(pcm, Block);
            return pcm;
        }
        public void Dispose() => music.Dispose();
    }
}
