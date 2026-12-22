using WindEngine.Audio.Devices;
using WindEngine.Platforms.PS4.Homebrew;

internal static class AudioChecks
{
    internal static void PlayStereo()
    {
        using (var device = new PS4AudioDevice())
        {
            IAudioDevice mixer = device;
            var left = new ToneSource(0, 64, .0625f);
            var right = new ToneSource(1, 32, .03125f);
            mixer.RegisterSource(left, AudioBus.Direct);
            mixer.RegisterSource(right, AudioBus.Music);
            for (int i = 0; i < 2; ++i)
            {
                long start = device.NonSilentFrames;
                device.SetActive(true);
                PumpUntil(() => device.NonSilentFrames >= start + 16384);
                device.SetActive(false);
                long paused = device.SubmittedFrames;
                PumpUntil(() => device.SubmittedFrames >= paused + 10240);
            }
            mixer.UnregisterSource(left, AudioBus.Direct);
            mixer.UnregisterSource(right, AudioBus.Music);
            Console.WriteLine($"TONE C# stereo direct 375 Hz, music 750 Hz, submitted={device.SubmittedFrames} active={device.NonSilentFrames}");

            void PumpUntil(Func<bool> done)
            {
                long limit = Environment.TickCount64 + 5000;
                while (!done())
                {
                    device.PumpAudio();
                    if (Environment.TickCount64 >= limit) throw new TimeoutException("Tone output stalled.");
                    Thread.Sleep(3);
                }
            }
        }
        Console.WriteLine("TONE PASS exit=0");
    }

    sealed class ToneSource(int channel, int halfPeriod, float amplitude) : IPcmSource
    {
        private int frame;
        public bool IsActive => true;

        public void MixInto(float[] destination, int frameCount)
        {
            for (int i = 0; i < frameCount; ++i, ++frame)
                destination[2 * i + channel] += (frame & halfPeriod) == 0 ? amplitude : -amplitude;
        }
    }

    internal static int Run()
    {
        try
        {
            Console.WriteLine("AUDIO.CS entered");
            for (int pass = 1; pass <= 2; pass++)
            {
                using var device = new PS4AudioDevice(muteOutput: true);
                if (device.MixFormat.SampleRate != 48000 || device.MixFormat.ChannelCount != 2)
                    return 11;
                IAudioDevice mixer = device;
                var direct = new ProbeSource(0.125f);
                var music = new ProbeSource(-0.0625f);
                mixer.RegisterSource(direct, AudioBus.Direct);
                mixer.RegisterSource(music, AudioBus.Music);
                device.PumpAudio();
                Wait(device, () => device.NonSilentFrames >= 4096 && direct.Blocks >= 8 && music.Blocks >= 8);
                Console.WriteLine($"AUDIO.CS pass={pass} mixed direct={direct.Blocks} music={music.Blocks} muted=true");

                device.SetActive(false);
                long paused = device.SubmittedFrames;
                Wait(device, () => device.SubmittedFrames >= paused + 1024);
                long before = device.NonSilentFrames;
                GC.Collect();
                Wait(device, () => device.SubmittedFrames >= paused + 4096);
                if (device.NonSilentFrames != before) return 12;
                device.SetActive(true);
                Wait(device, () => device.NonSilentFrames >= before + 2048);
                mixer.UnregisterSource(direct, AudioBus.Direct);
                mixer.UnregisterSource(music, AudioBus.Music);
                device.CheckHealth();
                device.Dispose();
                Console.WriteLine($"AUDIO.CS pass={pass} submitted={device.SubmittedFrames} nonSilent={device.NonSilentFrames} pause resume GC close PASS");
            }
            Console.WriteLine("AUDIO.CS PASS exit=0");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"AUDIO.CS FAIL {e.GetType().Name} {e.Message} {e.InnerException?.Message}");
            return 99;
        }

        static void Wait(PS4AudioDevice device, Func<bool> done)
        {
            long end = Environment.TickCount64 + 5000;
            while (!done())
            {
                device.PumpAudio();
                if (Environment.TickCount64 >= end) throw new TimeoutException("Audio worker made insufficient progress.");
                Thread.Sleep(2);
            }
        }
    }

    sealed class ProbeSource(float sample) : IPcmSource
    {
        private int blocks;
        internal int Blocks => Volatile.Read(ref blocks);
        public bool IsActive => true;

        public void MixInto(float[] destination, int frameCount)
        {
            for (int i = 0; i < frameCount * 2; i++) destination[i] += sample;
            Interlocked.Increment(ref blocks);
        }
    }
}
