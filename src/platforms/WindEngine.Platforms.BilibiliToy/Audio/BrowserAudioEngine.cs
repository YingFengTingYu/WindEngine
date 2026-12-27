using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.BilibiliToy.Audio
{
    internal sealed class BrowserAudioEngine : BufferedAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const int BytesPerFrame = Channels * sizeof(short);
        private const int PumpBlockFrames = 512;
        private const int TargetQueuedFrames = SampleRate / 5;
        private const int MaxPumpFrames = SampleRate / 4;
        private readonly IBrowserBridge platform;
        protected override IMusicBus Music => musicBus;
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private readonly byte[] pumpPcmBuffer = new byte[PumpBlockFrames * BytesPerFrame];
        private long lastPumpTime = Stopwatch.GetTimestamp();
        private readonly float[] mixBuffer = new float[PumpBlockFrames * Channels];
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

        public override AudioFormat MixFormat => new(SampleRate, Channels);

        private int nextOutput;
        public override IScheduledPcmOutput OpenScheduledOutput() => new BrowserPcmOutput(platform, ++nextOutput);

        public override void PumpAudio()
        {
            if (disposed || jsAudioFailed)
            {
                return;
            }

            long now = Stopwatch.GetTimestamp();
            double elapsedSeconds = Math.Min(1, Stopwatch.GetElapsedTime(lastPumpTime, now).TotalSeconds);
            lastPumpTime = now;
            estimatedQueuedFrames = Math.Max(0, estimatedQueuedFrames - (int)Math.Round(elapsedSeconds * SampleRate));
            int framesNeeded = TargetQueuedFrames - estimatedQueuedFrames;
            if (framesNeeded <= 0)
            {
                return;
            }

            framesNeeded = Math.Min(framesNeeded, MaxPumpFrames);
            while (framesNeeded > 0 && !jsAudioFailed)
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
            Array.Clear(mixBuffer, 0, sampleCount);
            MixInto(mixBuffer, frameCount);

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
