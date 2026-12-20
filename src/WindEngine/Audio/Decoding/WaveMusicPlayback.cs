#nullable enable annotations
using WindEngine.Audio.Devices;
namespace WindEngine.Audio.Decoding
{
    public sealed class WaveMusicDecoder : IMusicDecoder
    {
        public string Format => "wav";

        public MusicPlayback Create(ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) => new WaveMusicPlayback(data, masterVolume, sampleRate);
    }

    internal sealed class WaveMusicPlayback : MusicPlayback
    {
        private readonly Pcm16SoundBuffer buffer;
        private int position;
        private bool disposed;
        public WaveMusicPlayback(ReadOnlyMemory<byte> data, Func<double> volume, int sampleRate) : base(volume, sampleRate)
        {
            buffer = WavPcmDecoder.Decode(data, new AudioFormat(sampleRate, StereoChannels)) ?? throw new InvalidDataException("Invalid or unsupported WAV music resource.");
            if (buffer.FrameCount == 0)
            {
                throw new InvalidDataException("Empty WAV music resource.");
            }
        }

        public override double GetPositionSeconds() => position / (double)OutputSampleRate;
        public override double GetDurationSeconds() => buffer.FrameCount / (double)OutputSampleRate;
        public override bool SetPositionSeconds(double seconds)
        {
            if (disposed || !double.IsFinite(seconds))
            {
                return false;
            }

            position = (int)(Math.Clamp(seconds, 0, GetDurationSeconds()) * OutputSampleRate);
            return true;
        }

        protected override void SeekForPlay(int offset)
        {
            BclCompat.ThrowIfDisposed(disposed, this);
            position = 0;
        }

        public override void MixInto(float[] destination, int frameCount)
        {
            if (!IsActive || disposed)
            {
                return;
            }

            if ((uint)frameCount > (uint)(destination.Length / StereoChannels))
            {
                throw new ArgumentOutOfRangeException(nameof(frameCount));
            }

            float gain = CurrentGain() / 32768f;
            ReadOnlySpan<short> samples = buffer.Samples;
            if (frameCount > 0 && position == buffer.FrameCount)
            {
                if (!Loop) { Stop(); return; }
                position = 0;
            }

            for (int frame = 0; frame < frameCount; frame++)
            {
                destination[frame * 2] += BclCompat.ReadAt(samples,position * 2) * gain;
                destination[frame * 2 + 1] += BclCompat.ReadAt(samples,position * 2 + 1) * gain;
                position++;
                if (position == buffer.FrameCount)
                {
                    if (Loop) position = 0;
                    else
                    {
                        Stop();
                        return;
                    }
                }
            }
        }

        public override void Dispose()
        {
            Stop();
            disposed = true;
        }
    }
}
