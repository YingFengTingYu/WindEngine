using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NVorbis;
using WindEngine.Resources;

namespace WindEngine
{
    public static class OggPcmDecoder
    {
        private const int DecodeBlockFrames = 8192;
        public static bool IsOgg(ReadOnlySpan<byte> data)
        {
            return data.Length >= 4 && data[..4].SequenceEqual("OggS"u8);
        }

        public static Pcm16SoundBuffer DecodeNative(ReadOnlyMemory<byte> encodedData)
        {
            return Decode(encodedData, null);
        }

        public static Pcm16SoundBuffer Decode(ReadOnlyMemory<byte> encodedData, AudioFormat targetFormat)
        {
            if (targetFormat.ChannelCount != 2)
            {
                throw new ArgumentException("The OGG decoder requires stereo output.", nameof(targetFormat));
            }

            return Decode(encodedData, (AudioFormat?)targetFormat);
        }

        private static Pcm16SoundBuffer Decode(ReadOnlyMemory<byte> encodedData, AudioFormat? targetFormat)
        {
            if (!IsOgg(encodedData.Span))
            {
                return null;
            }

            try
            {
                using Stream stream = CreateStream(encodedData);
                using VorbisReader reader = new(stream, true);
                int channels = reader.Channels;
                int sourceRate = reader.SampleRate;
                if (channels is not (1 or 2) || sourceRate <= 0)
                {
                    return null;
                }

                AudioFormat format = targetFormat ?? new AudioFormat(sourceRate, channels);
                short[] samples = DecodePcm16(reader, channels, sourceRate, format);
                if (samples.Length == 0)
                {
                    return null;
                }

                return new Pcm16SoundBuffer(samples, format, sourceRate);
            }
            catch (InvalidDataException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static Stream CreateStream(ReadOnlyMemory<byte> data)
        {
            if (MemoryMarshal.TryGetArray(data, out ArraySegment<byte> segment))
            {
                return new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false);
            }

            return new ReadOnlyMemoryStream(data);
        }

        private static short[] DecodePcm16(VorbisReader reader, int channels, int sourceRate, AudioFormat format)
        {
            int targetRate = format.SampleRate;
            int outputChannels = format.ChannelCount;
            // 不预读 TotalSamples：预扫描会改变截断 Ogg 的末尾解码行为。
            // 输出分块保存为 PCM16，结束后只合并一次，避免浮点列表反复扩容。
            List<short[]> outputBlocks = new();
            short[] output = new short[DecodeBlockFrames * outputChannels];
            int outputIndex = 0;
            // 每块保留上一块的末帧，跨块插值无需保存整段浮点 PCM。
            float[] source = new float[(DecodeBlockFrames + 1) * channels];
            double sourceStep = sourceRate / (double)targetRate;
            double sourcePosition = 0.0;
            int bufferStartFrame = 0;
            int retainedFrames = 0;
            int outputFrames = 0;
            while (true)
            {
                int samplesRead = reader.ReadSamples(source, retainedFrames * channels, DecodeBlockFrames * channels);
                int bufferedFrames = retainedFrames + samplesRead / channels;
                if (bufferedFrames == 0)
                {
                    break;
                }

                int sourceFrames = checked(bufferStartFrame + bufferedFrames);
                bool atEnd = samplesRead == 0;
                int finalOutputFrames = atEnd ? GetOutputFrameCount(sourceFrames, sourceRate, targetRate, outputChannels) : 0;
                while (atEnd ? outputFrames < finalOutputFrames : sourcePosition < sourceFrames - 1)
                {
                    int sourceFrame = Math.Min(sourceFrames - 1, (int)sourcePosition);
                    int nextSourceFrame = Math.Min(sourceFrames - 1, sourceFrame + 1);
                    float fraction = (float)(sourcePosition - sourceFrame);
                    int sourceIndex = (sourceFrame - bufferStartFrame) * channels;
                    int nextSourceIndex = (nextSourceFrame - bufferStartFrame) * channels;
                    float left = source[sourceIndex];
                    float nextLeft = source[nextSourceIndex];
                    if (outputIndex == output.Length)
                    {
                        outputBlocks.Add(output);
                        output = new short[DecodeBlockFrames * outputChannels];
                        outputIndex = 0;
                    }

                    output[outputIndex] = FloatToPcm16(left + (nextLeft - left) * fraction);
                    if (outputChannels == 2)
                    {
                        float right = channels == 1 ? left : source[sourceIndex + 1];
                        float nextRight = channels == 1 ? nextLeft : source[nextSourceIndex + 1];
                        output[outputIndex + 1] = FloatToPcm16(right + (nextRight - right) * fraction);
                    }

                    outputIndex += outputChannels;
                    outputFrames++;
                    sourcePosition += sourceStep;
                }

                if (atEnd)
                {
                    break;
                }

                Array.Copy(source, (bufferedFrames - 1) * channels, source, 0, channels);
                bufferStartFrame = sourceFrames - 1;
                retainedFrames = 1;
            }

            if (outputBlocks.Count == 0 && outputIndex == output.Length)
            {
                return output;
            }

            short[] result = new short[checked(outputFrames * outputChannels)];
            int offset = 0;
            foreach (short[] block in outputBlocks)
            {
                block.CopyTo(result, offset);
                offset += block.Length;
            }

            output.AsSpan(0, outputIndex).CopyTo(result.AsSpan(offset));
            return result;
        }

        private static int GetOutputFrameCount(long sourceFrames, int sourceRate, int targetRate, int channels)
        {
            double frames = Math.Ceiling(sourceFrames * (double)targetRate / sourceRate);
            if (frames < 0 || frames > Array.MaxLength / channels)
            {
                throw new InvalidDataException("The decoded sound is too large.");
            }

            return (int)frames;
        }

        private static short FloatToPcm16(float sample)
        {
            if (!float.IsFinite(sample))
            {
                return 0;
            }

            sample = Math.Clamp(sample, -1f, 1f);
            return sample <= -1f ? short.MinValue : (short)MathF.Round(sample * short.MaxValue);
        }
    }
}
