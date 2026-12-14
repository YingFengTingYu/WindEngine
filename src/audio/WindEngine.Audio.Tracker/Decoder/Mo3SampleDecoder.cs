#nullable enable
using System;
using System.IO;
// MO3 delta/prediction decoding adapted from OpenMPT 0.8.7 Load_mo3.cpp.
// Copyright (c) 2004-2026, OpenMPT Project Developers and Contributors.
// Copyright (c) 1997-2003, Olivier Lapicque.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NLayer;
using NVorbis;

namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class Mo3SampleDecoder
    {
        public static (short[] Pcm, int DecodedFrames) Decode(ReadOnlyMemory<byte> payload, int length, Mo3SampleCompression compression, int delayBytes, int index, float[]? scratch = null, int channels = 1, int bitDepth = 16)
        {
            if (length == 0)
            {
                return (Array.Empty<short>(), 0);
            }

            try
            {
                switch (compression)
                {
                    case Mo3SampleCompression.None:
                        short[] raw = new short[checked(length * channels)];
                        for (int channel = 0; channel < channels; channel++)
                        {
                            for (int i = 0; i < length; i++)
                            {
                                int source = channel * length + i;
                                raw[i * channels + channel] = bitDepth == 16 ? BinaryPrimitives.ReadInt16LittleEndian(payload.Span.Slice(source * 2, 2)) : (short)(unchecked((sbyte)PortableLibraryCompat.ReadAt(payload.Span, source)) * 256);
                            }
                        }

                        return (raw, length);
                    case Mo3SampleCompression.Delta:
                    case Mo3SampleCompression.DeltaPrediction:
                        return (DecodeDelta(payload, length, compression == Mo3SampleCompression.DeltaPrediction, channels, bitDepth), length);
                    case Mo3SampleCompression.Vorbis:
                    case Mo3SampleCompression.SharedVorbis:
                        return DecodeVorbis(payload, length, scratch, channels, bitDepth);
                    case Mo3SampleCompression.Mpeg:
                        return DecodeMpeg(payload, length, delayBytes, scratch, channels);
                    default:
                        throw new Mo3FormatException("sample-codec", $"Unknown codec {compression}.");
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException && error is not StackOverflowException)
            {
                throw new Mo3FormatException("sample-decode", $"Sample {index + 1} ({compression}, {length} frames): {error.Message}", error);
            }
        }

        private static short[] DecodeDelta(ReadOnlyMemory<byte> payload, int length, bool prediction, int channels, int bitDepth)
        {
            if ((long)length * channels > (long)payload.Length * 4)
            {
                throw new Mo3FormatException("delta-size", "Compressed sample is too small for its declared frame count.");
            }

            Mo3ControlBits bits = new(new Mo3BinaryReader(payload));
            short[] output = new short[checked(length * channels)];
            int suffixBits = bitDepth / 2;
            int mask = bitDepth == 16 ? 65535 : 255;
            int minimum = bitDepth == 16 ? short.MinValue : sbyte.MinValue;
            int maximum = bitDepth == 16 ? short.MaxValue : sbyte.MaxValue;
            int previous = 0;
            int next = 0;
            // The bit width, previous sample and predictor continue across split stereo planes.
            for (int i = 0; i < output.Length; i++)
            {
                int value = 0;
                int groups = 0;
                do
                {
                    value = ((value << 1) + bits.Read()) & mask;
                    if (bitDepth == 16 && suffixBits < 5)
                    {
                        value = ((value << 1) + bits.Read()) & mask;
                    }

                    if (++groups > 32)
                    {
                        throw new Mo3FormatException("delta-code", "Excessive variable-length delta prefix.");
                    }
                }
                while (bits.Read() != 0);
                for (int j = 0; j < suffixBits; j++)
                {
                    value = ((value << 1) + bits.Read()) & mask;
                }

                int width = 1;
                if (value >= 4)
                {
                    width = bitDepth - 1;
                    while ((value & (1 << width)) == 0 && width > 1)
                    {
                        width--;
                    }
                }

                suffixBits = (suffixBits + width) >> 1;
                bool positive = (value & 1) != 0;
                value >>= 1;
                if (!positive)
                {
                    value = ~value;
                }

                int delta = bitDepth == 16 ? unchecked((short)value) : unchecked((sbyte)value);
                int decoded = delta + (prediction ? next : previous);
                decoded = bitDepth == 16 ? unchecked((short)decoded) : unchecked((sbyte)decoded);
                int destination = (i % length) * channels + i / length;
                output[destination] = (short)(bitDepth == 16 ? decoded : decoded * 256);
                if (prediction)
                {
                    next = Math.Clamp(decoded * 2 + (delta >> 1) - previous, minimum, maximum);
                }

                previous = decoded;
            }

            return output;
        }

        private static (short[], int) DecodeVorbis(ReadOnlyMemory<byte> payload, int length, float[]? scratch, int channels, int bitDepth)
        {
            using MemoryStream stream = OpenPayload(payload);
            using VorbisReader decoder = new(stream, false);
            if (decoder.Channels != channels)
            {
                throw new Mo3FormatException("vorbis-channels", $"Expected {channels} channels, got {decoder.Channels}.");
            }

            decoder.ClipSamples = false;
            if (decoder.TotalSamples < length || decoder.TotalSamples > 16 * 1024 * 1024)
            {
                throw new Mo3FormatException("vorbis-length", $"Declared {length} frames, Vorbis granule position reports {decoder.TotalSamples}.");
            }

            (short[] pcm, int decoded) = ReadPcm(checked(length * channels), 0, checked((int)decoder.TotalSamples * channels), MidpointRounding.AwayFromZero, buffer => decoder.ReadSamples(buffer, 0, buffer.Length), scratch, bitDepth);
            return (pcm, decoded / channels);
        }

        private static (short[], int) DecodeMpeg(ReadOnlyMemory<byte> payload, int length, int delayBytes, float[]? scratch, int channels)
        {
            if (delayBytes % (sizeof(short) * channels) != 0)
            {
                throw new Mo3FormatException("mpeg-delay", $"Byte delay {delayBytes} is not aligned to {channels}-channel int16 frames.");
            }

            payload = NormalizeMpegInfoFrame(payload, ref delayBytes);
            using MemoryStream stream = OpenPayload(payload);
            using MpegFile decoder = new(stream);
            if (decoder.Channels != channels)
            {
                throw new Mo3FormatException("mpeg-profile", $"Expected {channels} channels, got {decoder.Channels}.");
            }

            int delayFrames = delayBytes / sizeof(short);
            // Frame padding is allowed, but never silently truncate insufficient decoded data.
            (short[] pcm, int decoded) = ReadPcm(checked(length * channels), delayFrames, checked((length + 2304) * channels + delayFrames), MidpointRounding.ToEven, buffer => decoder.ReadSamples(buffer, 0, buffer.Length), scratch);
            return (pcm, decoded / channels);
        }

        internal static (short[], int) ReadPcm(int length, int skip, int maximumDecodedFrames, MidpointRounding rounding, Func<float[], int> read, float[]? scratch = null, int bitDepth = 16)
        {
            short[] output = new short[length];
            float[] buffer = scratch ?? new float[4096];
            int total = 0;
            int copied = 0;
            while (true)
            {
                int count = read(buffer);
                if (count == 0)
                {
                    break;
                }

                if (count < 0 || count > buffer.Length || (long)total + count > maximumDecodedFrames)
                {
                    throw new Mo3FormatException("decoded-length", $"Decoded sample exceeds the expected frame bound {maximumDecodedFrames}.");
                }

                // Validate delay and trailing padding too: neither may conceal damaged PCM.
                int start = Math.Min(count, Math.Max(0, skip - total));
                int usable = Math.Min(count - start, length - copied);
                Mo3PcmConverter.ValidateFinite(buffer.AsSpan(0, start));
                if (bitDepth == 16)
                {
                    Mo3PcmConverter.Convert(buffer.AsSpan(start, usable), output.AsSpan(copied, usable), rounding);
                }
                else
                {
                    Mo3PcmConverter.ValidateFinite(buffer.AsSpan(start, usable));
                    for (int i = 0; i < usable; i++)
                    {
                        int value = (int)MathF.Round(Math.Clamp(buffer[start + i], -1, 1) * 128, rounding);
                        output[copied + i] = (short)(Math.Clamp(value, -128, 127) * 256);
                    }
                }

                Mo3PcmConverter.ValidateFinite(buffer.AsSpan(start + usable, count - start - usable));
                copied += usable;
                total += count;
            }

            if (copied != length)
            {
                throw new Mo3FormatException("decoded-length", $"Need {length} frames after skipping {skip}; decoder produced {total} frames ({copied} usable).");
            }

            return (output, total);
        }

        internal static MemoryStream OpenPayload(ReadOnlyMemory<byte> payload)
        {
            if (MemoryMarshal.TryGetArray(payload, out ArraySegment<byte> segment))
            {
                // Stream offsets and length are relative to this sample, including seek-to-end.
                // Exposing the complete MO3 array would let a damaged codec read adjacent samples.
                return new MemoryStream(segment.Array!, segment.Offset, segment.Count, false);
            }

            return new MemoryStream(payload.ToArray(), false);
        }

        private static ReadOnlyMemory<byte> NormalizeMpegInfoFrame(ReadOnlyMemory<byte> payload, ref int delayBytes)
        {
            ReadOnlySpan<byte> data = payload.Span;
            if (data.Length < 4 || PortableLibraryCompat.ReadAt(data, 0) != 0xFF || (PortableLibraryCompat.ReadAt(data, 1) & 0xE0) != 0xE0)
            {
                throw new Mo3FormatException("mpeg-profile", "Expected an MPEG frame header.");
            }

            int version = (PortableLibraryCompat.ReadAt(data, 1) >> 3) & 3;
            int layer = (PortableLibraryCompat.ReadAt(data, 1) >> 1) & 3;
            int rateIndex = (PortableLibraryCompat.ReadAt(data, 2) >> 2) & 3;
            if (version == 1 || layer != 1 || rateIndex == 3)
            {
                throw new Mo3FormatException("mpeg-profile", "Expected MPEG-1/2/2.5 Layer III.");
            }

            int bitrateIndex = PortableLibraryCompat.ReadAt(data, 2) >> 4;
            ReadOnlySpan<int> bitrates = version == 3 ? [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320] : [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
            if (bitrateIndex == 0 || bitrateIndex >= bitrates.Length)
            {
                throw new Mo3FormatException("mpeg-profile", "Free-format or invalid MPEG bit rate is unsupported.");
            }

            ReadOnlySpan<int> rates = [44100, 48000, 32000];
            int rate = PortableLibraryCompat.ReadAt(rates, rateIndex) >> (version == 3 ? 0 : version == 2 ? 1 : 2);
            int frameSize = (version == 3 ? 144000 : 72000) * PortableLibraryCompat.ReadAt(bitrates, bitrateIndex) / rate + ((PortableLibraryCompat.ReadAt(data, 2) >> 1) & 1);
            if (frameSize > data.Length)
            {
                throw new Mo3FormatException("mpeg-profile", "Truncated first MPEG frame.");
            }

            bool mono = (PortableLibraryCompat.ReadAt(data, 3) & 0xC0) == 0xC0;
            int infoOffset = 4 + (version == 3 ? (mono ? 17 : 32) : (mono ? 9 : 17));
            int frameDelay = (version == 3 ? 1152 : 576) * 2 * (mono ? 1 : 2);
            bool emptySideInfo = infoOffset >= 6 && data.Slice(6, infoOffset - 6).IndexOfAnyExcept((byte)0) < 0;
            if (emptySideInfo && infoOffset + 4 <= frameSize && (data.Slice(infoOffset, 4).SequenceEqual("Xing"u8) || data.Slice(infoOffset, 4).SequenceEqual("Info"u8)))
            {
                if (delayBytes < frameDelay)
                {
                    throw new Mo3FormatException("mpeg-delay", "Info-frame delay exceeds the MO3 encoder delay.");
                }

                delayBytes -= frameDelay;
                return payload.Slice(frameSize);
            }

            return payload;
        }
    }
}
