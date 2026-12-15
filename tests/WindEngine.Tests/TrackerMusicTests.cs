using WindEngine.Assets.Storage;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Tracker;
using System.Text.Json;
using WindEngine;
using WindEngine.Resources;

internal static class TrackerMusicTests
{
    // Sequence durations from libopenmpt, excluding its separate end fade.
    private static readonly (string Format, double Seconds)[] Cases =
        [("mo3", 0.96), ("xm", 0.96), ("it", 7.68), ("mod", 0.60), ("s3m", 7.68), ("mtm", 0.96)];

    internal static void SharedPlayback()
    {
        foreach (var (format, _) in Cases)
        {
            var decoder = new TrackerMusicDecoder(format);
            byte[] data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tracker", "basic." + format));
            var module = decoder.Decode(data);
            using var main = TrackerMusicDecoder.CreatePlayback(module, () => 1, 48000);
            using var layer = TrackerMusicDecoder.CreatePlayback(module, () => 1, 48000);
            using var reference = decoder.Create(data, () => 1, 48000);
            main.Play();
            layer.Play();
            reference.Play();
            var a = (ITrackerPlayback)main;
            var b = (ITrackerPlayback)layer;
            // Play primes the first sample before the first device callback.
            double initial = layer.GetPositionSeconds();
            int tempo = b.GetMusicBpm(), speed = b.GetMusicSpeed();
            a.SetMusicBpm(tempo + 5);
            a.SetMusicSpeed(speed + 1);
            a.SetTrackVolume(0, 0);
            a.SetAmplify(.5);
            Check(b.GetMusicBpm() == tempo && b.GetMusicSpeed() == speed, $"{format}: shared tempo or speed");
            float[] actual = new float[8192], expected = new float[8192];
            main.MixInto(actual, actual.Length / 2);
            Check(main.GetPositionSeconds() > initial && layer.GetPositionSeconds() == initial, $"{format}: cursors moved together");
            main.Dispose();
            Array.Clear(actual);
            layer.MixInto(actual, actual.Length / 2);
            reference.MixInto(expected, expected.Length / 2);
            Check(actual.AsSpan().SequenceEqual(expected) && expected.Any(x => x != 0),
                $"{format}: changing or releasing another layer altered PCM");
        }
    }

    internal static void BundlePlayback()
    {
        Check(new TrackerMusicDecoder(".MO3").Format == "mo3", "MO3 can be enabled without other tracker formats");

        DirectoryInfo directory = Directory.CreateTempSubdirectory("wind-tracker-");
        try
        {
            string manifest = Path.Combine(directory.FullName, "pack.json");
            string catalog = Path.Combine(directory.FullName, "tracker.catalog");
            var items = Cases.Select(item =>
            {
                string format = item.Format;
                string file = "basic." + format;
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tracker", file), Path.Combine(directory.FullName, file));
                return new { id = format, group = "music", type = "wind.music", source = file };
            }).ToArray();
            File.WriteAllText(manifest, JsonSerializer.Serialize(new { package = "tracker", resources = items }));
            Check(WindEngine.Build.Program.Main(["bundle", manifest, catalog]) == 0, "pack all tracker fixtures");

            TestAudioDevice device = new();
            MusicDecoderRegistry registry = MusicDecoderRegistry.CreateDefault();
            TrackerMusicDecoder.RegisterAll(registry);
            using AudioService audio = new(device, registry);
            using ResourceManager resources = new();
            resources.Register(new MusicResourceLoader(audio));
            resources.MountAssetCatalog("tracker", "tracker.catalog", new LooseAssetStorage(directory.FullName));

            foreach (var (format, seconds) in Cases)
            {
                using (var lease = resources.Get<MusicTrack>(new ResourceId("tracker", format)).Load())
                {
                    MusicTrack track = lease.Value;
                    track.Play(loop: false);
                    Check(track.IsPlaying && track.CanSeek && track.TrackerPosition is not null, $"{format}: tracker transport");
                    Check(Math.Abs(track.Duration.TotalSeconds - seconds) < 0.002, $"{format}: order duration {track.Duration.TotalSeconds:F4}s (reference {seconds:F4}s)");
                    IPcmSource source = device.Sources.Single();
                    float[] pcm = new float[8192 * 2];
                    source.MixInto(pcm, pcm.Length / 2);
                    Check(pcm.All(float.IsFinite) && pcm.Any(sample => Math.Abs(sample) > 0.0001), $"{format}: audible PCM");
                    Check(track.TrySeek(TimeSpan.Zero), $"{format}: seek");
                    track.PlayFromPatternOrder(0, .75);
                    track.SetTrackerTempo(160);
                    track.SetTrackerTicksPerRow(4);
                    Check(track.BeatsPerMinute == 160 && track.TicksPerRow == 4, $"{format}: tempo and speed");
                    track.SetTrackerGain(.8);
                    track.SetTrackerChannelVolume(0, .5f);
                    track.JumpToPatternOrder(0);
                    Check(track.TrackerPosition is (0, 0), $"{format}: return to the first row");
                    Array.Clear(pcm);
                    source.MixInto(pcm, pcm.Length / 2);
                    Check(pcm.All(float.IsFinite) && pcm.Any(value => value != 0), $"{format}: controlled layer playback");
                    track.Stop();
                    Check(!track.IsPlaying, $"{format}: stop");

                    Check(track.CanCreateLayer, $"{format}: missing layer support");
                    device.FailRegistration = true;
                    try
                    {
                        using var unexpected = track.CreateLayer();
                        throw new InvalidOperationException("Failed registration must not succeed.");
                    }
                    catch (IOException) { }
                    finally { device.FailRegistration = false; }
                    Check(device.Sources.Count == 1, $"{format}: failed layer registration leaked a source");
                    using var layer = track.CreateLayer();
                    Check(!layer.IsPlaying && device.Sources.Count == 2, $"{format}: new layer is not independent");
                    track.Play();
                    layer.Play();
                    Check(track.TrySeek(TimeSpan.FromSeconds(.2), layer) && Math.Abs((track.Position - layer.Position).TotalSeconds) < .001,
                        $"{format}: synchronized seek failed");
                    lease.Dispose();
                    Check(device.Sources.Count == 1 && layer.IsPlaying, $"{format}: original lease stopped its layer");
                    layer.Play();
                    Array.Clear(pcm);
                    device.Sources.Single().MixInto(pcm, pcm.Length / 2);
                    Check(pcm.Any(x => x != 0), $"{format}: layer lost decoded data when the original was released");
                }
                Check(device.Sources.Count == 0, $"{format}: unregister when released");

                foreach (int length in new[] { 0, 3, 8 })
                {
                    byte[] invalid = File.ReadAllBytes(Path.Combine(directory.FullName, "basic." + format))[..length];
                    Check(Rejected(audio, invalid, format), $"{format}: reject truncated header");
                    Check(device.Sources.Count == 0, $"{format}: invalid load does not register audio");
                }
            }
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
