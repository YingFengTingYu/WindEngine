using WindEngine.Assets.Storage;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine;
using WindEngine.Resources;

internal static class Mp3MusicTests
{
    internal static void BundlePlayback()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("wind-mp3-test-");
        try
        {
            // Synthetic 523 Hz mono tone (22,050 Hz, 0.23 s), encoded with libmp3lame.
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "mp3-mono-tone.mp3");
            string manifest = Path.Combine(directory.FullName, "manifest.json");
            string catalog = Path.Combine(directory.FullName, "music.catalog");
            File.Copy(fixture, Path.Combine(directory.FullName, "tone.MP3"));
            File.WriteAllText(manifest, """
                {"package":"music","resources":[
                    {"id":"Theme","group":"music","type":"wind.music","source":"tone.MP3"}]}
                """);
            Check(WindEngine.Build.Program.Main(["bundle", manifest, catalog]) == 0, "Pack an MP3 as ordinary music");

            TestAudioDevice device = new();
            using AudioService audio = new(device);
            using ResourceManager resources = new(_ => throw new InvalidOperationException());
            resources.Register(new MusicResourceLoader(audio));
            resources.MountAssetCatalog("music", "music.catalog", new LooseAssetStorage(directory.FullName));
            using (var lease = resources.Get<MusicTrack>(new ResourceId("music", "Theme")).Load())
            {
                MusicTrack track = lease.Value;
                IPcmSource source = device.Sources.Single();
                track.Play(loop: false);
                Check(track.CanSeek && track.TrackerPosition == null, "Uses sampled music transport");
                Check(track.Duration.TotalSeconds is > 0.22 and < 0.30, "Reports a duration at the MP3 source rate");

                float[] pcm = new float[16000 * 2];
                source.MixInto(pcm, pcm.Length / 2);
                int outputFrames = (int)Math.Round(track.Duration.TotalSeconds * device.MixFormat.SampleRate);
                Check(!track.IsPlaying, "Non-looping music stops at the end");
                Check(pcm.Take(outputFrames * 2).Count(value => Math.Abs(value) > 0.015f) > 5000, "Real decoded audio reaches the mixer");
                Check(pcm.Skip((outputFrames + 1) * 2).All(value => value == 0f), "Does not mix past the end");
                for (int i = 0; i < pcm.Length; i += 2)
                {
                    Check(pcm[i] == pcm[i + 1], "Duplicates mono into both output channels");
                }

                track.Play();
                Check(track.TrySeek(TimeSpan.FromSeconds(0.1)), "Seeks within compressed music");
                Check(Math.Abs(track.Position.TotalSeconds - 0.1) < 0.001, "Reports the new position at the source rate");
                float[] seek = new float[1024];
                source.MixInto(seek, seek.Length / 2);
                Check(seek.Any(value => Math.Abs(value) > 0.015f), "Decode resumes after seeking");

                track.Play(loop: true);
                float[] loop = new float[(outputFrames + 512) * 2];
                source.MixInto(loop, loop.Length / 2);
                Check(track.IsPlaying && Math.Abs(track.Position.TotalSeconds - 512d / device.MixFormat.SampleRate) < 0.001, "Loops back within the same mix");
                Check(loop.AsSpan(outputFrames * 2).SequenceEqual(loop.AsSpan(0, 512 * 2)), "Loop restart reproduces the start of the track");
            }

            Check(device.Sources.Count == 0, "Releasing the resource unregisters playback");
            Check(Rejected(audio, new byte[128], ".mp3"), "Rejects invalid MP3 instead of registering silence");
            Check(device.Sources.Count == 0, "Failed load leaves no mixer source");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static bool Rejected(AudioService audio, byte[] bytes, string format)
    {
        try { using var track = audio.LoadMusic(bytes, format); return false; }
        catch (InvalidDataException) { return true; }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
