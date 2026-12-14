#nullable enable
using System.Buffers.Binary;
using System.Text;

namespace WindEngine.Audio.Tracker.Decoder;

// XM layout and playback conventions cross-checked against OpenMPT soundlib/Load_xm.cpp.
// OpenMPT's BSD-3-Clause notice is distributed with the tracker package.
internal static class TrackerXmLoader
{
    private const int MaxSampleFrames = 64 * 1024 * 1024;

    public static Mo3Module Load(ReadOnlyMemory<byte> data)
    {
        var file = new Reader(data.Span);
        ReadOnlySpan<byte> header = file.Take(60);
        if (!header[..17].SequenceEqual("Extended Module: "u8))
            throw Invalid("Invalid signature.");

        int version = Word(header, 58);
        if (version is < 0x0102 or > 0x0104)
            throw Invalid($"Unsupported version 0x{version:X4}.");

        ReadOnlySpan<byte> settings = file.Block(20);
        int orderCount = Word(settings, 4);
        int restart = Word(settings, 6);
        int channels = Word(settings, 8);
        int patternCount = Word(settings, 10);
        int instrumentCount = Word(settings, 12);
        int flags = Word(settings, 14);
        int speed = Word(settings, 16);
        int tempo = Word(settings, 18);
        if (channels is < 1 or > 64 || orderCount > 256 || patternCount > 256 || instrumentCount > 255 || settings.Length - 20 < orderCount)
            throw Invalid("Song dimensions exceed the supported XM limits.");

        byte[] orders = orderCount == 0 ? [0] : settings.Slice(20, orderCount).ToArray();
        Mo3Pattern[] patterns = new Mo3Pattern[Math.Max(patternCount, orders.Max() + 1)];
        if (version == 0x0104)
            ReadPatterns(ref file, version, patterns, patternCount, channels);

        var instruments = new Mo3Instrument[instrumentCount];
        var samples = new List<Mo3Sample>();
        var sampleHeaders = new List<SampleHeader>();
        int decodedSamples = 0;
        for (int i = 0; i < instrumentCount; i++)
        {
            ReadOnlySpan<byte> instrument = file.Block(29);
            int count = Word(instrument, 27);
            int firstSample = sampleHeaders.Count;
            if (count > 256 || firstSample + count >= ushort.MaxValue)
                throw Invalid($"Too many samples in instrument {i + 1}.");

            var map = new ushort[96];
            Array.Fill(map, ushort.MaxValue);
            var definition = new Mo3Instrument
            {
                Name = Text(instrument.Slice(4, 22)),
                SampleMap = map,
            };

            if (count != 0)
            {
                if (instrument.Length < 241)
                    throw Invalid($"Truncated sample map or envelope data in instrument {i + 1}.");

                int headerSize = ReadSize(instrument, 29);
                if (headerSize < 40)
                    throw Invalid($"Invalid sample header size in instrument {i + 1}.");

                for (int note = 0; note < map.Length; note++)
                    if (PortableLibraryCompat.ReadAt(instrument, 33 + note) < count)
                        map[note] = (ushort)(firstSample + PortableLibraryCompat.ReadAt(instrument, 33 + note));

                definition.VolumeEnvelope = ReadEnvelope(instrument.Slice(129, 48), PortableLibraryCompat.ReadAt(instrument, 225), PortableLibraryCompat.ReadAt(instrument, 233), PortableLibraryCompat.ReadAt(instrument, 227), PortableLibraryCompat.ReadAt(instrument, 228), PortableLibraryCompat.ReadAt(instrument, 229));
                definition.PanningEnvelope = ReadEnvelope(instrument.Slice(177, 48), PortableLibraryCompat.ReadAt(instrument, 226), PortableLibraryCompat.ReadAt(instrument, 234), PortableLibraryCompat.ReadAt(instrument, 230), PortableLibraryCompat.ReadAt(instrument, 231), PortableLibraryCompat.ReadAt(instrument, 232));
                definition.VibratoType = (byte)(PortableLibraryCompat.ReadAt(instrument, 235) & 3);
                definition.VibratoSweep = PortableLibraryCompat.ReadAt(instrument, 236);
                definition.VibratoDepth = PortableLibraryCompat.ReadAt(instrument, 237);
                definition.VibratoRate = PortableLibraryCompat.ReadAt(instrument, 238);
                definition.FadeOut = Word(instrument, 239);

                for (int sample = 0; sample < count; sample++)
                    sampleHeaders.Add(ReadSampleHeader(file.Take(headerSize)));

                if (version == 0x0104)
                    for (int sample = firstSample; sample < sampleHeaders.Count; sample++)
                        samples.Add(ReadSample(ref file, sampleHeaders[sample], ref decodedSamples));
            }

            instruments[i] = definition;
        }

        if (version != 0x0104)
        {
            ReadPatterns(ref file, version, patterns, patternCount, channels);
            foreach (SampleHeader sample in sampleHeaders)
                samples.Add(ReadSample(ref file, sample, ref decodedSamples));
        }

        // FT2 allows the order list to refer to an unsaved, empty pattern.
        for (int i = patternCount; i < patterns.Length; i++)
        {
            Mo3Cell[] cells = new Mo3Cell[64 * channels];
            Array.Fill(cells, Mo3Cell.Empty);
            patterns[i] = new Mo3Pattern(64, channels, cells);
        }

        var volumes = new byte[channels];
        var panning = new byte[channels];
        Array.Fill(volumes, (byte)64);
        Array.Fill(panning, (byte)128);

        return new Mo3Module
        {
            Name = Text(header.Slice(17, 20)),
            ModuleType = Mo3ModuleType.Xm,
            Flags = (uint)(flags & 1),
            ChannelCount = channels,
            TrackCount = channels * patterns.Length,
            RestartOrder = restart < orders.Length ? restart : 0,
            DefaultSpeed = speed == 0 ? 6 : Math.Min(speed, 255),
            DefaultTempo = tempo == 0 ? 125 : Math.Clamp(tempo, 32, 255),
            SamplePreAmp = 48,
            ChannelVolumes = volumes,
            ChannelPanning = panning,
            Orders = orders,
            Patterns = Array.AsReadOnly(patterns),
            Instruments = Array.AsReadOnly(instruments),
            Samples = samples.AsReadOnly(),
        };
    }

