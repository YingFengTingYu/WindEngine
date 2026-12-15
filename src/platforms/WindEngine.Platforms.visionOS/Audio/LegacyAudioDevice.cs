using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using WindEngine;

namespace WindEngine.Platforms.iOS.Legacy.Audio
{
    internal sealed class LegacyAudioDevice : BufferedAudioDevice, IDisposable
    {
        protected override IMusicBus Music => music;
        private readonly BufferedPcmBus music;
        private readonly float[] mixBuffer = new float[2048];
        private readonly AudioOutputLimiter limiter = new AudioOutputLimiter(44100);
        public override AudioFormat MixFormat { get; } = new AudioFormat(44100, 2);

        internal LegacyAudioDevice()
        {
            music = new BufferedPcmBus(MixFormat, 2048, 11025, 22050, true);
        }

        internal unsafe void Render(float* destination, int frames)
        {
            int count = Math.Min(frames * 2, mixBuffer.Length);
            Array.Clear(mixBuffer);
            MixInto(mixBuffer, count / 2);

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
