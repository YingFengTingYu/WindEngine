#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace WindEngine.Audio.Tracker.Decoder
{
    // Format and IT214/215 decoding reference: OpenMPT, soundlib/Load_it.cpp,
    // ITTools.cpp and ITCompression.cpp (libopenmpt-0.8.7, BSD-3-Clause;
    // Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
    // Copyright (c) 1997-2003 Olivier Lapicque;
    // see licenses/components/Mo3/LICENSE.OpenMPT.txt).
    internal static class TrackerItLoader
    {
        private const int HeaderSize = 192;
        private const int ChannelCount = 64;

        internal static Mo3Module Load(ReadOnlyMemory<byte> data)
        {
            ReadOnlySpan<byte> source = data.Span;
            if (source.Length > 128 * 1024 * 1024 || source.Length < HeaderSize || !source[..4].SequenceEqual("IMPM"u8))
                throw new InvalidDataException("Invalid or oversized IT header.");

            var header = source[..HeaderSize];
            int orderCount = Word(header, 32);
            int instrumentCount = Word(header, 34);
            int sampleCount = Word(header, 36);
            int patternCount = Word(header, 38);
            int creator = Word(header, 40);
            int compatibility = Word(header, 42);
            int flags = Word(header, 44);
            bool instrumentMode = (flags & 4) != 0;
            if (orderCount is < 1 or > 256 || patternCount > 254 || instrumentCount > 255 || sampleCount > 255)
                throw new InvalidDataException("IT dimensions exceed the supported limits.");
            if (instrumentMode && compatibility < 0x200)
                throw new NotSupportedException("IT 1.x instrument headers are not supported.");
            if (creator is >= 0x088A and <= 0x088D || (creator & 0xF000) == 0x8000)
                throw new NotSupportedException("Extended OpenMPT MPTM modules are not supported as IT.");

            var orders = At(source, HeaderSize, orderCount).ToArray();
            int endOfOrders = Array.IndexOf(orders, (byte)255);
            if (endOfOrders >= 0)
                Array.Resize(ref orders, endOfOrders + 1);
            var table = At(source, HeaderSize + orderCount, (instrumentCount + sampleCount + patternCount) * 4);
            int metadata = HeaderSize + orderCount + table.Length;
            int usedPatterns = patternCount;
            bool playable = false;
            foreach (int order in orders)
            {
                if (order == 255)
                    break;
                if (order < 254)
                {
                    usedPatterns = Math.Max(usedPatterns, order + 1);
                    playable = true;
                }
            }
            if (!playable)
                throw new InvalidDataException("IT order list contains no pattern.");

            var samples = new Mo3Sample[sampleCount];
            long decodedBytes = 0;
            for (int i = 0; i < sampleCount; i++)
                samples[i] = ReadSample(source, Offset(table, (instrumentCount + i) * 4), creator, ref decodedBytes);

            var instruments = new Mo3Instrument[instrumentMode ? instrumentCount : 0];
            for (int i = 0; i < instruments.Length; i++)
                instruments[i] = ReadInstrument(source, Offset(table, i * 4), sampleCount);

            var patterns = new Mo3Pattern[usedPatterns];
            int patternCells = 0;
            for (int i = 0; i < patterns.Length; i++)
            {
                int offset = i < patternCount ? Offset(table, (instrumentCount + sampleCount + i) * 4) : 0;
                patterns[i] = ReadPattern(source, offset, instrumentMode ? instrumentCount : sampleCount, ref patternCells);
            }

            var pans = new byte[ChannelCount];
            var volumes = new byte[ChannelCount];
            for (int i = 0; i < ChannelCount; i++)
            {
                int pan = PortableLibraryCompat.ReadAt(header, 64 + i);
                volumes[i] = (pan & 0x80) != 0 ? (byte)0 : Math.Min((byte)64, PortableLibraryCompat.ReadAt(header, 128 + i));
                pan &= 0x7F;
                pans[i] = (flags & 1) != 0 && pan == 100 ? (byte)127
                    : (flags & 1) == 0 || pan > 64 ? (byte)128
                    : pan == 64 ? (byte)255
                    : (byte)(pan * 4);
            }
            string message = (Word(header, 46) & 1) != 0 && Word(header, 54) > 0
                ? Name(At(source, Offset(header, 56), Word(header, 54))) : string.Empty;

            return new Mo3Module
            {
                Name = Name(header.Slice(4, 26)),
                Message = message,
                ModuleType = Mo3ModuleType.It,
                MidiMacros = ReadMidiMacros(source, header, table, metadata, flags, creator),
                ChannelCount = ChannelCount,
                ChannelPanning = pans,
                ChannelVolumes = volumes,
                Orders = orders,
                Patterns = Array.AsReadOnly(patterns),
                Instruments = Array.AsReadOnly(instruments),
                Samples = Array.AsReadOnly(samples),
                DefaultGlobalVolume = Math.Min(128, (int)PortableLibraryCompat.ReadAt(header, 48)) * 2,
                SamplePreAmp = Math.Min(128, (int)PortableLibraryCompat.ReadAt(header, 49)),
                DefaultSpeed = PortableLibraryCompat.ReadAt(header, 50) == 0 ? 6 : PortableLibraryCompat.ReadAt(header, 50),
                DefaultTempo = PortableLibraryCompat.ReadAt(header, 51) == 0 ? 125 : Math.Max(31, (int)PortableLibraryCompat.ReadAt(header, 51)),
                // Like the MO3 format, the existing player stores inverted IT old-effects and Gxx flags.
                Flags = ((flags & 8) != 0 ? 1u : 0u)
                    | (instrumentMode ? 0x200u : 0u)
                    | ((flags & 32) == 0 ? 0x400u : 0u)
                    | ((flags & 16) == 0 ? 0x800u : 0u)
                    | ((flags & 0x1000) != 0 ? 0x200000u : 0u),
            };
        }

        private static Mo3MidiMessage[][] ReadMidiMacros(ReadOnlySpan<byte> source, ReadOnlySpan<byte> header, ReadOnlySpan<byte> offsets, int position, int flags, int creator)
        {
            int special = Word(header, 46);
            if ((flags & 0x80) == 0 && (special & 8) == 0)
                return creator >= 0x214 ? Mo3MidiMacros.FromHeader(new byte[272]) : Mo3MidiMacros.FromConfig(new byte[153 * 32]);

            int end = source.Length;
            for (int i = 0; i < offsets.Length; i += 4)
            {
                int offset = Offset(offsets, i);
                if (offset >= position)
                    end = Math.Min(end, offset);
            }

            if ((special & 2) != 0 && end - position >= 2)
            {
                int historySize = 2 + Word(source, position) * 8;
                if (historySize <= end - position)
                    position += historySize;
            }
            const int midiSize = 153 * 32;
            if (midiSize > end - position)
                throw new InvalidDataException("Truncated IT MIDI macro configuration.");
            return Mo3MidiMacros.FromConfig(source.Slice(position, midiSize));
        }

        private static Mo3Pattern ReadPattern(ReadOnlySpan<byte> source, int offset, int instruments, ref int cellsUsed)
        {
            var header = offset == 0 ? default : At(source, offset, 8);
            int rows = offset == 0 ? 64 : Word(header, 2);
            if (rows is < 1 or > 1024 || (cellsUsed += rows * ChannelCount) > 4_194_304)
                throw new InvalidDataException("IT pattern exceeds the supported row or cell limits.");
            var cells = new Mo3Cell[rows * ChannelCount];
            Array.Fill(cells, Mo3Cell.Empty);
            if (offset == 0)
                return new Mo3Pattern(rows, ChannelCount, cells);

            var packed = At(source, offset + 8, Word(header, 0));
            Span<byte> masks = stackalloc byte[ChannelCount];
            masks.Clear();
            Span<Mo3Cell> previous = stackalloc Mo3Cell[ChannelCount];
            previous.Fill(Mo3Cell.Empty);
            int position = 0;
            for (int row = 0; row < rows;)
            {
                int token = ReadByte(packed, ref position);
                if (token == 0)
                {
                    row++;
                    continue;
                }

                int channel = (token & 0x7F) - 1;
                if ((uint)channel >= ChannelCount)
                    throw new InvalidDataException("IT pattern channel is outside 1..64.");

                if ((token & 0x80) != 0)
                    masks[channel] = ReadByte(packed, ref position);
                int mask = masks[channel];
                var memory = previous[channel];
                int index = row * ChannelCount + channel;
                var cell = cells[index];
                if ((mask & 0x10) != 0) cell = cell with { Note = memory.Note };
                if ((mask & 0x20) != 0) cell = cell with { Instrument = memory.Instrument };
                if ((mask & 0x40) != 0) cell = cell with { VolumeEffect = memory.VolumeEffect, Volume = memory.Volume };
                if ((mask & 0x80) != 0) cell = cell with { Effect = memory.Effect, Parameter = memory.Parameter };
                if ((mask & 1) != 0)
                {
                    byte note = ReadByte(packed, ref position);
                    byte mapped = note switch
                    {
                        < 120 => (byte)(note + 1),
                        < 128 or 253 => 0,
                        254 or 255 => note,
                        _ => 253,
                    };
                    cell = cell with { Note = mapped };
                    memory = memory with { Note = mapped };
                }
                if ((mask & 2) != 0)
                {
                    byte instrument = ReadByte(packed, ref position);
                    if (instrument > instruments)
                        throw new InvalidDataException("IT pattern references an unavailable instrument or sample.");
                    cell = cell with { Instrument = instrument };
                    memory = memory with { Instrument = instrument };
                }
                if ((mask & 4) != 0)
                {
                    var (effect, value) = VolumeCommand(ReadByte(packed, ref position));
                    cell = cell with { VolumeEffect = effect, Volume = value };
                    memory = memory with { VolumeEffect = effect, Volume = value };
                }
                if ((mask & 8) != 0)
                {
                    var effect = EffectCommand(ReadByte(packed, ref position));
                    byte parameter = ReadByte(packed, ref position);
                    cell = cell with { Effect = effect, Parameter = parameter };
                    memory = memory with { Effect = effect, Parameter = parameter };
                }

                previous[channel] = memory;
                cells[index] = cell;
            }
            return new Mo3Pattern(rows, ChannelCount, cells);
        }

        private static (XmVolumeEffect Effect, byte Value) VolumeCommand(byte value) => value switch
        {
            <= 64 => (XmVolumeEffect.Volume, value),
            <= 74 => (XmVolumeEffect.FineVolumeUp, (byte)(value - 65)),
            <= 84 => (XmVolumeEffect.FineVolumeDown, (byte)(value - 75)),
            <= 94 => (XmVolumeEffect.VolumeSlideUp, (byte)(value - 85)),
            <= 104 => (XmVolumeEffect.VolumeSlideDown, (byte)(value - 95)),
            <= 114 => (XmVolumeEffect.PortaDown, (byte)(value - 105)),
            <= 124 => (XmVolumeEffect.PortaUp, (byte)(value - 115)),
            >= 128 and <= 192 => (XmVolumeEffect.Panning, (byte)(value - 128)),
            >= 193 and <= 202 => (XmVolumeEffect.TonePortamento, (byte)(value - 193)),
            >= 203 and <= 212 => (XmVolumeEffect.VibratoDepth, (byte)(value - 203)),
            >= 223 and <= 232 => (XmVolumeEffect.SampleOffset, (byte)(value - 223)),
            _ => (XmVolumeEffect.None, 0),
        };

        private static XmEffect EffectCommand(int command) => command switch
        {
            1 => XmEffect.Speed, 2 => XmEffect.OrderJump, 3 => XmEffect.PatternBreak, 4 => XmEffect.VolumeSlide,
            5 => XmEffect.PortaDown, 6 => XmEffect.PortaUp, 7 => XmEffect.TonePortamento, 8 => XmEffect.Vibrato,
            9 => XmEffect.Tremor, 10 => XmEffect.Arpeggio, 11 => XmEffect.VibratoVolumeSlide,
            12 => XmEffect.TonePortamentoVolumeSlide, 13 => XmEffect.ChannelVolume, 14 => XmEffect.ChannelVolumeSlide,
            15 => XmEffect.SampleOffset, 16 => XmEffect.PanningSlide, 17 => XmEffect.Retrigger, 18 => XmEffect.Tremolo,
            19 => XmEffect.S3mExtended, 20 => XmEffect.Tempo, 21 => XmEffect.FineVibrato, 22 => XmEffect.GlobalVolume,
            23 => XmEffect.GlobalVolumeSlide, 24 => XmEffect.Panning, 25 => XmEffect.Panbrello, 26 => XmEffect.MidiMacro,
            _ => XmEffect.None,
        };

        private static Mo3Instrument ReadInstrument(ReadOnlySpan<byte> source, int offset, int sampleCount)
        {
            var map = new ushort[120];
            var notes = new byte[120];
            Array.Fill(map, ushort.MaxValue);
            for (int i = 0; i < 120; i++)
                notes[i] = (byte)(i + 1);
            if (offset == 0)
                return new Mo3Instrument { SampleMap = map, NoteMap = notes };

            var header = At(source, offset, 550);
            if (!header[..4].SequenceEqual("IMPI"u8))
                throw new InvalidDataException("Invalid IT instrument header.");
            for (int i = 0; i < 120; i++)
            {
                int sample = PortableLibraryCompat.ReadAt(header, 65 + i * 2);
                int note = PortableLibraryCompat.ReadAt(header, 64 + i * 2);
                if (sample > sampleCount)
                    throw new InvalidDataException("IT instrument references an unavailable sample.");
                if (sample > 0)
                    map[i] = (ushort)(sample - 1);
                if (note < 120)
                    notes[i] = (byte)(note + 1);
            }

            int panning = (PortableLibraryCompat.ReadAt(header, 25) & 0x80) != 0 ? -1 : Math.Min(64, PortableLibraryCompat.ReadAt(header, 25) & 0x7F) * 4;
            return new Mo3Instrument
            {
                Name = Name(header.Slice(32, 26)),
                SampleMap = map,
                NoteMap = notes,
                NewNoteAction = Math.Min((byte)3, PortableLibraryCompat.ReadAt(header, 17)),
                DuplicateCheck = Math.Min((byte)3, PortableLibraryCompat.ReadAt(header, 18)),
                DuplicateAction = Math.Min((byte)2, PortableLibraryCompat.ReadAt(header, 19)),
                FadeOut = Word(header, 20) * 32,
                PitchPanSeparation = unchecked((sbyte)PortableLibraryCompat.ReadAt(header, 22)),
                PitchPanCenter = PortableLibraryCompat.ReadAt(header, 23),
                GlobalVolume = Math.Min(64, PortableLibraryCompat.ReadAt(header, 24) / 2),
                Panning = panning,
                DefaultPanning = panning < 0 ? 128 : panning,
                VolumeSwing = Math.Min(100, (int)PortableLibraryCompat.ReadAt(header, 26)),
                PanSwing = Math.Min(64, (int)PortableLibraryCompat.ReadAt(header, 27)),
                FilterCutoff = (PortableLibraryCompat.ReadAt(header, 58) & 0x80) != 0 ? PortableLibraryCompat.ReadAt(header, 58) & 127 : -1,
                FilterResonance = (PortableLibraryCompat.ReadAt(header, 59) & 0x80) != 0 ? PortableLibraryCompat.ReadAt(header, 59) & 127 : -1,
                VolumeEnvelope = Envelope(header.Slice(304, 82), 0),
                PanningEnvelope = Envelope(header.Slice(386, 82), 32),
                PitchEnvelope = Envelope(header.Slice(468, 82), 32, true),
            };
        }

        private static Mo3Envelope Envelope(ReadOnlySpan<byte> header, int center, bool pitch = false)
        {
            int count = PortableLibraryCompat.ReadAt(header, 1);
            if (count > 25)
                throw new InvalidDataException("IT envelope has more than 25 points.");

            var points = new Mo3EnvelopePoint[count];
            for (int i = 0; i < count; i++)
            {
                int tick = Word(header, 7 + i * 3);
                if (i > 0)
                    tick = Math.Max(tick, points[i - 1].Tick);
                points[i] = new Mo3EnvelopePoint(tick, Math.Clamp(unchecked((sbyte)PortableLibraryCompat.ReadAt(header, 6 + i * 3)) + center, 0, 64));
            }
            int flags = PortableLibraryCompat.ReadAt(header, 0);
            bool enabled = count > 0 && (flags & 1) != 0;
            return new Mo3Envelope
            {
                Points = points,
                Enabled = enabled,
                Carry = (flags & 8) != 0,
                Filter = pitch && (flags & 0x80) != 0,
                Loop = enabled && (flags & 2) != 0 && PortableLibraryCompat.ReadAt(header, 2) <= PortableLibraryCompat.ReadAt(header, 3) && PortableLibraryCompat.ReadAt(header, 3) < count,
                Sustain = enabled && (flags & 4) != 0 && PortableLibraryCompat.ReadAt(header, 4) <= PortableLibraryCompat.ReadAt(header, 5) && PortableLibraryCompat.ReadAt(header, 5) < count,
                LoopStartPoint = PortableLibraryCompat.ReadAt(header, 2),
                LoopEndPoint = PortableLibraryCompat.ReadAt(header, 3),
                SustainPoint = PortableLibraryCompat.ReadAt(header, 4),
                SustainEndPoint = PortableLibraryCompat.ReadAt(header, 5),
            };
        }

        private static Mo3Sample ReadSample(ReadOnlySpan<byte> source, int offset, int creator, ref long decodedBytes)
        {
            if (offset == 0)
                return new Mo3Sample();
            var header = At(source, offset, 80);
            int flags = PortableLibraryCompat.ReadAt(header, 18);
            int length = (flags & 1) != 0 ? Offset(header, 48) : 0;
            // Empty sample slots saved by some old converters lack the IMPS marker.
            if (length != 0 && !header[..4].SequenceEqual("IMPS"u8))
                throw new InvalidDataException("Invalid IT sample header.");
            int depth = (flags & 2) != 0 ? 16 : 8;
            int channels = (flags & 4) != 0 && creator >= 0x214 ? 2 : 1;
            int conversion = PortableLibraryCompat.ReadAt(header, 46);
            if ((decodedBytes += (long)length * channels * sizeof(short)) > 128 * 1024 * 1024)
                throw new InvalidDataException("IT decoded samples exceed 128 MiB.");
            if (length != 0 && (conversion & ~7) != 0)
                throw new NotSupportedException("IT external, FM, ModPlug ADPCM, and PTM samples are not supported.");

            short[] pcm = length == 0 ? [] : new short[checked(length * channels)];
            if (length != 0)
            {
                int sampleOffset = Offset(header, 72);
                if (sampleOffset == 0)
                    throw new InvalidDataException("IT sample has no waveform offset.");
                if ((flags & 8) != 0)
                    ReadCompressed(At(source, sampleOffset, source.Length - sampleOffset), pcm, length, channels, depth, (conversion & 4) != 0);
                else
                    ReadPcm(At(source, sampleOffset, checked(length * channels * (depth / 8))), pcm, length, channels, depth, conversion);
            }

            (int start, int end, Mo3LoopMode loop) = Loop(header, 52, length, (flags & 0x10) != 0, (flags & 0x40) != 0);
            (int sustainStart, int sustainEnd, Mo3LoopMode sustain) = Loop(header, 64, length, (flags & 0x20) != 0, (flags & 0x80) != 0);
            uint frequency = Dword(header, 60);
            ReadOnlySpan<byte> vibratoMapping = [0, 1, 2, 3, 4, 0, 0, 0];
            return new Mo3Sample
            {
                Name = Name(header.Slice(20, 26)),
                ItPingPong = true,
                Data = pcm,
                Channels = channels,
                SourceBitDepth = depth,
                C5Speed = frequency == 0 ? 8363u : Math.Clamp(frequency, 256u, 1_000_000u),
                DeclaredLength = length,
                DecodedFrameCount = length,
                Volume = Math.Min(64, (int)PortableLibraryCompat.ReadAt(header, 19)),
                GlobalVolume = Math.Min(64, (int)PortableLibraryCompat.ReadAt(header, 17)),
                Panning = (PortableLibraryCompat.ReadAt(header, 47) & 0x80) != 0 ? Math.Min(64, PortableLibraryCompat.ReadAt(header, 47) & 0x7F) * 4 : -1,
                LoopStart = start,
                LoopEnd = end,
                LoopMode = loop,
                SustainStart = sustainStart,
                SustainEnd = sustainEnd,
                SustainLoopMode = sustain,
                VibratoType = PortableLibraryCompat.ReadAt(vibratoMapping, PortableLibraryCompat.ReadAt(header, 79) & 7),
                VibratoRate = PortableLibraryCompat.ReadAt(header, 76),
                VibratoDepth = (byte)(PortableLibraryCompat.ReadAt(header, 77) & 127),
                VibratoSweep = PortableLibraryCompat.ReadAt(header, 78),
            };
        }

        private static (int Start, int End, Mo3LoopMode Mode) Loop(ReadOnlySpan<byte> header, int offset, int length, bool enabled, bool pingPong)
        {
            int start = (int)Math.Min((uint)length, Dword(header, offset));
            int end = (int)Math.Min((uint)length, Dword(header, offset + 4));
            return enabled && end - start >= 2
                ? (start, end, pingPong ? Mo3LoopMode.PingPong : Mo3LoopMode.Forward)
                : (0, 0, Mo3LoopMode.None);
        }

        private static void ReadPcm(ReadOnlySpan<byte> source, Span<short> pcm, int frames, int channels, int depth, int conversion)
        {
            int bytes = depth / 8;
            for (int channel = 0; channel < channels; channel++)
            {
                int accumulator = 0;
                for (int frame = 0; frame < frames; frame++)
                {
                    int offset = (channel * frames + frame) * bytes;
                    int raw = bytes == 1 ? PortableLibraryCompat.ReadAt(source, offset) : (conversion & 2) != 0
                        ? BinaryPrimitives.ReadUInt16BigEndian(source[offset..]) : Word(source, offset);
                    bool delta = (conversion & 4) != 0;
                    if (delta)
                        raw = accumulator = unchecked(accumulator + raw);
                    else if ((conversion & 1) == 0)
                        raw ^= 1 << (depth - 1);

                    pcm[frame * channels + channel] = AsPcm(raw, depth);
                }
            }
        }

        private static void ReadCompressed(ReadOnlySpan<byte> source, Span<short> pcm, int frames, int channels, int depth, bool it215)
        {
            int position = 0;
            int blockFrames = 0x8000 / (depth / 8);
            int maxWidth = depth + 1;
            int fetchBits = depth == 8 ? 3 : 4;
            int reservedHalf = depth / 2;
            for (int channel = 0; channel < channels; channel++)
            {
                for (int frame = 0; frame < frames;)
                {
                    int blockBytes = Word(At(source, position, 2), 0);
                    position += 2;
                    var bits = new Bits(At(source, position, blockBytes));
                    position += blockBytes;
                    int end = Math.Min(frames, frame + blockFrames);
                    int width = maxWidth;
                    int sum = 0;
                    int sum2 = 0;
                    while (frame < end)
                    {
                        if (width < 1 || width > maxWidth)
                            throw new InvalidDataException("Invalid IT compressed sample bit width.");
                        int value = bits.Read(width);
                        int midpoint = 1 << (width - 1);
                        if (width <= 6 && value == midpoint)
                            width = ChangeWidth(width, bits.Read(fetchBits));
                        else if (width > 6 && width < maxWidth && value >= midpoint - reservedHalf && value < midpoint + reservedHalf)
                            width = ChangeWidth(width, value - (midpoint - reservedHalf));
                        else if (width == maxWidth && (value & midpoint) != 0)
                            width = (value & (midpoint - 1)) + 1;
                        else
                        {
                            if (width < maxWidth && (value & midpoint) != 0)
                                value -= midpoint * 2;
                            sum = unchecked(sum + value);
                            sum2 = unchecked(sum2 + sum);
                            pcm[frame++ * channels + channel] = AsPcm(it215 ? sum2 : sum, depth);
                        }
                    }
                }
            }
        }

        private static int ChangeWidth(int current, int code) => code + 1 >= current ? code + 2 : code + 1;

        private static short AsPcm(int value, int depth) => depth == 8
            ? (short)(unchecked((sbyte)value) * 256) : unchecked((short)value);

        private ref struct Bits(ReadOnlySpan<byte> data)
        {
            private readonly ReadOnlySpan<byte> data = data;
            private int bitPosition;

            internal int Read(int width)
            {
                if (width > data.Length * 8 - bitPosition)
                    throw new InvalidDataException("Truncated IT compressed sample.");
                int value = 0;
                for (int i = 0; i < width; i++, bitPosition++)
                    value |= ((PortableLibraryCompat.ReadAt(data, bitPosition >> 3) >> (bitPosition & 7)) & 1) << i;
                return value;
            }
        }

        private static ReadOnlySpan<byte> At(ReadOnlySpan<byte> source, int position, int length)
        {
            if ((uint)position > (uint)source.Length || (uint)length > (uint)(source.Length - position))
                throw new InvalidDataException("IT file offsets exceed the available data.");
            return source.Slice(position, length);
        }

        private static int Offset(ReadOnlySpan<byte> source, int position)
        {
            uint offset = Dword(source, position);
            return offset <= int.MaxValue ? (int)offset : throw new InvalidDataException("IT file offset is too large.");
        }

        private static byte ReadByte(ReadOnlySpan<byte> source, ref int position)
        {
            if ((uint)position >= (uint)source.Length)
                throw new InvalidDataException("Truncated IT pattern data.");
            return PortableLibraryCompat.ReadAt(source, position++);
        }

        private static ushort Word(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(source[offset..]);
        private static uint Dword(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(source[offset..]);

        private static string Name(ReadOnlySpan<byte> source)
        {
            int end = source.IndexOf((byte)0);
            return PortableLibraryCompat.Latin1.GetString(end < 0 ? source : source[..end]).TrimEnd();
        }
    }
}
