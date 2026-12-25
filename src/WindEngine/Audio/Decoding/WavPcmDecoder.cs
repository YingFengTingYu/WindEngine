#nullable enable annotations
using WindEngine.Audio.Devices;
using System;
using System.Buffers.Binary;

namespace WindEngine.Audio.Decoding
{
    public static class WavPcmDecoder
    {
        public static Pcm16SoundBuffer? DecodeNative(ReadOnlyMemory<byte> encodedData)
        {
            return Decode(encodedData, null);
        }

        public static Pcm16SoundBuffer? Decode(ReadOnlyMemory<byte> encodedData, AudioFormat targetFormat)
        {
            if (targetFormat.ChannelCount != 2)
            {
                throw new ArgumentException("The WAV decoder requires stereo output.", nameof(targetFormat));
            }

            return Decode(encodedData, (AudioFormat?)targetFormat);
        }

        private static Pcm16SoundBuffer Decode(ReadOnlyMemory<byte> encodedData, AudioFormat? targetFormat)
        {
            ReadOnlySpan<byte> data = encodedData.Span;
            if (data.Length < 44 || !data[..4].SequenceEqual("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
            {
                return null;
            }

            int offset = 12;
            int format = 0;
            int channels = 0;
            int sampleRate = 0;
            int blockAlign = 0;
            int bitsPerSample = 0;
            int samplesPerBlock = 0;
            uint factFrameCount = 0;
            int dataOffset = -1;
            int dataSize = 0;
            short[] coefficients1 = null;
            short[] coefficients2 = null;
            while (offset + 8 <= data.Length)
            {
                ReadOnlySpan<byte> chunkId = data.Slice(offset, 4);
                int chunkSize = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 4, 4));
                int chunkData = offset + 8;
                if (chunkSize < 0 || chunkSize > data.Length - chunkData)
                {
                    break;
                }

                if (chunkId.SequenceEqual("fmt "u8) && chunkSize >= 16)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkData, 2));
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkData + 2, 2));
                    sampleRate = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(chunkData + 4, 4));
                    blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkData + 12, 2));
                    bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkData + 14, 2));
                    if (format == 2 && chunkSize >= 22)
                    {
                        samplesPerBlock = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkData + 18, 2));
                        int coefficientCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(chunkData + 20, 2));
                        int coefficientOffset = chunkData + 22;
                        if (coefficientCount > 0 && coefficientOffset + coefficientCount * 4 <= chunkData + chunkSize)
                        {
                            coefficients1 = new short[coefficientCount];
                            coefficients2 = new short[coefficientCount];
                            for (int i = 0; i < coefficientCount; i++)
                            {
                                coefficients1[i] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(coefficientOffset + i * 4, 2));
                                coefficients2[i] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(coefficientOffset + i * 4 + 2, 2));
                            }
                        }
                    }
                }
                else if (chunkId.SequenceEqual("fact"u8) && chunkSize >= sizeof(uint))
                {
                    factFrameCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(chunkData, sizeof(uint)));
                }
                else if (chunkId.SequenceEqual("data"u8))
                {
                    dataOffset = chunkData;
                    dataSize = chunkSize;
                }

                offset = chunkData + chunkSize + (chunkSize & 1);
            }

            if (format is not (1 or 2 or 3) || channels <= 0 || sampleRate <= 0 || blockAlign <= 0 || bitsPerSample <= 0 || dataOffset < 0 || dataSize <= 0)
            {
                return null;
            }

            AudioFormat outputFormat = targetFormat ?? new AudioFormat(sampleRate, Math.Min(channels, 2));
            if (format == 2)
            {
                return DecodeMsAdpcm(data, dataOffset, dataSize, channels, sampleRate, blockAlign, samplesPerBlock, factFrameCount, coefficients1, coefficients2, outputFormat);
            }

            if (format == 1 ? bitsPerSample is not (8 or 16 or 24 or 32) : bitsPerSample != 32)
            {
                return null;
            }

            int bytesPerSample = bitsPerSample / 8;
            if (bytesPerSample <= 0 || blockAlign < channels * bytesPerSample)
            {
                return null;
            }

            int sourceFrames = dataSize / blockAlign;
            if (sourceFrames <= 0)
            {
                return null;
            }

            return new Pcm16SoundBuffer(DecodePcmToPcm16(data, dataOffset, format, channels, bitsPerSample, bytesPerSample, blockAlign, sampleRate, sourceFrames, outputFormat), outputFormat, sampleRate);
        }

        private static short[] DecodePcmToPcm16(ReadOnlySpan<byte> data, int dataOffset, int format, int channels, int bitsPerSample, int bytesPerSample, int blockAlign, int sourceRate, int sourceFrames, AudioFormat targetFormat)
        {
            int targetSampleRate = targetFormat.SampleRate;
            int outputChannels = targetFormat.ChannelCount;
            int outputFrames = sourceRate == targetSampleRate ? sourceFrames : Math.Max(1, (int)Math.Ceiling(sourceFrames * (double)targetSampleRate / sourceRate));
            short[] output = new short[checked(outputFrames * outputChannels)];
            double sourceStep = sourceRate / (double)targetSampleRate;
            double sourcePosition = 0.0;
            for (int frame = 0; frame < outputFrames; frame++)
            {
                int sourceFrame = Math.Min(sourceFrames - 1, (int)sourcePosition);
                int nextSourceFrame = Math.Min(sourceFrames - 1, sourceFrame + 1);
                float fraction = (float)(sourcePosition - sourceFrame);
                int sourceOffset = dataOffset + sourceFrame * blockAlign;
                int nextSourceOffset = dataOffset + nextSourceFrame * blockAlign;
                float left = ReadSample(data, sourceOffset, format, bitsPerSample);
                float nextLeft = ReadSample(data, nextSourceOffset, format, bitsPerSample);
                int outputOffset = frame * outputChannels;
                output[outputOffset] = Pcm16SoundBuffer.Quantize(left + (nextLeft - left) * fraction);
                if (outputChannels == 2)
                {
                    float right = channels > 1 ? ReadSample(data, sourceOffset + bytesPerSample, format, bitsPerSample) : left;
                    float nextRight = channels > 1 ? ReadSample(data, nextSourceOffset + bytesPerSample, format, bitsPerSample) : nextLeft;
                    output[outputOffset + 1] = Pcm16SoundBuffer.Quantize(right + (nextRight - right) * fraction);
                }

                sourcePosition += sourceStep;
            }

            return output;
        }

        internal static Pcm16SoundBuffer DecodeMsAdpcm(ReadOnlySpan<byte> data, int dataOffset, int dataSize, int channels, int sampleRate, int blockAlign, int samplesPerBlock, uint factFrameCount, short[] coefficients1, short[] coefficients2, AudioFormat targetFormat)
        {
            if (channels is not (1 or 2) || sampleRate <= 0 || blockAlign <= 0 || samplesPerBlock < 2 || coefficients1 == null || coefficients2 == null || coefficients1.Length == 0 || coefficients1.Length != coefficients2.Length)
            {
                return null;
            }

            int blockHeaderSize = channels * 7;
            if (blockAlign < blockHeaderSize)
            {
                return null;
            }

            int maxBlocks = (dataSize + blockAlign - 1) / blockAlign;
            short[] source = new short[checked(maxBlocks * samplesPerBlock * channels)];
            int framesWritten = 0;
            int dataEnd = dataOffset + dataSize;
            int[] predictor = new int[channels];
            int[] delta = new int[channels];
            int[] sample1 = new int[channels];
            int[] sample2 = new int[channels];
            for (int blockOffset = dataOffset; blockOffset < dataEnd; blockOffset += blockAlign)
            {
                int blockEnd = Math.Min(blockOffset + blockAlign, dataEnd);
                if (blockEnd - blockOffset < blockHeaderSize)
                {
                    break;
                }

                int position = blockOffset;
                for (int channel = 0; channel < channels; channel++)
                {
                    predictor[channel] = BclCompat.ReadAt(data,position++);
                    if (predictor[channel] < 0 || predictor[channel] >= coefficients1.Length)
                    {
                        predictor[channel] = 0;
                    }
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    delta[channel] = Math.Max(16, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(data.Slice(position, 2))));
                    position += 2;
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    sample1[channel] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(position, 2));
                    position += 2;
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    sample2[channel] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(position, 2));
                    position += 2;
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    source[framesWritten * channels + channel] = (short)sample2[channel];
                    source[(framesWritten + 1) * channels + channel] = (short)sample1[channel];
                }

                int decodedNibbles = 0;
                int targetNibbles = (samplesPerBlock - 2) * channels;
                while (position < blockEnd && decodedNibbles < targetNibbles)
                {
                    byte packed = BclCompat.ReadAt(data,position++);
                    DecodeMsAdpcmNibble(source, framesWritten, channels, coefficients1, coefficients2, predictor, delta, sample1, sample2, packed >> 4, decodedNibbles++);
                    if (decodedNibbles >= targetNibbles)
                    {
                        break;
                    }

                    DecodeMsAdpcmNibble(source, framesWritten, channels, coefficients1, coefficients2, predictor, delta, sample1, sample2, packed & 0x0f, decodedNibbles++);
                }

                framesWritten += 2 + decodedNibbles / channels;
            }

            if (framesWritten <= 0)
            {
                return null;
            }

            if (factFrameCount > 0 && factFrameCount < framesWritten)
            {
                framesWritten = (int)factFrameCount;
            }

            if (sampleRate == targetFormat.SampleRate && channels == targetFormat.ChannelCount)
            {
                Array.Resize(ref source, framesWritten * channels);
            }
            else
            {
                source = ResampleToPcm16(source, sampleRate, framesWritten, channels, targetFormat);
            }

            return new Pcm16SoundBuffer(source, targetFormat, sampleRate);
        }

        private static void DecodeMsAdpcmNibble(short[] source, int frameBase, int channels, short[] coefficients1, short[] coefficients2, int[] predictor, int[] delta, int[] sample1, int[] sample2, int nibble, int decodedNibbles)
        {
            int channel = decodedNibbles % channels;
            int frame = frameBase + 2 + decodedNibbles / channels;
            int signedNibble = nibble >= 8 ? nibble - 16 : nibble;
            int prediction = ((sample1[channel] * coefficients1[predictor[channel]] + sample2[channel] * coefficients2[predictor[channel]]) >> 8) + signedNibble * delta[channel];
            prediction = Math.Clamp(prediction, short.MinValue, short.MaxValue);
            sample2[channel] = sample1[channel];
            sample1[channel] = prediction;
            delta[channel] = Math.Max(16, BclCompat.ReadAt(AdaptationTable,nibble) * delta[channel] >> 8);
            source[frame * channels + channel] = (short)prediction;
        }

        internal static float ReadSample(ReadOnlySpan<byte> data, int offset, int format, int bitsPerSample)
        {
            if (format == 3 && bitsPerSample == 32)
            {
                return BclCompat.ReadSingleLittleEndian(data.Slice(offset, 4));
            }

            return bitsPerSample switch
            {
                8 => (BclCompat.ReadAt(data,offset) - 128) / 128f,
                16 => BinaryPrimitives.ReadInt16LittleEndian(data.Slice(offset, 2)) / 32768f,
                24 => ReadInt24(data, offset) / 8388608f,
                32 => BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4)) / 2147483648f,
                _ => 0f
            };
        }

        private static int ReadInt24(ReadOnlySpan<byte> data, int offset)
        {
            int value = BclCompat.ReadAt(data,offset) | (BclCompat.ReadAt(data,offset + 1) << 8) | (BclCompat.ReadAt(data,offset + 2) << 16);
            if ((value & 0x800000) != 0)
            {
                value |= unchecked((int)0xFF000000);
            }

            return value;
        }

        private static short[] ResampleToPcm16(short[] source, int sourceRate, int sourceFrames, int sourceChannels, AudioFormat targetFormat)
        {
            int targetSampleRate = targetFormat.SampleRate;
            int outputChannels = targetFormat.ChannelCount;
            int outputFrames = sourceRate == targetSampleRate ? sourceFrames : Math.Max(1, (int)Math.Ceiling(sourceFrames * (double)targetSampleRate / sourceRate));
            short[] output = new short[checked(outputFrames * outputChannels)];
            double step = sourceRate / (double)targetSampleRate;
            double sourcePosition = 0.0;
            for (int frame = 0; frame < outputFrames; frame++)
            {
                int sourceFrame = Math.Min(sourceFrames - 1, (int)sourcePosition);
                int nextSourceFrame = Math.Min(sourceFrames - 1, sourceFrame + 1);
                float fraction = (float)(sourcePosition - sourceFrame);
                int sourceIndex = sourceFrame * sourceChannels;
                int nextSourceIndex = nextSourceFrame * sourceChannels;
                int outputIndex = frame * outputChannels;
                output[outputIndex] = InterpolatePcm16(source[sourceIndex], source[nextSourceIndex], fraction);
                if (outputChannels == 2)
                {
                    int rightChannel = sourceChannels - 1;
                    output[outputIndex + 1] = InterpolatePcm16(source[sourceIndex + rightChannel], source[nextSourceIndex + rightChannel], fraction);
                }

                sourcePosition += step;
            }

            return output;
        }

        private static short InterpolatePcm16(short first, short second, float fraction)
        {
            int sample = (int)MathF.Round(first + (second - first) * fraction);
            return (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
        }

        private static ReadOnlySpan<int> AdaptationTable => [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];
    }
}
