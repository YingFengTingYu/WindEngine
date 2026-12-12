using NLayer;
using WindEngine.Resources;

namespace WindEngine
{
    public sealed class Mp3MusicDecoder : IMusicDecoder
    {
        public string Format => "mp3";

        public MusicPlayback Create(int trackId, ReadOnlyMemory<byte> data, Func<double> masterVolume, int sampleRate) => new Mp3MusicPlayback(trackId, data, masterVolume, sampleRate);
    }

    internal sealed class Mp3MusicPlayback : MusicPlayback
    {
        private readonly Stream stream;
        private readonly MpegFile reader;
        private readonly float[] samples;
        private readonly int channels;
        private readonly int sampleRate;
        private readonly long totalFrames;
        private readonly double step;
        private int offset;
        private int count;
        private long position;
        private double fraction;
        private (float Left, float Right) current;
        private (float Left, float Right) next;
        private bool hasCurrent;
        private bool hasNext;
        private bool disposed;

        public Mp3MusicPlayback(int trackId, ReadOnlyMemory<byte> data, Func<double> volume, int outputSampleRate) : base(trackId, volume, outputSampleRate)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputSampleRate);
            stream = new ReadOnlyMemoryStream(data);
            try
            {
                reader = new MpegFile(stream);
                channels = reader.Channels;
                sampleRate = reader.SampleRate;
                if (channels is not (1 or 2) || sampleRate <= 0)
                {
                    throw new InvalidDataException("Invalid MP3 audio format.");
                }

                totalFrames = reader.Length / (sizeof(float) * channels);
                if (totalFrames <= 0)
                {
                    throw new InvalidDataException("Empty MP3 music resource.");
                }

                samples = new float[4096 * channels];
                step = sampleRate / (double)outputSampleRate;
                Prime();
                if (!hasCurrent)
                {
                    throw new InvalidDataException("MP3 music resource has no decodable frames.");
                }
            }
            catch
            {
                reader?.Dispose();
                stream.Dispose();
                throw;
            }
        }

        public override bool IsStream => true;

        public override double GetDurationSeconds() => totalFrames / (double)sampleRate;

        public override double GetPositionSeconds() => Math.Min(position + fraction, totalFrames) / sampleRate;

        public override bool SetPositionSeconds(double seconds)
        {
            if (disposed || !double.IsFinite(seconds))
            {
                return false;
            }

            Seek((long)(Math.Clamp(seconds, 0, GetDurationSeconds()) * sampleRate));
            return true;
        }

        public override void SetDecodePosition(int position)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // The engine's legacy decode offsets are PCM16 bytes; NLayer uses float PCM bytes.
            Seek(Math.Max(0, position) / (sizeof(short) * channels));
        }

        protected override void SeekForPlay(int offset)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (offset >= 0)
            {
                SetDecodePosition(offset);
            }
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

            float gain = CurrentGain();
            for (int frame = 0; frame < frameCount; frame++)
            {
                if (!hasCurrent)
                {
                    if (Loop)
                    {
                        Seek(0);
                    }

                    if (!hasCurrent)
                    {
                        Stop();
                        return;
                    }
                }

                var following = hasNext ? next : current;
                float weight = (float)fraction;
                int index = frame * StereoChannels;
                destination[index] += (current.Left + (following.Left - current.Left) * weight) * gain;
                destination[index + 1] += (current.Right + (following.Right - current.Right) * weight) * gain;

                fraction += step;
                while (fraction >= 1 && hasCurrent)
                {
                    fraction -= 1;
                    position++;
                    hasCurrent = hasNext;
                    current = next;
                    hasNext = hasCurrent && ReadFrame(out next);
                    if (!hasCurrent && Loop)
                    {
                        double remaining = fraction;
                        Seek(0);
                        fraction = remaining;
                    }
                }
            }
        }

        private void Seek(long frame)
        {
            position = Math.Min(frame, totalFrames);
            fraction = 0;
            if (position == totalFrames)
            {
                hasCurrent = hasNext = false;
                return;
            }

            int bytesPerFrame = sizeof(float) * channels;
            reader.Position = position * bytesPerFrame;
            // The MPEG seek can land on an earlier frame. Decode forward to the requested sample.
            long remaining = position - reader.Position / bytesPerFrame;
            while (remaining > 0)
            {
                int read = reader.ReadSamples(samples, 0, (int)Math.Min(remaining, samples.Length / channels) * channels);
                if (read < channels)
                {
                    hasCurrent = hasNext = false;
                    return;
                }

                remaining -= read / channels;
            }

            Prime();
        }

        private void Prime()
        {
            offset = count = 0;
            hasCurrent = ReadFrame(out current);
            hasNext = hasCurrent && ReadFrame(out next);
        }

        private bool ReadFrame(out (float Left, float Right) frame)
        {
            if (offset + channels > count)
            {
                offset = 0;
                count = reader.ReadSamples(samples, 0, samples.Length);
                if (count < channels)
                {
                    frame = default;
                    return false;
                }
            }

            float left = samples[offset];
            frame = (left, channels == 2 ? samples[offset + 1] : left);
            offset += channels;
            return true;
        }

        public override void Dispose()
        {
            if (!disposed)
            {
                Stop();
                disposed = true;
                reader.Dispose();
                stream.Dispose();
            }
        }
    }
}
