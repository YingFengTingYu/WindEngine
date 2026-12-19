using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using WindEngine;

namespace WindEngine.Platforms.visionOS.Audio
{
    internal sealed class LegacyAudioDevice : BufferedAudioDevice, IDisposable
    {
        protected override IMusicBus Music => music;
        private readonly BufferedPcmBus music;
        private readonly bool diagnostics;
        private readonly float[] mixBuffer = new float[2048];
        private readonly AudioOutputLimiter limiter = new AudioOutputLimiter(44100);
        public override AudioFormat MixFormat { get; } = new AudioFormat(44100, 2);

        internal LegacyAudioDevice(bool diagnostics)
        {
            this.diagnostics = diagnostics;
            music = new BufferedPcmBus(MixFormat, 2048, 11025, 22050, true);
        }

        private int buffers, audible, invalid;
        internal string Statistics => $"audio={Volatile.Read(ref buffers)} audible={Volatile.Read(ref audible)} invalid={Volatile.Read(ref invalid)}";

        internal void Render(Span<float> destination)
        {
            int count = Math.Min(destination.Length, mixBuffer.Length);
            Array.Clear(mixBuffer);
            MixInto(mixBuffer, count / 2);

            limiter.ProcessFloat32(mixBuffer.AsSpan(0, count), count / 2);
            mixBuffer.AsSpan(0, count).CopyTo(destination);
            destination[count..].Clear();
            if (!diagnostics) return;
            bool loud = false, bad = false;
            foreach (float value in destination)
            {
                bad |= !float.IsFinite(value);
                loud |= MathF.Abs(value) > 0.0001f;
            }
            Interlocked.Increment(ref buffers);
            if (bad) Interlocked.Increment(ref invalid);
            else if (loud) Interlocked.Increment(ref audible);
        }

        public void Dispose()
        {
            music.Dispose();
        }
    }
}
