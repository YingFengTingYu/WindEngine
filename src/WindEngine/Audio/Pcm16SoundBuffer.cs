using System;

namespace WindEngine
{
    public readonly struct AudioFormat
    {
        public AudioFormat(int sampleRate, int channelCount)
        {
            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            }

            if (channelCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channelCount));
            }

            SampleRate = sampleRate;
            ChannelCount = channelCount;
        }

        public int SampleRate { get; }
        public int ChannelCount { get; }

        public int GetSampleCount(int frameCount)
        {
            return checked(frameCount * ChannelCount);
        }
    }

    public interface IAudioBuffer : IDisposable
    {
        int FrameCount { get; }
    }

    public sealed class Pcm16SoundBuffer : IAudioBuffer
    {
        private readonly short[] samples;
        public Pcm16SoundBuffer(short[] samples, AudioFormat format, int sourceSampleRate)
        {
            if (sourceSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceSampleRate));
            }

            Format = format;
            SourceSampleRate = sourceSampleRate;
            this.samples = samples ?? throw new ArgumentNullException(nameof(samples));
        }

        public AudioFormat Format { get; }
        public int SourceSampleRate { get; }
        public ReadOnlySpan<short> Samples => this.samples;
        public int FrameCount => this.samples.Length / Format.ChannelCount;

        public void Dispose()
        {
        }
    }
}