    private static void ReadPatterns(ref Reader file, int version, Mo3Pattern[] patterns, int patternCount, int channels)
    {
        bool oldRows = version == 0x0102;
        for (int pattern = 0; pattern < patternCount; pattern++)
        {
            ReadOnlySpan<byte> header = file.Block(oldRows ? 8 : 9);
            if (PortableLibraryCompat.ReadAt(header, 4) != 0)
                throw Invalid($"Unsupported packing method in pattern {pattern}.");

            int rows = oldRows ? PortableLibraryCompat.ReadAt(header, 5) + 1 : Word(header, 5);
            if (rows == 0)
                rows = 64;
            if (rows > 256)
                throw Invalid($"Too many rows in pattern {pattern}.");

            var packed = new Reader(file.Take(Word(header, oldRows ? 6 : 7)));
            var cells = new Mo3Cell[rows * channels];
            Array.Fill(cells, Mo3Cell.Empty);
            if (packed.Remaining != 0)
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    byte first = packed.Byte();
                    int bits = (first & 0x80) == 0 ? 0x1E : first;
                    byte note = (first & 0x80) == 0 ? first : (bits & 1) != 0 ? packed.Byte() : (byte)0;
                    byte instrument = (bits & 2) != 0 ? packed.Byte() : (byte)0;
                    byte volume = (bits & 4) != 0 ? packed.Byte() : (byte)0;
                    byte command = (bits & 8) != 0 ? packed.Byte() : (byte)0;
                    byte parameter = (bits & 16) != 0 ? packed.Byte() : (byte)0;
                    cells[i] = Cell(note, instrument, volume, command, parameter, pattern, i / channels, i % channels);
                }

                if (packed.Remaining != 0)
                    throw Invalid($"Unexpected packed bytes after pattern {pattern}.");
            }

