using NVorbis;
using System;
using System.IO;
using System.Runtime.InteropServices;
using WindEngine.Resources;

namespace WindEngine
{
    internal sealed class VorbisMusicPlayback : MusicPlayback
    {
        private const int BassPcmBytesPerSample = sizeof(short);
        private readonly ReadOnlyMemory<byte> data;
        private VorbisReader reader;
        private float[] sourceBuffer = [];
        private int sourceBufferOffset;
        private int sourceBufferCount;
        private int sourceChannels;
        private double sourceStep = 1.0;
        private double sourceAccumulator;
        private float sourceLeft;
        private float sourceRight;
        private bool hasSourceFrame;
        private bool disposed;
        public VorbisMusicPlayback(int songId, ReadOnlyMemory<byte> data, Func<double> globalVolumeProvider, int outputSampleRate) : base(songId, globalVolumeProvider, outputSampleRate)
        {
            this.data = data;
            CreateReader(0);
        }

        public override bool IsStream => true;

        public override double GetPositionSeconds()
        {
            return this.reader == null || this.reader.SampleRate <= 0 ? 0.0 : Math.Max(0.0, (this.reader.SamplePosition - (this.sourceBufferCount - this.sourceBufferOffset) / this.sourceChannels - (this.hasSourceFrame ? 1 : 0) + this.sourceAccumulator) / this.reader.SampleRate);
        }

        public override double GetDurationSeconds()
        {
            return this.reader == null || this.reader.SampleRate <= 0 ? 0.0 : Math.Max(0.0, this.reader.TotalSamples / (double)this.reader.SampleRate);
        }

        public override bool SetPositionSeconds(double seconds)
        {
            if (!double.IsFinite(seconds) || this.reader == null || this.reader.TotalSamples <= 0)
            {
                return false;
            }

            double sample = Math.Clamp(seconds, 0, GetDurationSeconds()) * this.reader.SampleRate;
            long target = Math.Min((long)sample, this.reader.TotalSamples - 1);
            long anchor = target;
            long backoff = this.reader.SampleRate;
            while (true)
            {
                try
                {
                    this.reader.SamplePosition = anchor;
                    break;
                }
                catch (InvalidDataException) when (anchor > 0)
                {
                    // 部分 Ogg 的末页裁剪使 granule 索引无法直接定位；从前页解码到目标。
                    anchor = Math.Max(0, target - backoff);
                    backoff = Math.Min(target, backoff * 2);
                }
            }

            long remaining = target - anchor;
            while (remaining > 0)
            {
                int samples = (int)Math.Min(remaining, this.sourceBuffer.Length / this.sourceChannels) * this.sourceChannels;
                int read = this.reader.ReadSamples(this.sourceBuffer, 0, samples);
                if (read == 0)
                {
                    ResetDecoderState();
                    return false;
                }

                remaining -= read / this.sourceChannels;
            }

            ResetDecoderState();
            return true;
        }

        public override void MixInto(float[] destination, int frameCount)
        {
            if (!IsPlaying || IsPaused || this.disposed)
            {
                return;
            }

            float gain = CurrentGain();
            for (int frame = 0; frame < frameCount; frame++)
            {
                if (!ReadOutputFrame(out float left, out float right))
                {
                    Stop();
                    return;
                }

                if (gain > 0f)
                {
                    int index = frame * StereoChannels;
                    destination[index] += left * gain;
                    destination[index + 1] += right * gain;
                }
            }
        }

        public override void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.reader?.Dispose();
            this.reader = null;
        }

        public override void SetDecodePosition(int position)
        {
            if (this.reader == null)
            {
                CreateReaderAtDecodePosition(position);
                return;
            }

            long samplePosition = DecodeByteOffsetToSamplePosition(position);
            if (this.reader.TotalSamples > 0)
            {
                samplePosition = Math.Min(samplePosition, this.reader.TotalSamples - 1);
            }

            this.reader.SamplePosition = samplePosition;
            ResetDecoderState();
        }

        protected override void SeekForPlay(int offset)
        {
            if (offset >= 0 || this.reader == null)
            {
                CreateReaderAtDecodePosition(Math.Max(0, offset));
            }
        }

        private void CreateReaderAtDecodePosition(int decodePosition)
        {
            CreateReader(0);
            if (decodePosition > 0)
            {
                SetDecodePosition(decodePosition);
            }
        }

        private void CreateReader(long samplePosition)
        {
            this.reader?.Dispose();
            Stream stream;
            if (MemoryMarshal.TryGetArray(this.data, out ArraySegment<byte> segment))
            {
                stream = new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false);
            }
            else
            {
                stream = new ReadOnlyMemoryStream(this.data);
            }

            this.reader = new VorbisReader(stream, true)
            {
                ClipSamples = false
            };
            this.sourceChannels = Math.Max(1, this.reader.Channels);
            this.sourceBuffer = new float[this.sourceChannels * 4096];
            this.sourceStep = this.reader.SampleRate / (double)OutputSampleRate;
            if (samplePosition > 0)
            {
                this.reader.SamplePosition = Math.Min(samplePosition, Math.Max(0, this.reader.TotalSamples - 1));
            }

            ResetDecoderState();
        }

        private long DecodeByteOffsetToSamplePosition(int position)
        {
            int bytesPerFrame = Math.Max(1, this.sourceChannels) * BassPcmBytesPerSample;
            return Math.Max(0L, position) / bytesPerFrame;
        }

        private void ResetDecoderState()
        {
            this.sourceBufferOffset = 0;
            this.sourceBufferCount = 0;
            this.sourceAccumulator = 0.0;
            this.hasSourceFrame = ReadNextSourceFrame();
        }

        private bool ReadOutputFrame(out float left, out float right)
        {
            left = 0f;
            right = 0f;
            if (!this.hasSourceFrame)
            {
                return false;
            }

            left = this.sourceLeft;
            right = this.sourceRight;
            this.sourceAccumulator += this.sourceStep;
            while (this.sourceAccumulator >= 1.0)
            {
                this.sourceAccumulator -= 1.0;
                if (!ReadNextSourceFrame())
                {
                    this.hasSourceFrame = false;
                    break;
                }
            }

            return true;
        }

        private bool ReadNextSourceFrame()
        {
            bool restarted = false;
            while (this.sourceBufferOffset + this.sourceChannels > this.sourceBufferCount)
            {
                this.sourceBufferCount = this.reader.ReadSamples(this.sourceBuffer, 0, this.sourceBuffer.Length);
                this.sourceBufferOffset = 0;
                if (this.sourceBufferCount >= this.sourceChannels)
                {
                    break;
                }

                if (!Loop || restarted)
                {
                    return false;
                }

                this.reader.SamplePosition = 0;
                restarted = true;
            }

            this.sourceLeft = this.sourceBuffer[this.sourceBufferOffset];
            this.sourceRight = this.sourceChannels > 1 ? this.sourceBuffer[this.sourceBufferOffset + 1] : this.sourceLeft;
            this.sourceBufferOffset += this.sourceChannels;
            return true;
        }
    }
}
