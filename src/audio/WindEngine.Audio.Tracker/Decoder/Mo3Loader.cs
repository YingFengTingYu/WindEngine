#nullable enable
using System;

// MO3 format layout and command conversion adapted from OpenMPT 0.8.7 Load_mo3.cpp.
// Copyright (c) 2004-2026, OpenMPT Project Developers and Contributors.
// Copyright (c) 1997-2003, Olivier Lapicque.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class Mo3Loader
    {
        private const int MaxMusicBytes = 16 * 1024 * 1024;
        private const int MaxInputBytes = 256 * 1024 * 1024;
        private const int MaxSampleFrames = 16 * 1024 * 1024;
        private const long MaxTotalSampleFrames = 64L * 1024 * 1024;
        public static Mo3Module Load(ReadOnlyMemory<byte> data)
        {
            if (data.Length > MaxInputBytes)
            {
                throw new Mo3FormatException("input-limit", $"Container exceeds {MaxInputBytes} bytes.");
            }

            Mo3BinaryReader file = new(data);
            if (!file.Read(3).Span.SequenceEqual("MO3"u8))
            {
                throw new Mo3FormatException("signature", "Expected a MO3 container.");
            }

            byte version = file.Byte();
            if (version > 5)
            {
                throw new Mo3FormatException("version", $"Version {version} is unsupported; the latest known MO3 container version is 5.");
            }

            uint musicLength = file.UInt32();
            if (musicLength <= 422 || musicLength > MaxMusicBytes)
            {
                throw new Mo3FormatException("music-limit", $"Invalid music length {musicLength}; limit is {MaxMusicBytes} bytes.");
            }

            Mo3BinaryReader compressedMusic = file;
            if (version == 5)
            {
                uint compressedLength = file.UInt32();
                if (compressedLength == 0 || compressedLength > file.Remaining)
                {
                    throw new Mo3FormatException("music-compressed-size", $"Invalid compressed music length {compressedLength}; {file.Remaining} bytes remain.");
                }

                // v5 supplies the sample-data boundary. Keep LZ reads inside the music chunk.
                compressedMusic = new Mo3BinaryReader(file.Read((int)compressedLength));
            }

            Mo3BinaryReader music = new(Mo3MusicDecompressor.Unpack(compressedMusic, (int)musicLength));
            string name = music.NullString();
            string message = music.NullString();
            int channels = music.Byte();
            int orderCount = music.UInt16();
            int restart = music.UInt16();
            int patternCount = music.UInt16();
            int trackCount = music.UInt16();
            int instrumentCount = music.UInt16();
            int sampleCount = music.UInt16();
            int speed = music.Byte();
            int tempo = music.Byte();
            uint flags = music.UInt32();
            int globalVolume = music.Byte();
            music.Byte(); // Panning separation is not used by libopenmpt.
            int sampleVolume = music.SignedByte();
            byte[] channelVolumes = music.Read(64).ToArray();
            byte[] channelPanning = music.Read(64).ToArray();
            Mo3ModuleType moduleType = (flags & 0x100) != 0 ? Mo3ModuleType.It : (flags & 2) != 0 ? Mo3ModuleType.S3m : (flags & 0x80) != 0 ? Mo3ModuleType.Mod : (flags & 8) != 0 ? Mo3ModuleType.Mtm : Mo3ModuleType.Xm;
            Mo3MidiMessage[][] macros = Mo3MidiMacros.FromHeader(music.Read(272).Span);
            if (channels is < 1 or > 64 || orderCount is < 1 or > 256 || restart >= orderCount || patternCount is < 1 or > 256 || trackCount is < 1 or > 65535 || instrumentCount > 255 || sampleCount > 4096)
            {
                throw new Mo3FormatException("dimensions", "Invalid or unsupported channel/order/pattern/instrument/sample dimensions.");
            }

            // Flags 0x20 and 0x40 are obsolete flags ignored by the upstream MO3 loader.
            if ((flags & ~0x3B0FFFu) != 0)
            {
                throw new Mo3FormatException("module-type", $"Unsupported flags 0x{flags:X8}; unsupported tracker mode.");
            }

            byte[] orders = music.Read(orderCount).ToArray();
            foreach (byte order in orders)
            {
                if (order < 254 && order >= patternCount)
                {
                    throw new Mo3FormatException("order", $"Order references missing pattern {order}.");
                }
            }

            if (orders.AsSpan().IndexOfAnyInRange((byte)0, (byte)Math.Min(253, patternCount - 1)) < 0)
            {
                throw new Mo3FormatException("order", "Sequence contains no playable patterns.");
            }

            ushort[] assignments = new ushort[patternCount * channels];
            for (int i = 0; i < assignments.Length; i++)
            {
                assignments[i] = music.UInt16();
                if (assignments[i] >= trackCount)
                {
                    throw new Mo3FormatException("track-reference", $"Pattern track reference {assignments[i]} is outside {trackCount} tracks.");
                }
            }

            ushort[] rows = new ushort[patternCount];
            long totalCells = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i] = music.UInt16();
                totalCells += (long)rows[i] * channels;
                if (rows[i] is < 1 or > 1024 || totalCells > 4 * 1024 * 1024)
                {
                    throw new Mo3FormatException("pattern-limit", "Pattern exceeds 1024 rows or total score exceeds 4194304 cells.");
                }
            }

            ReadOnlyMemory<byte>[] tracks = new ReadOnlyMemory<byte>[trackCount];
            for (int i = 0; i < tracks.Length; i++)
            {
                uint length = music.UInt32();
                if (length >= 2 * 1024 * 1024)
                {
                    throw new Mo3FormatException("track-limit", $"Track {i} exceeds the 2 MiB limit.");
                }

                tracks[i] = music.Read((int)length);
            }

            Mo3Pattern[] patterns = new Mo3Pattern[patternCount];
            for (int pattern = 0; pattern < patternCount; pattern++)
            {
                Mo3Cell[] cells = new Mo3Cell[rows[pattern] * channels];
                Array.Fill(cells, Mo3Cell.Empty);
                for (int channel = 0; channel < channels; channel++)
                {
                    DecodeTrack(tracks[assignments[pattern * channels + channel]], cells, rows[pattern], channels, channel, pattern, moduleType);
                }

                patterns[pattern] = new Mo3Pattern(rows[pattern], channels, cells);
            }

            Mo3Instrument[] instruments = new Mo3Instrument[instrumentCount];
            for (int i = 0; i < instrumentCount; i++)
            {
                instruments[i] = ReadInstrument(music, i, sampleCount, version, moduleType);
            }

            SampleHeader[] sampleHeaders = new SampleHeader[sampleCount];
            long totalFrames = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                sampleHeaders[i] = ReadSample(music, i, version, moduleType, flags);
                totalFrames += (long)sampleHeaders[i].Length * sampleHeaders[i].Channels;
                if (totalFrames > MaxTotalSampleFrames)
                {
                    throw new Mo3FormatException("sample-limit", "Total decoded samples exceed 128 MiB of int16 PCM.");
                }
            }

            if ((flags & 0x100000) != 0)
            {
                int pluginFlags = music.Byte();
                if ((pluginFlags & 1) != 0)
                {
                    music.Read(channels * 4);
                }

                while (music.Remaining > 0 && music.Byte() != 0)
                {
                    uint pluginLength = music.UInt32();
                    if (pluginLength > music.Remaining)
                    {
                        throw new Mo3FormatException("plugin-data", "Truncated plugin data.");
                    }

                    music.Read((int)pluginLength);
                }
            }

            int trackerVersion = 0;
            while (music.Remaining != 0)
            {
                // VERS also controls whether legacy IT / ST3 MIDI macros are active.
                if (music.Remaining < 8)
                {
                    throw new Mo3FormatException("extension", "Unsupported music extension data.");
                }

                ReadOnlySpan<byte> extension = music.Read(4).Span;
                uint extensionLength = music.UInt32();
                if (extensionLength > music.Remaining)
                {
                    throw new Mo3FormatException("extension", $"Tracker version chunk exceeds the remaining {music.Remaining} music bytes.");
                }

                ReadOnlyMemory<byte> chunk = music.Read((int)extensionLength);
                if (extension.SequenceEqual("MIDI"u8))
                {
                    macros = Mo3MidiMacros.FromConfig(chunk.Span);
                }
                else if (extension.SequenceEqual("VERS"u8) && moduleType is Mo3ModuleType.It or Mo3ModuleType.S3m && chunk.Length >= 2)
                {
                    trackerVersion = new Mo3BinaryReader(chunk).UInt16();
                }
                else if (extension.SequenceEqual("OMPT"u8))
                {
                    Mo3OpenMptExtensions.Read(chunk, instruments);
                }
                // The upstream reader ignores unknown container extension IDs.
            }

            if ((moduleType == Mo3ModuleType.It && trackerVersion is >= 0x100 and < 0x214) || (moduleType == Mo3ModuleType.S3m && (trackerVersion is >= 0x3100 and < 0x3214 or >= 0x1300 and < 0x1320)))
            {
                for (int macro = 0; macro < macros.Length; macro++)
                {
                    macros[macro] = [];
                }
            }

            if ((flags & 0x10000) != 0)
            {
                foreach (Mo3Instrument instrument in instruments)
                {
                    instrument.PanSwing = (instrument.PanSwing + 3) / 4;
                    Mo3OpenMptExtensions.ConvertLegacyPitchEnvelope(instrument.PitchEnvelope, moduleType);
                }
            }

            Mo3Sample[] samples = new Mo3Sample[sampleCount];
            ReadOnlyMemory<byte>[] payloads = new ReadOnlyMemory<byte>[sampleCount];
            // Shared Vorbis headers may point forward. Locate every payload before decoding.
            for (int i = 0; i < sampleCount; i++)
            {
                SampleHeader header = sampleHeaders[i];
                int payloadLength = header.CompressedSize;
                if (payloadLength < 0)
                {
                    if ((long)i + payloadLength < 0)
                    {
                        throw new Mo3FormatException("sample-reference", $"Sample {i + 1} references an invalid earlier waveform.");
                    }

                    continue;
                }

                if (payloadLength == 0 && header.Compression == Mo3SampleCompression.None)
                {
                    payloadLength = checked(header.Length * header.Channels * (header.BitDepth / 8));
                }

                payloads[i] = file.Read(payloadLength);
            }

            float[]? sampleScratch = null;
            for (int i = 0; i < sampleCount; i++)
            {
                SampleHeader header = sampleHeaders[i];
                ReadOnlyMemory<short> pcm;
                ReadOnlyMemory<byte> oplPatch = default;
                int decodedFrames;
                int sampleChannels = header.Channels;
                int bitDepth = header.Compression == Mo3SampleCompression.Mpeg ? 16 : header.BitDepth;
                if (header.CompressedSize < 0)
                {
                    Mo3Sample source = samples[i + header.CompressedSize];
                    pcm = source.Data;
                    oplPatch = source.OplPatch;
                    sampleChannels = source.Channels;
                    bitDepth = source.SourceBitDepth;
                    decodedFrames = source.DecodedFrameCount;
                }
                else if (header.Compression == Mo3SampleCompression.Opl && header.Length != 0)
                {
                    if (payloads[i].Length < 12)
                    {
                        throw new Mo3FormatException("opl-patch", $"Sample {i + 1} has a truncated OPL patch.");
                    }

                    oplPatch = payloads[i].Slice(0, 12).ToArray();
                    pcm = ReadOnlyMemory<short>.Empty;
                    decodedFrames = 0;
                    sampleChannels = 1;
                    bitDepth = 8;
                }
                else
                {
                    ReadOnlyMemory<byte> payload = payloads[i];
                    if (header.Length > 0 && header.Compression is Mo3SampleCompression.Vorbis or Mo3SampleCompression.SharedVorbis or Mo3SampleCompression.Mpeg)
                    {
                        sampleScratch ??= new float[4096];
                    }

                    if (header.Length > 0 && header.Compression == Mo3SampleCompression.SharedVorbis && header.SharedHeader != 0)
                    {
                        int source = i + header.SharedHeader;
                        if ((uint)source >= sampleCount || header.Delay == 0)
                        {
                            throw new Mo3FormatException("vorbis-header", $"Sample {i + 1} has an invalid shared Vorbis header reference.");
                        }

                        payload = Mo3OggHeader.Merge(payloads[source], header.Delay, payload);
                    }

                    (short[] decoded, int frames) = Mo3SampleDecoder.Decode(payload, header.Length, header.Compression, header.Delay, i, sampleScratch, sampleChannels, bitDepth);
                    pcm = decoded;
                    decodedFrames = frames;
                }

                if (oplPatch.IsEmpty && header.LoopMode != Mo3LoopMode.None && header.LoopEnd > pcm.Length / sampleChannels)
                {
                    throw new Mo3FormatException("sample-loop", $"Sample {i + 1} loop exceeds its decoded waveform.");
                }

                samples[i] = new Mo3Sample
                {
                    OplPatch = oplPatch,
                    ItPingPong = moduleType == Mo3ModuleType.It,
                    Name = header.Name,
                    Data = pcm,
                    Channels = sampleChannels,
                    SourceBitDepth = bitDepth,
                    DeclaredLength = header.Length,
                    LoopStart = header.LoopStart,
                    LoopEnd = header.LoopEnd,
                    LoopMode = oplPatch.IsEmpty ? header.LoopMode : Mo3LoopMode.None,
                    SustainStart = header.SustainStart,
                    SustainEnd = header.SustainEnd,
                    SustainLoopMode = oplPatch.IsEmpty ? header.SustainLoopMode : Mo3LoopMode.None,
                    VibratoType = header.Vibrato[0],
                    VibratoSweep = header.Vibrato[1],
                    VibratoDepth = header.Vibrato[2],
                    VibratoRate = header.Vibrato[3],
                    GlobalVolume = header.GlobalVolume,
                    C5Speed = header.C5Speed,
                    FineTune = header.FineTune,
                    RelativeNote = header.Transpose,
                    Volume = header.Volume,
                    Panning = header.Panning,
                    Compression = header.Compression,
                    EncoderDelayBytes = header.Delay,
                    CompressedSize = header.CompressedSize,
                    DecodedFrameCount = decodedFrames,
                };
            }

            if (file.Remaining != 0)
            {
                throw new Mo3FormatException("trailing-data", $"{file.Remaining} bytes remain after the last sample.");
            }

            // OpenMPT stores this field as uint32, then applies MAX_PREAMP in CSoundFile::Create.
            uint samplePreAmp = sampleVolume < 0 ? unchecked((uint)(sampleVolume + 52)) : (uint)Math.Exp(sampleVolume * 3.1 / 20) + 51;
            return new Mo3Module
            {
                Name = name,
                Message = message,
                ContainerVersion = version,
                Flags = flags,
                MidiMacros = macros,
                ModuleType = moduleType,
                ChannelVolumes = channelVolumes,
                ChannelPanning = channelPanning,
                ChannelCount = channels,
                TrackCount = trackCount,
                RestartOrder = restart,
                DefaultSpeed = speed == 0 ? 6 : speed,
                DefaultTempo = tempo == 0 ? 125 : tempo,
                DefaultGlobalVolume = moduleType == Mo3ModuleType.It ? Math.Min(globalVolume, 128) * 2 : moduleType == Mo3ModuleType.S3m ? Math.Min(globalVolume, 64) * 4 : 256,
                SamplePreAmp = (int)Math.Min(samplePreAmp, 2000u),
                Orders = orders,
                Patterns = Array.AsReadOnly(patterns),
                Instruments = Array.AsReadOnly(instruments),
                Samples = Array.AsReadOnly(samples),
            };
        }

        private static void DecodeTrack(ReadOnlyMemory<byte> data, Mo3Cell[] cells, int rows, int channels, int channel, int pattern, Mo3ModuleType moduleType)
        {
            Mo3BinaryReader track = new(data);
            int row = 0;
            while (row < rows && track.Remaining > 0)
            {
                int status = track.Byte();
                if (status == 0)
                {
                    break;
                }

                int repeat = status >> 4;
                if (repeat == 0)
                {
                    throw new Mo3FormatException("track-repeat", $"Zero repeat at pattern {pattern}, row {row}, channel {channel}.");
                }

                Mo3Cell cell = Mo3Cell.Empty;
                for (int command = 0; command < (status & 15); command++)
                {
                    byte effect = track.Byte();
                    byte value = track.Byte();
                    cell = DecodeCommand(cell, effect, value, pattern, row, channel, moduleType);
                }

                int end = Math.Min(rows, row + repeat);
                while (row < end)
                {
                    cells[row++ * channels + channel] = cell;
                }
            }
        }

        private static Mo3Cell DecodeCommand(Mo3Cell cell, byte command, byte value, int pattern, int row, int channel, Mo3ModuleType moduleType)
        {
            switch (command)
            {
                case 0x01:
                    return cell with
                    {
                        Note = value >= 254 ? value : value >= 120 ? (byte)253 : (byte)(value + 1)
                    };
                case 0x02:
                    return cell with
                    {
                        Instrument = (ushort)(value + 1)
                    };
                case 0x06 when moduleType == Mo3ModuleType.It && cell.VolumeEffect == XmVolumeEffect.None:
                    ReadOnlySpan<byte> portaSpeeds = [0, 1, 4, 8, 16, 32, 64, 96, 128, 255];
                    int speedIndex = portaSpeeds.IndexOf(value);
                    if (speedIndex >= 0)
                    {
                        return cell with
                        {
                            VolumeEffect = XmVolumeEffect.TonePortamento,
                            Volume = (byte)speedIndex
                        };
                    }

                    break;
                case 0x07 when moduleType == Mo3ModuleType.It && cell.VolumeEffect == XmVolumeEffect.None && value < 10:
                    return cell with
                    {
                        VolumeEffect = XmVolumeEffect.VibratoDepth,
                        Volume = value
                    };
                case 0x0B when moduleType == Mo3ModuleType.It && cell.VolumeEffect == XmVolumeEffect.None && ((value & 3) == 0 || value == 255):
                    return cell with
                    {
                        VolumeEffect = XmVolumeEffect.Panning,
                        Volume = value == 255 ? (byte)64 : (byte)(value / 4)
                    };
                case 0x30:
                    return cell with
                    {
                        Volume = (byte)(value % 10),
                        VolumeEffect = value < 10 ? XmVolumeEffect.FineVolumeUp : value < 20 ? XmVolumeEffect.FineVolumeDown : value < 30 ? XmVolumeEffect.VolumeSlideUp : XmVolumeEffect.VolumeSlideDown
                    };
                case 0x31:
                case 0x32:
                    return cell with
                    {
                        Volume = value,
                        VolumeEffect = command == 0x31 ? XmVolumeEffect.PortaDown : XmVolumeEffect.PortaUp
                    };
                case 0x34 when value >= 223 && value <= 232:
                    return cell with
                    {
                        Volume = (byte)(value - 223),
                        VolumeEffect = XmVolumeEffect.SampleOffset
                    };
                case 0x06 when moduleType == Mo3ModuleType.Xm && cell.VolumeEffect == XmVolumeEffect.None && (value & 15) == 0:
                    return cell with
                    {
                        VolumeEffect = XmVolumeEffect.TonePortamento,
                        Volume = (byte)(value >> 4)
                    };
                case 0x0B when moduleType == Mo3ModuleType.Xm && cell.VolumeEffect == XmVolumeEffect.None && (value & 15) == 0:
                    return cell with
                    {
                        VolumeEffect = XmVolumeEffect.Panning,
                        Volume = (byte)(value / 4)
                    };
                case 0x0F when moduleType != Mo3ModuleType.Mod && cell.VolumeEffect == XmVolumeEffect.None && value <= 64:
                    return cell with
                    {
                        VolumeEffect = XmVolumeEffect.Volume,
                        Volume = value
                    };
                case 0x14:
                case 0x15:
                    return cell with
                    {
                        VolumeEffect = (value & 240) != 0 ? (command == 0x14 ? XmVolumeEffect.VolumeSlideUp : XmVolumeEffect.FineVolumeUp) : (command == 0x14 ? XmVolumeEffect.VolumeSlideDown : XmVolumeEffect.FineVolumeDown),
                        Volume = (byte)((value & 240) != 0 ? value >> 4 : value & 15),
                    };
                case 0x1B:
                    return cell with
                    {
                        VolumeEffect = (value & 240) != 0 ? XmVolumeEffect.PanSlideRight : XmVolumeEffect.PanSlideLeft,
                        Volume = (byte)((value & 240) != 0 ? value >> 4 : value & 15)
                    };
                case 0x1F:
                case 0x20:
                    return cell with
                    {
                        VolumeEffect = command == 0x1F ? XmVolumeEffect.VibratoSpeed : XmVolumeEffect.VibratoDepth,
                        Volume = value
                    };
            }

            XmEffect effect = command switch
            {
                0x03 => XmEffect.Arpeggio,
                0x04 => XmEffect.PortaUp,
                0x05 => XmEffect.PortaDown,
                0x06 => XmEffect.TonePortamento,
                0x07 => XmEffect.Vibrato,
                0x08 => XmEffect.TonePortamentoVolumeSlide,
                0x09 => XmEffect.VibratoVolumeSlide,
                0x0A => XmEffect.Tremolo,
                0x0B => XmEffect.Panning,
                0x0C => XmEffect.SampleOffset,
                0x0D => XmEffect.VolumeSlide,
                0x0E => XmEffect.OrderJump,
                0x0F => XmEffect.SetVolume,
                0x10 => XmEffect.PatternBreak,
                0x11 => XmEffect.Extended,
                0x12 => XmEffect.SpeedTempo,
                0x13 => XmEffect.Tremor,
                0x16 => XmEffect.GlobalVolume,
                0x17 => XmEffect.GlobalVolumeSlide,
                0x18 => XmEffect.KeyOff,
                0x19 => XmEffect.EnvelopePosition,
                0x1A => XmEffect.PanningSlide,
                0x1C => XmEffect.Retrigger,
                0x1D or 0x1E => XmEffect.ExtraFinePortamento,
                0x21 => XmEffect.Speed,
                0x22 => cell.Effect == XmEffect.TonePortamento ? XmEffect.TonePortamentoVolumeSlide : cell.Effect == XmEffect.Vibrato ? XmEffect.VibratoVolumeSlide : XmEffect.VolumeSlide,
                0x23 => XmEffect.PortaDown,
                0x24 => XmEffect.PortaUp,
                0x25 => XmEffect.Tremor,
                0x26 => XmEffect.Retrigger,
                0x27 => XmEffect.FineVibrato,
                0x28 => XmEffect.ChannelVolume,
                0x29 => XmEffect.ChannelVolumeSlide,
                0x2A => XmEffect.PanningSlide,
                0x2B => XmEffect.S3mExtended,
                0x2C => XmEffect.Tempo,
                0x2D => XmEffect.GlobalVolumeSlide,
                0x2E => XmEffect.Panbrello,
                0x2F => XmEffect.MidiMacro,
                0x36 => XmEffect.SmoothMidiMacro,
                0x37 => XmEffect.DelayCut,
                0x35 => XmEffect.ParameterExtension,
                0x33 => XmEffect.None,
                0x38 => XmEffect.Finetune,
                0x39 => XmEffect.SmoothFinetune,
                _ => throw new Mo3FormatException("command", $"Unsupported MO3 command 0x{command:X2} at pattern {pattern}, row {row}, channel {channel}."),
            };
            if (effect == XmEffect.PatternBreak && moduleType != Mo3ModuleType.It)
            {
                value = (byte)((value >> 4) * 10 + (value & 15));
            }
            else if (effect == XmEffect.ExtraFinePortamento)
            {
                value |= command == 0x1D ? (byte)0x10 : (byte)0x20;
            }

            return cell with
            {
                Effect = effect,
                Parameter = value
            };
        }

        private static Mo3Instrument ReadInstrument(Mo3BinaryReader music, int index, int sampleCount, byte version, Mo3ModuleType moduleType)
        {
            string name = music.NullString();
            if (version == 5)
            {
                music.NullString(); // Original instrument filename, not used for XM playback.
            }

            uint flags = music.UInt32();
            ushort[] map = new ushort[moduleType == Mo3ModuleType.Xm ? 96 : 120];
            byte[] noteMap = new byte[map.Length];
            for (int i = 0; i < 120; i++)
            {
                int mappedNote = music.UInt16();
                ushort sample = music.UInt16();
                if (i < map.Length)
                {
                    if (sample != ushort.MaxValue && sample >= sampleCount)
                    {
                        throw new Mo3FormatException("sample-map", $"Instrument {index + 1}, note {i + 1} references missing sample {sample + 1}.");
                    }

                    map[i] = sample;
                    noteMap[i] = (byte)Math.Min(mappedNote + 1, 255);
                }
            }

            Mo3Envelope volume = ReadEnvelope(music, "volume", index, moduleType);
            Mo3Envelope panning = ReadEnvelope(music, "panning", index, moduleType);
            Mo3Envelope pitch = ReadEnvelope(music, "pitch", index, moduleType);
            byte vibratoType = music.Byte();
            byte vibratoSweep = music.Byte();
            byte vibratoDepth = music.Byte();
            byte vibratoRate = music.Byte();
            int fadeOut = music.UInt16();
            byte midiChannel = music.Byte();
            music.Read(2); // MIDI bank/program.
            int midiBend = music.Byte();
            int globalVolume = music.Byte();
            int pan = music.UInt16();
            ReadOnlySpan<byte> extras = music.Read(11).Span;
            if (moduleType != Mo3ModuleType.It && ((flags & ~1u) != 0 || pitch.Enabled || extras.IndexOfAnyExcept((byte)0) >= 0))
            {
                throw new Mo3FormatException("instrument-feature", $"Instrument {index + 1} uses unsupported MIDI, pitch-envelope, or IT instrument features.");
            }

            return new Mo3Instrument
            {
                Name = name,
                SampleMap = map,
                NoteMap = noteMap,
                VolumeEnvelope = volume,
                PanningEnvelope = panning,
                PitchEnvelope = pitch,
                GlobalVolume = moduleType == Mo3ModuleType.It ? Math.Min(globalVolume, 128) / 2 : 64,
                NewNoteAction = PortableLibraryCompat.ReadAt(extras, 0),
                PitchPanSeparation = unchecked((sbyte)PortableLibraryCompat.ReadAt(extras, 1)),
                PitchPanCenter = PortableLibraryCompat.ReadAt(extras, 2),
                DuplicateCheck = PortableLibraryCompat.ReadAt(extras, 3),
                DuplicateAction = PortableLibraryCompat.ReadAt(extras, 4),
                VolumeSwing = Math.Min(100, PortableLibraryCompat.ReadAt(extras, 5) | (PortableLibraryCompat.ReadAt(extras, 6) << 8)),
                PanSwing = Math.Min(256, PortableLibraryCompat.ReadAt(extras, 7) | (PortableLibraryCompat.ReadAt(extras, 8) << 8)) / 4,
                FilterCutoff = (PortableLibraryCompat.ReadAt(extras, 9) & 128) != 0 ? PortableLibraryCompat.ReadAt(extras, 9) & 127 : -1,
                FilterResonance = (PortableLibraryCompat.ReadAt(extras, 10) & 128) != 0 ? PortableLibraryCompat.ReadAt(extras, 10) & 127 : -1,
                FadeOut = fadeOut,
                Panning = pan <= 256 ? pan : -1,
                DefaultPanning = pan <= 256 ? pan : 128,
                MidiPitchWheelDepth = midiChannel < 17 && (midiChannel > 0 || (flags & 1) != 0) ? midiBend : 2,
                VibratoType = vibratoType,
                VibratoSweep = vibratoSweep,
                VibratoDepth = vibratoDepth,
                VibratoRate = vibratoRate,
            };
        }

        private static Mo3Envelope ReadEnvelope(Mo3BinaryReader music, string kind, int instrument, Mo3ModuleType moduleType)
        {
            int flags = music.Byte();
            int count = music.Byte();
            int sustain = music.Byte();
            int sustainEnd = music.Byte();
            if (moduleType == Mo3ModuleType.Xm)
            {
                sustainEnd = sustain;
            }

            int loopStart = music.Byte();
            int loopEnd = music.Byte();
            if (count > 25 || (flags & ~(0x80 | 7 | (moduleType == Mo3ModuleType.It ? 0x30 : 0))) != 0)
            {
                throw new Mo3FormatException("envelope", $"Unsupported {kind} envelope flags/count in instrument {instrument + 1}.");
            }

            Mo3EnvelopePoint[] points = new Mo3EnvelopePoint[count];
            for (int i = 0; i < 25; i++)
            {
                int tick = music.Int16();
                int value = music.Int16();
                if (i < count)
                {
                    if (i > 0 && tick < points[i - 1].Tick)
                    {
                        tick = points[i - 1].Tick + 1; // OpenMPT's import normalization.
                    }

                    points[i] = new Mo3EnvelopePoint(tick, Math.Clamp(kind == "pitch" ? value >> 5 : value, 0, 64));
                }
            }

            bool enabled = (flags & 1) != 0;
            if (enabled && (count == 0 || points[0].Tick < 0 || ((flags & 2) != 0 && (sustain >= count || sustainEnd >= count || sustain > sustainEnd)) || ((flags & 4) != 0 && (loopStart > loopEnd || loopEnd >= count))))
            {
                throw new Mo3FormatException("envelope", $"Invalid {kind} envelope point references in instrument {instrument + 1}.");
            }

            return new Mo3Envelope
            {
                Carry = (flags & 0x20) != 0,
                Filter = (flags & 0x10) != 0,
                SustainEndPoint = sustainEnd,
                Enabled = enabled,
                Sustain = (flags & 2) != 0,
                Loop = (flags & 4) != 0,
                SustainPoint = sustain,
                LoopStartPoint = loopStart,
                LoopEndPoint = loopEnd,
                Points = points,
            };
        }

        private readonly record struct SampleHeader(string Name, int FineTune, int Transpose, int Volume, int Panning, int Length, int LoopStart, int LoopEnd, Mo3LoopMode LoopMode, Mo3SampleCompression Compression, int CompressedSize, int Delay, int Channels, int BitDepth, int SharedHeader, uint C5Speed, int GlobalVolume, int SustainStart, int SustainEnd, Mo3LoopMode SustainLoopMode, byte[] Vibrato);
        private static SampleHeader ReadSample(Mo3BinaryReader music, int index, byte version, Mo3ModuleType moduleType, uint moduleFlags)
        {
            string name = music.NullString();
            if (version == 5)
            {
                music.NullString(); // Original sample filename, not an external audio reference.
            }

            uint finetune = music.UInt32();
            int transpose = music.SignedByte();
            int volume = music.Byte();
            int pan = music.UInt16();
            uint length = music.UInt32();
            uint loopStart = music.UInt32();
            uint loopEnd = music.UInt32();
            int flags = music.UInt16();
            ReadOnlySpan<byte> vibrato = music.Read(4).Span;
            int globalVolume = music.Byte(); // IT sample gain, XM instrument association.
            uint sustainStart = music.UInt32();
            uint sustainEnd = music.UInt32();
            int compressedSize = music.Int32();
            int delay = music.UInt16();
            if (length > MaxSampleFrames || (moduleType is not (Mo3ModuleType.S3m or Mo3ModuleType.It) && finetune > 255))
            {
                throw new Mo3FormatException("sample-header", $"Sample {index + 1} has unsupported length or finetune.");
            }

            if (length != 0 && ((flags & ~0xF731) != 0 || (moduleType != Mo3ModuleType.It && (vibrato.IndexOfAnyExcept((byte)0) >= 0 || sustainStart != 0 || sustainEnd != 0))))
            {
                throw new Mo3FormatException("sample-feature", $"Sample {index + 1} requires unsupported sustain, sample auto-vibrato, or sample flags (flags 0x{flags:X4}).");
            }

            Mo3SampleCompression compression = (flags & 0xF000) switch
            {
                0 => Mo3SampleCompression.None,
                0x1000 => Mo3SampleCompression.Mpeg,
                0x2000 => Mo3SampleCompression.Delta,
                0x3000 => Mo3SampleCompression.Vorbis,
                0x4000 => Mo3SampleCompression.DeltaPrediction,
                0x7000 => Mo3SampleCompression.SharedVorbis,
                0x8000 => Mo3SampleCompression.Opl,
                _ => throw new Mo3FormatException("sample-codec", $"Unsupported sample compression 0x{flags & 0xF000:X4} in sample {index + 1}."),
            };
            if ((length != 0 && compression != Mo3SampleCompression.None && compressedSize == 0) || (compression == Mo3SampleCompression.None && compressedSize > 0))
            {
                throw new Mo3FormatException("sample-size", $"Invalid payload size in sample {index + 1}.");
            }

            Mo3LoopMode loop = length == 0 || (flags & 0x10) == 0 ? Mo3LoopMode.None : (flags & 0x20) != 0 ? Mo3LoopMode.PingPong : Mo3LoopMode.Forward;
            if (loop != Mo3LoopMode.None && (loopStart >= loopEnd || loopEnd > length))
            {
                throw new Mo3FormatException("sample-loop", $"Invalid loop [{loopStart}, {loopEnd}) for {length}-frame sample {index + 1}.");
            }

            if ((flags & 0x100) != 0 && (sustainStart >= sustainEnd || sustainEnd > length))
            {
                throw new Mo3FormatException("sample-loop", $"Invalid sustain loop [{sustainStart}, {sustainEnd}) for {length}-frame sample {index + 1}.");
            }

            int sharedHeader = version >= 5 && compression == Mo3SampleCompression.SharedVorbis ? music.Int16() : 0;
            return new SampleHeader(name, unchecked((sbyte)(finetune - (moduleType == Mo3ModuleType.Mtm ? 0u : 128u))), transpose, Math.Min(volume, 64), pan <= 256 ? pan : -1, (int)length, (int)loopStart, (int)loopEnd, loop, compression, compressedSize, delay, (flags & 0x400) != 0 ? 2 : 1, (flags & 1) != 0 ? 16 : 8, sharedHeader, moduleType is Mo3ModuleType.S3m or Mo3ModuleType.It ? version >= 5 || (moduleFlags & 1) == 0 ? finetune : (uint)Math.Clamp(Math.Round(8363 * Math.Pow(2, unchecked((int)(finetune + 1408)) / 1536.0)), 0, uint.MaxValue) : 8363, moduleType == Mo3ModuleType.It ? Math.Min(globalVolume, 64) : 64, (int)sustainStart, (int)sustainEnd, (flags & 0x100) == 0 ? Mo3LoopMode.None : (flags & 0x200) == 0 ? Mo3LoopMode.Forward : Mo3LoopMode.PingPong, vibrato.ToArray());
        }
    }
}
