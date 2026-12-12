using WindEngine.Audio.Devices;
using WindEngine.Platforms.Linux.Audio;

internal static class PulseSmoke
{
    public static void Run(bool interactive)
    {
        using var output = PulsePlayback.TryCreate("WindEngine Pulse smoke") ??
            throw new InvalidOperationException("No system audio library could be loaded.");
        IAudioDevice playback = output;
        var effect = new Tone(330, 0);
        var music = new Tone(660, 1);
        playback.RegisterSource(effect, AudioBus.SoundEffects);
        playback.RegisterSource(music, AudioBus.Music);
        if (interactive) Console.ReadLine(); // The external route test ends playback once all sinks have been sampled.
        else Thread.Sleep(3200);
        playback.DiscardBufferedAudio(AudioBus.Music);
        playback.UnregisterSource(music, AudioBus.Music);
        playback.UnregisterSource(effect, AudioBus.SoundEffects);
        int minimum = interactive ? 4000 : 20000;
        if (effect.Frames < minimum || music.Frames < minimum)
            throw new InvalidOperationException($"No continuous playback: effect={effect.Frames}, music={music.Frames}");
        Console.WriteLine($"Linux audio accepted playback; effect frames={effect.Frames}, music frames={music.Frames}");
    }

    private sealed class Tone(int frequency, int channel) : IPcmSource
    {
        private int frames;
        public int Frames => Volatile.Read(ref frames);
        public bool IsActive => true;
        public void MixInto(float[] destination, int frameCount)
        {
            int start = Frames;
            for (int i = 0; i < frameCount; i++)
                destination[2 * i + channel] += 0.2f * MathF.Sin((start + i) * MathF.Tau * frequency / 44100);
            Volatile.Write(ref frames, start + frameCount);
        }
    }
}
