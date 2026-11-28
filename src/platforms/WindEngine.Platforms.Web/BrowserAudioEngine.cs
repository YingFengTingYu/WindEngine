using WindEngine;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Web
{
    internal sealed class BrowserAudioEngine : IAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const int BytesPerFrame = Channels * sizeof(short);
        private const int PumpBlockFrames = 512;
        private const int TargetQueuedFrames = SampleRate / 5;
        private const int MaxPumpFrames = SampleRate / 4;
        private readonly IBrowserBridge platform;
        private readonly PcmSourceSet sounds = new();
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private readonly byte[] pumpPcmBuffer = new byte[PumpBlockFrames * BytesPerFrame];
        private DateTime lastPumpTime = DateTime.UtcNow;
        private float[] mixBuffer = new float[PumpBlockFrames * Channels];
        private int estimatedQueuedFrames;
        private bool disposed;
        private bool jsAudioFailed;
        public BrowserAudioEngine(IBrowserBridge platform)
        {
            this.platform = platform;
            AudioFormat mixFormat = new(SampleRate, Channels);
            musicBus = new BufferedPcmBus(mixFormat, PumpBlockFrames, PumpBlockFrames * 4, PumpBlockFrames * 8, false);
            limiter = new AudioOutputLimiter(SampleRate);
        }

        public AudioFormat MixFormat => new(SampleRate, Channels);

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.RegisterSource(source);
            }
            else
            {
                sounds.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.UnregisterSource(source);
            }
            else
            {
                sounds.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.WithLock(action);
            }
            else
            {
                sounds.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action)
        {
            return bus == AudioBus.Music ? musicBus.TryWithLock(action) : sounds.TryWithLock(action);
        }

        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.Discard();
            }
        }

        public void PumpAudio()
        {
            if (disposed || jsAudioFailed)
            {
                return;
            }

            musicBus.Pump();
            DateTime now = DateTime.UtcNow;
            double elapsedSeconds = Math.Clamp((now - lastPumpTime).TotalSeconds, 0.0, 1.0);
            lastPumpTime = now;
            estimatedQueuedFrames = Math.Max(0, estimatedQueuedFrames - (int)Math.Round(elapsedSeconds * SampleRate));
            int framesNeeded = TargetQueuedFrames - estimatedQueuedFrames;
            if (framesNeeded <= 0)
            {
                return;
            }

            framesNeeded = Math.Min(framesNeeded, MaxPumpFrames);
            while (framesNeeded > 0)
            {
                int frameCount = Math.Min(PumpBlockFrames, framesNeeded);
                musicBus.Pump();
                RenderPcm(frameCount, pumpPcmBuffer);
                int queuedFrames = QueuePcm(pumpPcmBuffer, frameCount);
                estimatedQueuedFrames = queuedFrames >= 0 ? queuedFrames : estimatedQueuedFrames + frameCount;
                framesNeeded -= frameCount;
            }
        }

        public void Flush()
        {
            estimatedQueuedFrames = 0;
            try
            {
                platform.FlushAudio();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Browser audio flush failed: {ex.Message}");
            }
        }

        public void FlushAudio()
        {
            Flush();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            musicBus.Dispose();
            Flush();
        }

        private void RenderPcm(int frameCount, byte[] pcm)
        {
            int sampleCount = frameCount * Channels;
            if (mixBuffer.Length < sampleCount)
            {
                mixBuffer = new float[sampleCount];
            }

            Array.Clear(mixBuffer, 0, sampleCount);
            musicBus.MixInto(mixBuffer, frameCount);
            ReadOnlySpan<IPcmSource> soundSnapshot = sounds.Snapshot;
            for (int i = 0; i < soundSnapshot.Length; i++)
            {
                soundSnapshot[i].MixInto(mixBuffer, frameCount);
            }

            Span<short> pcm16 = MemoryMarshal.Cast<byte, short>(pcm.AsSpan(0, frameCount * BytesPerFrame));
            limiter.ConvertToPcm16(mixBuffer.AsSpan(0, sampleCount), pcm16, frameCount);
        }

        private int QueuePcm(byte[] pcm, int frameCount)
        {
            try
            {
                return platform.QueueAudioPcm(pcm, frameCount);
            }
            catch (Exception ex)
            {
                jsAudioFailed = true;
                Console.Error.WriteLine($"Browser audio queue failed: {ex.Message}");
                return -1;
            }
        }
    }
}
