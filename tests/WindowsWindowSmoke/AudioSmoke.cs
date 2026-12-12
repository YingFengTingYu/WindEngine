using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Platforms.Windows.Audio;

internal static class AudioSmoke
{
    private sealed class SilentSource : IPcmSource
    {
        public bool IsActive => true;
        public int Frames;
        public void MixInto(float[] destination, int frameCount) => Interlocked.Add(ref Frames, frameCount);
    }

    // Opt in on machines with a real default endpoint. Exercise callbacks without
    // playing a test tone or changing the user's volume.
    public static void Run()
    {
        foreach (bool threaded in new[] { true, false })
        {
            using var output = new Win32AudioEngine(supportsThreads: threaded);
            IAudioDevice device = output;
            using var audio = new AudioService(device);
            var sound = new SilentSource();
            var music = new SilentSource();
            device.RegisterSource(sound, AudioBus.Direct);
            device.RegisterSource(music, AudioBus.Music);
            device.DiscardBufferedAudio(AudioBus.Music);
            audio.CommitChanges();
            if (!SpinWait.SpinUntil(() => Volatile.Read(ref sound.Frames) >= 2048 && Volatile.Read(ref music.Frames) > 0, 5000))
                throw new TimeoutException("The Windows endpoint did not consume PCM after a standalone commit.");
            double ms = 1000d / device.MixFormat.SampleRate;
            Console.WriteLine($"Endpoint padding before fill={output.LastPaddingFrames?.ToString() ?? "unavailable"} frames, " +
                $"capacity={output.OutputBufferFrames} frames ({output.OutputBufferFrames * ms:F2} ms).");
            device.UnregisterSource(sound, AudioBus.Direct);
            device.UnregisterSource(music, AudioBus.Music);
            Console.WriteLine($"Windows audio threaded={threaded}, {device.MixFormat.SampleRate} Hz, effect frames={sound.Frames}, music frames={music.Frames}.");
        }
    }
}
