#nullable enable
using WindEngine.Audio.Devices;
using System.Text.Json;
using WindEngine.Audio.Interactive;
using WindEngine;
using MusicPlayback = WindEngine.Audio.Interactive.MusicPlayback;

internal static class MusicAutomationChecks
{
    private const int SampleRate = 48000;

    internal static void Run()
    {
        MusicAutomationPoint[] authored = [new(-.5, -3, 4), new(0, -4, 9), new(-1e-12, -5, 1), new(0, -8, 9), new(1, 0, 4)];
        var expected = authored.ToArray();
        expected[2] = expected[2] with { Seconds = 0 };
        var catalog = WithEnvelope(authored);
        catalog.Validate();
        catalog.Validate();
        if (!authored.SequenceEqual(expected))
            throw new InvalidOperationException("Automation must preserve ordering and authored values while clamping numerical round-off.");

        Reject([new(0, 0, 4), new(-1.01e-12, 0, 4)]);
        Reject([new(2, 0, 4), new(1, 0, 4)]);
        Reject([new(double.NaN, 0, 4)]);
        Reject([new(0, double.NegativeInfinity, 4)]);
        CheckLowPassAutomation();
        Console.WriteLine("Music automation checks passed.");
    }

    private static AudioEventCatalog WithEnvelope(MusicAutomationPoint[] envelope) => new()
    {
        Version = 1,
        Media = { ["tone"] = "tone.wav" },
        Nodes = { [1] = new AudioNode { Kind = "musicTrack", Subtracks = 1,
            Clips = [new MusicClip { Media = "tone", SourceDurationMs = 1000, Automation = [envelope] }] } }
    };

    private static void Reject(MusicAutomationPoint[] envelope)
    {
        try { WithEnvelope(envelope).Validate(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid music automation was accepted.");
    }

    private static void CheckLowPassAutomation()
    {
        var dry = Mix([]);
        var bypass = Mix([[new(0, 0, 4)]]);
        Require(dry.SequenceEqual(bypass), "A zero LPF setting must preserve the PCM and volume envelope.");

        var wet = Mix([[new(-1e-6, 45, 4), new(.125, 45, 4), new(.375, 0, 4)]]);
        Require(wet.AsSpan(0, SampleRate / 2).IndexOfAnyExcept(0) < 0, "The LPF clip must start at its trimmed origin.");
        const double cutoffNote = 1920;
        const double lowNote = 400;
        const double highNote = 10000;
        double cutoffGain = ToneAmplitude(wet, 1, cutoffNote, 300) / ToneAmplitude(dry, 1, cutoffNote, 300);
        double lowGain = ToneAmplitude(wet, 0, lowNote, 300) / ToneAmplitude(dry, 0, lowNote, 300);
        double highGain = ToneAmplitude(wet, 0, highNote, 300) / ToneAmplitude(dry, 0, highNote, 300);
        Require(cutoffGain is > .69 and < .73, $"LPF table point 45 must place the 3 dB cutoff near 1922 Hz. Gain={cutoffGain}");
        Require(lowGain is > .98 and < 1.02 && highGain < .04, $"Expected low-frequency pass and high-frequency rejection. Gains={lowGain}, {highGain}");
        Require(ToneAmplitude(wet, 1, lowNote, 300) < .00001, "Stereo channels must have independent filter history.");
        Require(ToneAmplitude(wet, 0, highNote, 550) > ToneAmplitude(wet, 0, highNote, 300),
            "The authored envelope must open the filter over time.");
        Require(wet.AsSpan(650 * 96).SequenceEqual(dry.AsSpan(650 * 96)),
            "A filter envelope that reaches zero must return to the existing dry path.");
        Require(!new MusicClip { SourceDurationMs = 1000, LowPassAutomation = [[new(0, 101, 4)]] }.ValidateAndNormalize(1),
            "LPF automation must validate the normalized range.");
    }

    private static float[] Mix(MusicLowPassPoint[][] lowPass)
    {
        var catalog = new AudioEventCatalog
        {
            Version = 1,
            Media = { ["tone"] = "tone.wav" },
            Nodes =
            {
                [1] = new AudioNode { Kind = "musicSegment", Children = [2], ExitMs = 1000, DurationMs = 1000 },
                [2] = new AudioNode { Kind = "musicTrack", Subtracks = 1, Clips =
                [
                    new MusicClip { Media = "tone", PlayAtMs = 200, BeginTrimMs = 50, EndTrimMs = -250,
                        SourceDurationMs = 1000, Automation = [[new(0, -6, 4)]], LowPassAutomation = lowPass }
                ] }
            }
        };
        byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(catalog, AudioEventJsonContext.Default.AudioEventCatalog);
        catalog = JsonSerializer.Deserialize(serialized, AudioEventJsonContext.Default.AudioEventCatalog)
            ?? throw new InvalidDataException("The LPF fixture catalog could not be read back.");
        catalog.Validate();
        using var music = new MusicPlayback(catalog, new ProbeDevice(), _ => new MemoryStream(ToneWav()), "", seed: 0) { Volume = 1 };
        Require(music.Start(1, [1], 0, new Dictionary<uint, uint>(), new Dictionary<uint, uint>()),
            "The LPF fixture segment must play.");
        var mix = new float[SampleRate * 2];
        MusicStreamingChecks.Wait(music);
        music.MixInto(mix, SampleRate);
        return mix;
    }

    private static byte[] ToneWav()
    {
        using var memory = new MemoryStream();
        using var wave = new BinaryWriter(memory);
        wave.Write("RIFF"u8);
        wave.Write(36 + SampleRate * 4);
        wave.Write("WAVEfmt "u8);
        wave.Write(16);
        wave.Write((short)1);
        wave.Write((short)2);
        wave.Write(SampleRate);
        wave.Write(SampleRate * 4);
        wave.Write((short)4);
        wave.Write((short)16);
        wave.Write("data"u8);
        wave.Write(SampleRate * 4);
        for (int i = 0; i < SampleRate; i++)
        {
            double step = i * Math.Tau / SampleRate;
            wave.Write((short)(8000 * (Math.Sin(step * 400) + Math.Sin(step * 10000))));
            wave.Write((short)(8000 * Math.Sin(step * 1920)));
        }
        return memory.ToArray();
    }

    private static double ToneAmplitude(float[] stereo, int channel, double frequency, int startMilliseconds)
    {
        int start = startMilliseconds * (SampleRate / 1000);
        int count = SampleRate / 20;
        double sine = 0, cosine = 0;
        for (int i = 0; i < count; i++)
        {
            double angle = i * Math.Tau * frequency / SampleRate;
            float sample = stereo[(start + i) * 2 + channel];
            sine += sample * Math.Sin(angle);
            cosine += sample * Math.Cos(angle);
        }
        return 2 * Math.Sqrt(sine * sine + cosine * cosine) / count;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ProbeDevice : IAudioDevice
    {
        public AudioFormat MixFormat => new(SampleRate, 2);
        public void RegisterSource(IPcmSource source, AudioBus bus) { }
        public void UnregisterSource(IPcmSource source, AudioBus bus) { }
        public void WithAudioLock(AudioBus bus, Action action) => action();
        public bool TryWithAudioLock(AudioBus bus, Action action) { action(); return true; }
        public void DiscardBufferedAudio(AudioBus bus) { }
        public void PumpAudio() { }
    }
}