            patterns[pattern] = new Mo3Pattern(rows, channels, cells);
        }
    }

    private static Mo3Cell Cell(byte note, byte instrument, byte volume, byte command, byte parameter, int pattern, int row, int channel)
    {
        XmVolumeEffect volumeEffect = volume switch
        {
            >= 0x10 and <= 0x50 => XmVolumeEffect.Volume,
            >= 0x60 => (volume >> 4) switch
            {
                6 => XmVolumeEffect.VolumeSlideDown,
                7 => XmVolumeEffect.VolumeSlideUp,
                8 => XmVolumeEffect.FineVolumeDown,
                9 => XmVolumeEffect.FineVolumeUp,
                10 => XmVolumeEffect.VibratoSpeed,
                11 => XmVolumeEffect.VibratoDepth,
                12 => XmVolumeEffect.Panning,
                13 => XmVolumeEffect.PanSlideLeft,
                14 => XmVolumeEffect.PanSlideRight,
                15 => XmVolumeEffect.TonePortamento,
                _ => XmVolumeEffect.None,
            },
            _ => XmVolumeEffect.None,
        };
        byte volumeValue = volumeEffect switch
        {
            XmVolumeEffect.Volume => (byte)(volume - 0x10),
            XmVolumeEffect.Panning => (byte)((volume & 15) * 4),
            XmVolumeEffect.None => 0,
            _ => (byte)(volume & 15),
        };

        XmEffect effect = command switch
        {
            0 when parameter == 0 => XmEffect.None,
            <= 0x0F => (XmEffect)command,
            0x10 => XmEffect.GlobalVolume,
            0x11 => XmEffect.GlobalVolumeSlide,
            0x14 => XmEffect.KeyOff,
            0x15 => XmEffect.EnvelopePosition,
            0x19 => XmEffect.PanningSlide,
            0x1B => XmEffect.Retrigger,
            0x1D => XmEffect.Tremor,
            0x21 when (parameter >> 4) is 1 or 2 => XmEffect.ExtraFinePortamento,
            _ => throw Invalid($"Unsupported effect {command:X2}{parameter:X2} at pattern {pattern}, row {row}, channel {channel}."),
        };
        if (effect == XmEffect.PatternBreak)
            parameter = (byte)((parameter >> 4) * 10 + (parameter & 15));
        note = note == 97 ? (byte)255 : note <= 96 ? note : (byte)0;
        return new Mo3Cell(note, instrument == 255 ? (ushort)0 : instrument, volumeEffect, volumeValue, effect, parameter);
    }

    private static Mo3Envelope ReadEnvelope(ReadOnlySpan<byte> data, int count, int flags, int sustain, int loopStart, int loopEnd)
    {
        if ((flags & 1) == 0 || count == 0)
            return Mo3Envelope.Empty;
        if (count > 12)
            throw Invalid("Too many envelope points.");

        var points = new Mo3EnvelopePoint[count];
        for (int i = 0; i < points.Length; i++)
        {
            int tick = Word(data, i * 4);
            if (i != 0)
                tick = Math.Max(tick, points[i - 1].Tick);
            points[i] = new Mo3EnvelopePoint(tick, Math.Min(Word(data, i * 4 + 2), 64));
        }

        return new Mo3Envelope
        {
            Points = points,
            Enabled = true,
            Sustain = (flags & 2) != 0 && sustain < count,
            SustainPoint = Math.Min(sustain, count - 1),
            SustainEndPoint = Math.Min(sustain, count - 1),
            Loop = (flags & 4) != 0 && loopStart <= loopEnd && loopEnd < count,
            LoopStartPoint = Math.Min(loopStart, count - 1),
            LoopEndPoint = Math.Min(loopEnd, count - 1),
        };
    }

    private readonly record struct SampleHeader(string Name, int Size, int LoopStart, int LoopLength, int Flags, int Volume, int FineTune, int Panning, int RelativeNote);

    private static SampleHeader ReadSampleHeader(ReadOnlySpan<byte> header)
    {
        int flags = PortableLibraryCompat.ReadAt(header, 14);
        if ((flags & ~0x33) != 0 || PortableLibraryCompat.ReadAt(header, 17) == 0xAD)
            throw Invalid("Unsupported sample encoding (expected delta PCM).");

        return new SampleHeader(Text(header.Slice(18, 22)), ReadSize(header, 0), ReadSize(header, 4), ReadSize(header, 8), flags,
            Math.Min((int)PortableLibraryCompat.ReadAt(header, 12), 64), unchecked((sbyte)PortableLibraryCompat.ReadAt(header, 13)), PortableLibraryCompat.ReadAt(header, 15), unchecked((sbyte)PortableLibraryCompat.ReadAt(header, 16)));
    }

    private static Mo3Sample ReadSample(ref Reader file, SampleHeader sample, ref int decodedSamples)
    {
        int width = (sample.Flags & 0x10) != 0 ? 2 : 1;
        int channels = (sample.Flags & 0x20) != 0 ? 2 : 1;
        int frameSize = width * channels;
        int frames = sample.Size / frameSize;
        int length = checked(frames * channels);
        if (length > MaxSampleFrames - decodedSamples)
            throw Invalid("Decoded sample budget exceeded.");
        decodedSamples += length;

        ReadOnlySpan<byte> encoded = file.Take(sample.Size);
        if (encoded.Length >= 32 && encoded.Slice(4, 5).SequenceEqual("OggS\0"u8))
        {
            int packetStart = 31 + PortableLibraryCompat.ReadAt(encoded, 30); // Ogg header and lacing table after original byte length.
            if (packetStart <= encoded.Length - 7 && encoded.Slice(packetStart, 7).SequenceEqual("\u0001vorbis"u8))
                throw Invalid("OXM compressed samples are not supported.");
        }

        short[] output = new short[length];
        for (int channel = 0; channel < channels; channel++)
        {
            int start = channel * frames * width;
            short value = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                int offset = start + frame * width;
                value = width == 1
                    ? unchecked((short)(value + (PortableLibraryCompat.ReadAt(encoded, offset) << 8)))
                    : unchecked((short)(value + Word(encoded, offset)));
                output[frame * channels + channel] = value;
            }
        }

        int loopStart = Math.Min(sample.LoopStart / frameSize, frames);
        int loopEnd = (int)Math.Min(((long)sample.LoopStart + sample.LoopLength) / frameSize, frames);
        Mo3LoopMode loop = loopEnd <= loopStart ? Mo3LoopMode.None : (sample.Flags & 3) switch
        {
            0 => Mo3LoopMode.None,
            1 => Mo3LoopMode.Forward,
            _ => Mo3LoopMode.PingPong,
        };

        return new Mo3Sample
        {
            Name = sample.Name,
            Data = output,
            DeclaredLength = frames,
            DecodedFrameCount = frames,
            Channels = channels,
            SourceBitDepth = width * 8,
            Compression = Mo3SampleCompression.Delta,
            LoopStart = loopStart,
            LoopEnd = loopEnd,
            LoopMode = loop,
            Volume = sample.Volume,
            FineTune = sample.FineTune,
            Panning = sample.Panning,
            RelativeNote = sample.RelativeNote,
        };
    }

    private static int Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
    private static int ReadSize(ReadOnlySpan<byte> data, int offset)
    {
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
        return size <= int.MaxValue ? (int)size : throw Invalid("Block size exceeds supported range.");
    }
    private static string Text(ReadOnlySpan<byte> data)
    {
        int zero = data.IndexOf((byte)0);
        return PortableLibraryCompat.Latin1.GetString(zero >= 0 ? data[..zero] : data).TrimEnd();
    }
    private static InvalidDataException Invalid(string message) => new($"XM: {message}");

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> data = data;
        public int Remaining => data.Length;
        public byte Byte() => PortableLibraryCompat.ReadAt(Take(1), 0);

        public ReadOnlySpan<byte> Block(int minimum)
        {
            if (data.Length < 4)
                throw Invalid("Truncated block header.");
            int size = ReadSize(data, 0);
            if (size < minimum)
                throw Invalid("Invalid block header size.");
            return Take(size);
        }

        public ReadOnlySpan<byte> Take(int count)
        {
            if ((uint)count > (uint)data.Length)
                throw Invalid("Truncated data block.");
            var result = data[..count];
            data = data[count..];
            return result;
        }
    }
}
