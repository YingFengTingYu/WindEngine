using WindEngine.Audio.Devices;
using System;

namespace WindEngine.Audio.Decoding
{
    public sealed class Pcm16SoundBuffer
    {
        private readonly short[] samples;
        public Pcm16SoundBuffer(short[] samples, AudioFormat format, int sourceSampleRate)
        {
            if (sourceSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceSampleRate));
            }

            ArgumentNullException.ThrowIfNull(samples);
            if (format.ChannelCount is not (1 or 2) || samples.Length % format.ChannelCount != 0)
                throw new ArgumentException("PCM16 requires complete mono or stereo frames.", nameof(format));
            Format = format;
            SourceSampleRate = sourceSampleRate;
            this.samples = samples;
        }

        internal static short Quantize(float sample)
        {
            if (!float.IsFinite(sample))
            {
                return 0;
            }

            sample = Math.Clamp(sample, -1f, 1f);
            return sample <= -1f ? short.MinValue : (short)MathF.Round(sample * short.MaxValue);
        }

        public AudioFormat Format { get; }
        public int SourceSampleRate { get; }
        public ReadOnlySpan<short> Samples => this.samples;
        public int FrameCount => this.samples.Length / Format.ChannelCount;
    }
}
