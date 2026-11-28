using WindEngine;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal sealed class LegacyAudioDevice : IAudioDevice, IDisposable
    {
        private readonly PcmSourceSet effects = new PcmSourceSet();
        private readonly BufferedPcmBus music;
        private readonly float[] mixBuffer = new float[2048];
        private readonly AudioOutputLimiter limiter = new AudioOutputLimiter(44100);
        public AudioFormat MixFormat { get; } = new AudioFormat(44100, 2);

        internal LegacyAudioDevice()
        {
            music = new BufferedPcmBus(MixFormat, 2048, 11025, 22050, true);
        }

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.RegisterSource(source);
            }
            else
            {
                effects.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.UnregisterSource(source);
            }
            else
            {
                effects.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                music.WithLock(action);
            }
            else
            {
                effects.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action)
        {
            return bus == AudioBus.Music ? music.TryWithLock(action) : effects.TryWithLock(action);
        }

        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.Discard();
            }
        }

        public void PumpAudio()
        {
            music.Pump();
        }

        public void FlushAudio()
        {
        }

        internal unsafe void Render(float* destination, int frames)
        {
            int count = Math.Min(frames * 2, mixBuffer.Length);
            Array.Clear(mixBuffer);
            music.MixInto(mixBuffer, count / 2);
            foreach (IPcmSource source in effects.Snapshot)
            {
                if (source.IsActive)
                {
                    source.MixInto(mixBuffer, count / 2);
                }
            }

            limiter.ProcessFloat32(mixBuffer.AsSpan(0, count), count / 2);
            for (int i = 0; i < count; i++)
            {
                destination[i] = mixBuffer[i];
            }
        }

        public void Dispose()
        {
            music.Dispose();
        }
    }
}
