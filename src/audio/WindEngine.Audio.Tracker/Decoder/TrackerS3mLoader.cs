#nullable enable
using System.Buffers.Binary;
using System.Text;

// S3M layout and effect mapping based on OpenMPT soundlib/Load_s3m.cpp and S3MTools.h.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. See the project's OpenMPT BSD-3-Clause notice.
namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class TrackerS3mLoader
    {
        private const int Rows = 64;
        private const int MaxSampleFrames = 16 * 1024 * 1024;
        private const int MaxDecodedSamples = 64 * 1024 * 1024;

        internal static Mo3Module Load(ReadOnlyMemory<byte> data)
        {
            ReadOnlySpan<byte> source = data.Span;
            ReadOnlySpan<byte> header = Slice(source, 0, 96);
            if (PortableLibraryCompat.ReadAt(header, 29) != 0x10 || !header.Slice(44, 4).SequenceEqual("SCRM"u8))
                throw Error("invalid header");
            int orderCount = U16(header, 32), sampleCount = U16(header, 34), patternCount = U16(header, 36);
            int version = U16(header, 40), encoding = U16(header, 42);
            bool panTable = PortableLibraryCompat.ReadAt(header, 53) == 0xFC;
            if (orderCount is < 1 or > 256 || sampleCount > 255 || patternCount is < 1 or > 254)
                throw Error("invalid order, sample or pattern count");
            if (encoding is not (1 or 2))
                throw Error($"unknown PCM representation {encoding}");
            ReadOnlySpan<byte> tables = Slice(source, 96, orderCount + (sampleCount + patternCount) * 2 + (panTable ? 32 : 0));
            byte[] orders = tables[..orderCount].ToArray();
            int playable = 0;
            foreach (byte order in orders)
            {
                if (order == 255)
                    break;
                if (order == 254)
                    continue;
                if (order >= patternCount)
                    throw Error($"order refers to absent pattern {order}");
                playable++;
            }
            if (playable == 0)
                throw Error("there are no playable orders");
            // The player's timeline scans the whole order array. Bytes after the first end marker are not orders.
            int firstEnd = Array.IndexOf(orders, (byte)255);
            if (firstEnd >= 0)
                Array.Resize(ref orders, firstEnd + 1);

            ReadOnlySpan<byte> settings = header.Slice(64, 32);
            int channels = 32;
            while (channels > 0 && PortableLibraryCompat.ReadAt(settings, channels - 1) == 255)
                channels--;
            if (channels == 0)
                throw Error("there are no enabled channels");
            byte[] volumes = new byte[channels], panning = new byte[channels];
            bool stereo = (PortableLibraryCompat.ReadAt(header, 51) & 0x80) != 0;
            for (int channel = 0; channel < channels; channel++)
            {
                int type = PortableLibraryCompat.ReadAt(settings, channel) & 0x7F;
                volumes[channel] = (PortableLibraryCompat.ReadAt(settings, channel) & 0x80) != 0 ? (byte)0 : (byte)64;
                int pan = stereo && type < 16 ? ((type & 8) != 0 ? 204 : 51) : 128;
                if (panTable && (PortableLibraryCompat.ReadAt(tables, tables.Length - 32 + channel) & 0x20) != 0)
                    pan = ((PortableLibraryCompat.ReadAt(tables, tables.Length - 32 + channel) & 15) * 256 + 8) / 15;
                panning[channel] = (byte)Math.Min(pan, 255); // 255 is expanded to 256 by the player.
            }

            Mo3Sample[] samples = new Mo3Sample[sampleCount];
            int remainingBudget = MaxDecodedSamples;
            for (int sample = 0; sample < sampleCount; sample++)
            {
                int pointer = U16(tables, orderCount + sample * 2) * 16;
                samples[sample] = pointer == 0 ? new Mo3Sample() : ReadSample(source, pointer, encoding == 1, ref remainingBudget);
            }

            Mo3Pattern[] patterns = new Mo3Pattern[patternCount];
            for (int pattern = 0; pattern < patternCount; pattern++)
            {
                int pointer = U16(tables, orderCount + (sampleCount + pattern) * 2) * 16;
                patterns[pattern] = ReadPattern(source, pointer, channels, settings);
            }

            int preamp = PortableLibraryCompat.ReadAt(header, 51) & 127;
            preamp = preamp == 0 ? 48 : Math.Max(16, preamp);
            int masterVolume = stereo ? preamp : (preamp * 8 + 5) / 11;
            return new Mo3Module
            {
                Name = Name(header[..28]),
                ModuleType = Mo3ModuleType.S3m,
                ChannelCount = channels,
                ChannelVolumes = volumes,
                ChannelPanning = panning,
                Flags = (U16(header, 38) & 0x40) != 0 || version == 0x1300 ? 4u : 0u,
                DefaultGlobalVolume = PortableLibraryCompat.ReadAt(header, 48) == 0 && version < 0x1320 ? 256 : Math.Min(64, (int)PortableLibraryCompat.ReadAt(header, 48)) * 4,
                DefaultSpeed = PortableLibraryCompat.ReadAt(header, 49) is 0 or 255 ? 6 : PortableLibraryCompat.ReadAt(header, 49),
                DefaultTempo = PortableLibraryCompat.ReadAt(header, 50) < 33 ? 125 : PortableLibraryCompat.ReadAt(header, 50),
                SamplePreAmp = masterVolume,
                Orders = orders,
                Patterns = Array.AsReadOnly(patterns),
                Samples = Array.AsReadOnly(samples),
            };
        }

        private static Mo3Sample ReadSample(ReadOnlySpan<byte> source, int pointer, bool signed, ref int budget)
        {
            ReadOnlySpan<byte> header = Slice(source, pointer, 80);
            string name = Name(header.Slice(48, 28));
            int volume = Math.Min(64, (int)PortableLibraryCompat.ReadAt(header, 28));
            uint sampleRate = U32(header, 32);
            sampleRate = sampleRate == 0 ? 8363u : Math.Max(1024u, sampleRate);
            if (PortableLibraryCompat.ReadAt(header, 0) == 0)
                return new Mo3Sample { Name = name };
            if (PortableLibraryCompat.ReadAt(header, 0) == 2 && header[76..].SequenceEqual("SCRI"u8))
                return new Mo3Sample { Name = name, OplPatch = header.Slice(16, 12).ToArray(), Compression = Mo3SampleCompression.Opl, C5Speed = sampleRate, Volume = volume, SourceBitDepth = 8 };
            if (PortableLibraryCompat.ReadAt(header, 0) != 1 || !header[76..].SequenceEqual("SCRS"u8))
                throw Error($"unsupported instrument type {PortableLibraryCompat.ReadAt(header, 0)} for '{name}'");
            uint frames = U32(header, 16);
            int channels = (PortableLibraryCompat.ReadAt(header, 31) & 2) != 0 ? 2 : 1;
            int bytes = (PortableLibraryCompat.ReadAt(header, 31) & 4) != 0 ? 2 : 1;
            if (frames > MaxSampleFrames || (ulong)frames * (uint)channels > (uint)budget)
                throw Error("decoded sample size limit exceeded");
            if (frames == 0)
                return new Mo3Sample { Name = name, Volume = volume, C5Speed = sampleRate };
            int length = (int)frames;
            budget -= length * channels;
            int payload = (PortableLibraryCompat.ReadAt(header, 13) << 20) | (U16(header, 14) << 4);
            short[] pcm = new short[length * channels];
            switch (PortableLibraryCompat.ReadAt(header, 30))
            {
                case 0:
                    ReadOnlySpan<byte> raw = Slice(source, payload, pcm.Length * bytes);
                    for (int channel = 0; channel < channels; channel++)
                    {
                        for (int frame = 0; frame < length; frame++)
                        {
                            int from = (channel * length + frame) * bytes;
                            pcm[frame * channels + channel] = bytes == 1
                                ? (short)((signed ? unchecked((sbyte)PortableLibraryCompat.ReadAt(raw, from)) : PortableLibraryCompat.ReadAt(raw, from) - 128) * 256)
                                : unchecked((short)(U16(raw, from) ^ (signed ? 0 : 0x8000)));
                        }
                    }
                    break;
                case 4 when bytes == 1 && channels == 1:
                    ReadOnlySpan<byte> packed = Slice(source, payload, 16 + (length + 1) / 2);
                    byte accum = 0;
                    for (int i = 0; i < length; i++)
                    {
                        int nibble = (PortableLibraryCompat.ReadAt(packed, 16 + i / 2) >> ((i & 1) * 4)) & 15;
                        accum = unchecked((byte)(accum + PortableLibraryCompat.ReadAt(packed, nibble)));
                        pcm[i] = (short)(unchecked((sbyte)accum) * 256);
                    }
                    break;
                default:
                    throw Error($"unsupported sample packing {PortableLibraryCompat.ReadAt(header, 30)} for '{name}'");
            }

            int loopStart = (int)Math.Min(frames, U32(header, 20));
            int loopEnd = (int)Math.Min(frames, U32(header, 24));
            return new Mo3Sample
            {
                Name = name,
                Data = pcm,
                Channels = channels,
                Volume = volume,
                C5Speed = sampleRate,
                SourceBitDepth = bytes * 8,
                LoopStart = loopStart,
                LoopEnd = loopEnd,
                LoopMode = (PortableLibraryCompat.ReadAt(header, 31) & 1) != 0 && loopEnd - loopStart >= 2 ? Mo3LoopMode.Forward : Mo3LoopMode.None,
                DeclaredLength = length,
                DecodedFrameCount = length,
            };
        }

        private static Mo3Pattern ReadPattern(ReadOnlySpan<byte> source, int pointer, int channels, ReadOnlySpan<byte> settings)
        {
            Mo3Cell[] cells = new Mo3Cell[Rows * channels];
            Array.Fill(cells, Mo3Cell.Empty);
            if (pointer == 0)
                return new Mo3Pattern(Rows, channels, cells);
            int declared = U16(Slice(source, pointer, 2), 0);
            // The packed byte count includes its own two bytes.
            if (declared < 2)
                throw Error("invalid packed pattern length");
            ReadOnlySpan<byte> pattern = Slice(source, pointer + 2, declared - 2);
            int cursor = 0;
            for (int row = 0; row < Rows;)
            {
                byte token = Take(pattern, ref cursor);
                if (token == 0)
                {
                    row++;
                    continue;
                }
                int channel = token & 31;
                bool use = channel < channels && (PortableLibraryCompat.ReadAt(settings, channel) & 0x80) == 0;
                int index = row * channels + channel;
                Mo3Cell cell = use ? cells[index] : Mo3Cell.Empty;
                if ((token & 32) != 0)
                {
                    byte note = Take(pattern, ref cursor), instrument = Take(pattern, ref cursor);
                    int semitone = note & 15;
                    int octave = note >> 4;
                    byte mapped = note == 254 ? (byte)255 : note < 0xF0 && semitone < 12 && octave < 10 ? (byte)(octave * 12 + semitone + 1) : (byte)0;
                    cell = cell with { Instrument = instrument, Note = mapped };
                }
                if ((token & 64) != 0)
                {
                    byte volume = Take(pattern, ref cursor);
                    cell = volume is >= 128 and <= 192
                        ? cell with { VolumeEffect = XmVolumeEffect.Panning, Volume = (byte)(volume - 128) }
                        : cell with { VolumeEffect = XmVolumeEffect.Volume, Volume = (byte)Math.Min(64, (int)volume) };
                }
                if ((token & 128) != 0)
                {
                    byte command = Take(pattern, ref cursor), parameter = Take(pattern, ref cursor);
                    XmEffect effect = ConvertEffect(command);
                    if (effect == XmEffect.PatternBreak)
                        parameter = (byte)((parameter >> 4) * 10 + (parameter & 15)); // S3M break rows are BCD.
                    cell = cell with { Effect = effect, Parameter = effect == XmEffect.None ? (byte)0 : parameter };
                }
                if (use)
                    cells[index] = cell;
            }
            return new Mo3Pattern(Rows, channels, cells);
        }

        private static XmEffect ConvertEffect(byte command) => command switch
        {
            1 => XmEffect.Speed, 2 => XmEffect.OrderJump, 3 => XmEffect.PatternBreak,
            4 => XmEffect.VolumeSlide, 5 => XmEffect.PortaDown, 6 => XmEffect.PortaUp,
            7 => XmEffect.TonePortamento, 8 => XmEffect.Vibrato, 9 => XmEffect.Tremor,
            10 => XmEffect.Arpeggio, 11 => XmEffect.VibratoVolumeSlide, 12 => XmEffect.TonePortamentoVolumeSlide,
            13 => XmEffect.ChannelVolume, 14 => XmEffect.ChannelVolumeSlide, 15 => XmEffect.SampleOffset,
            16 => XmEffect.PanningSlide, 17 => XmEffect.Retrigger, 18 => XmEffect.Tremolo,
            19 => XmEffect.S3mExtended, 20 => XmEffect.Tempo, 21 => XmEffect.FineVibrato,
            22 => XmEffect.GlobalVolume, 23 => XmEffect.GlobalVolumeSlide, 24 => XmEffect.Panning,
            25 => XmEffect.Panbrello, 26 or 28 => XmEffect.MidiMacro, _ => XmEffect.None,
        };

        private static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
        private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

        private static byte Take(ReadOnlySpan<byte> data, ref int cursor)
        {
            if (cursor >= data.Length)
                throw Error("truncated packed pattern");
            return PortableLibraryCompat.ReadAt(data, cursor++);
        }

        private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> source, int offset, int length)
        {
            if (offset < 0 || offset > source.Length || length < 0 || length > source.Length - offset)
                throw Error("truncated data or invalid offset");
            return source.Slice(offset, length);
        }

        private static string Name(ReadOnlySpan<byte> bytes)
        {
            int end = bytes.IndexOf((byte)0);
            return PortableLibraryCompat.Latin1.GetString(end >= 0 ? bytes[..end] : bytes).TrimEnd();
        }

        private static InvalidDataException Error(string message) => new($"S3M: {message}.");
    }
}
