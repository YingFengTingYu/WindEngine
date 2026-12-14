using System.Buffers.Binary;
using System.Text;

// MTM layout and playback compatibility reference: OpenMPT soundlib/Load_mtm.cpp.
// Copyright (c) OpenMPT Project Developers and Contributors and Olivier Lapicque.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class TrackerMtmLoader
    {
        public static Mo3Module Load(ReadOnlyMemory<byte> data)
        {
            ReadOnlySpan<byte> file = data.Span;
            if (file.Length < 66 || !file[..3].SequenceEqual("MTM"u8) || PortableLibraryCompat.ReadAt(file, 3) >= 0x20)
            {
                throw new InvalidDataException("Invalid MultiTracker module header.");
            }

            int trackCount = U16(file, 24);
            int patternCount = PortableLibraryCompat.ReadAt(file, 26) + 1;
            int orderCount = PortableLibraryCompat.ReadAt(file, 27) + 1;
            int commentSize = U16(file, 28);
            int sampleCount = PortableLibraryCompat.ReadAt(file, 30);
            int rows = PortableLibraryCompat.ReadAt(file, 32) == 0 ? 64 : PortableLibraryCompat.ReadAt(file, 32);
            int channels = PortableLibraryCompat.ReadAt(file, 33);
            if (patternCount > 254 || orderCount > 128 || rows > 64 || channels is < 1 or > 32)
            {
                throw new InvalidDataException("Unsupported MultiTracker dimensions.");
            }

            int orderOffset = 66 + sampleCount * 37;
            int trackOffset = orderOffset + 128;
            int patternOffset = trackOffset + trackCount * 192;
            int commentOffset = patternOffset + patternCount * 64;
            int sampleOffset = commentOffset + commentSize;
            if (file.Length < sampleOffset)
            {
                throw new InvalidDataException("Truncated MultiTracker pattern or sample header.");
            }

            byte[] orders = file.Slice(orderOffset, orderCount).ToArray();
            int endMarker = Array.IndexOf(orders, (byte)255);
            if (endMarker >= 0) Array.Resize(ref orders, endMarker + 1);
            bool playable = false;
            foreach (byte pattern in orders)
            {
                if (pattern == 255) break;
                if (pattern == 254) continue;
                if (pattern >= patternCount) throw new InvalidDataException("MultiTracker order references a missing pattern.");
                playable = true;
            }

            if (!playable)
            {
                throw new InvalidDataException("MultiTracker module has no playable orders.");
            }

            Mo3Sample[] samples = new Mo3Sample[sampleCount];
            Mo3Instrument[] instruments = new Mo3Instrument[sampleCount];
            long decodedBytes = 0;
            for (int index = 0; index < sampleCount; index++)
            {
                ReadOnlySpan<byte> header = file.Slice(66 + index * 37, 37);
                uint length = U32(header, 22);
                if (length > file.Length - sampleOffset)
                {
                    throw new InvalidDataException("Truncated MultiTracker sample.");
                }

                int bytesPerFrame = (PortableLibraryCompat.ReadAt(header, 36) & 1) == 0 ? 1 : 2;
                if (length % bytesPerFrame != 0)
                {
                    throw new InvalidDataException("Misaligned MultiTracker sample.");
                }

                int frames = length <= 2 ? 0 : (int)length / bytesPerFrame;
                decodedBytes += frames * 2L;
                if (decodedBytes > 128 * 1024 * 1024)
                {
                    throw new InvalidDataException("MultiTracker samples exceed the decoded size limit.");
                }

                short[] pcm = new short[frames];
                ReadOnlySpan<byte> encoded = file.Slice(sampleOffset, (int)length);
                for (int frame = 0; frame < pcm.Length; frame++)
                {
                    pcm[frame] = bytesPerFrame == 1
                        ? (short)((PortableLibraryCompat.ReadAt(encoded, frame) - 128) * 256)
                        : unchecked((short)(U16(encoded, frame * 2) - 32768));
                }
                sampleOffset += (int)length;

                uint start = Math.Min(U32(header, 26), length);
                uint end = Math.Min(Math.Max(1u, U32(header, 30)) - 1, length);
                bool loop = start + 4 < end && end / bytesPerFrame <= frames;
                string name = Text(header[..22]);
                int fineTune = unchecked((sbyte)PortableLibraryCompat.ReadAt(header, 34));
                samples[index] = new Mo3Sample
                {
                    Name = name, Data = pcm, SourceBitDepth = bytesPerFrame * 8,
                    DeclaredLength = frames, DecodedFrameCount = frames,
                    FineTune = fineTune, C5Speed = (uint)Math.Round(8363 * Math.Pow(2, fineTune / 96.0)),
                    Volume = Math.Min(64, (int)PortableLibraryCompat.ReadAt(header, 35)), LoopMode = loop ? Mo3LoopMode.Forward : Mo3LoopMode.None,
                    LoopStart = loop ? (int)start / bytesPerFrame : 0, LoopEnd = loop ? (int)end / bytesPerFrame : 0,
                };
                ushort[] map = new ushort[96];
                Array.Fill(map, (ushort)index);
                instruments[index] = new Mo3Instrument { Name = name, SampleMap = map };
            }

            Mo3Cell[][] allCells = new Mo3Cell[patternCount][];
            bool anySpeed = false, anyTempo = false, bothOnOneRow = false;
            for (int pattern = 0; pattern < patternCount; pattern++)
            {
                Mo3Cell[] cells = allCells[pattern] = new Mo3Cell[rows * channels];
                Array.Fill(cells, Mo3Cell.Empty);
                for (int channel = 0; channel < channels; channel++)
                {
                    int track = U16(file, patternOffset + pattern * 64 + channel * 2);
                    if (track == 0) continue;
                    if (track > trackCount) throw new InvalidDataException("MultiTracker pattern references a missing track.");

                    for (int row = 0; row < rows; row++)
                    {
                        int offset = trackOffset + (track - 1) * 192 + row * 3;
                        byte note = (byte)(PortableLibraryCompat.ReadAt(file, offset) >> 2);
                        ushort instrument = (ushort)(((PortableLibraryCompat.ReadAt(file, offset) & 3) << 4) | (PortableLibraryCompat.ReadAt(file, offset + 1) >> 4));
                        if (instrument > samples.Length) throw new InvalidDataException("MultiTracker track references a missing sample.");
                        int command = PortableLibraryCompat.ReadAt(file, offset + 1) & 15;
                        byte param = PortableLibraryCompat.ReadAt(file, offset + 2);
                        XmEffect effect = (XmEffect)command;
                        if (command == 0 && param == 0 || command == 8 || command == 14 && (param >> 4) is 0 or 3 or 4 or 6 or 7 or 15)
                        {
                            effect = XmEffect.None;
                            param = 0;
                        }
                        else if (effect == XmEffect.PatternBreak) param = (byte)((param >> 4) * 10 + (param & 15));
                        else if (effect == XmEffect.VolumeSlide && (param & 0xf0) != 0) param &= 0xf0;
                        else if (effect == XmEffect.SpeedTempo && param > 0) effect = param < 32 ? XmEffect.Speed : XmEffect.Tempo;
                        cells[row * channels + channel] = new Mo3Cell(note == 0 ? (byte)0 : (byte)(note + 37), instrument, XmVolumeEffect.None, 0, effect, param);
                    }
                }

                for (int row = 0; row < rows; row++)
                {
                    bool speed = false, tempo = false;
                    foreach (Mo3Cell cell in cells.AsSpan(row * channels, channels))
                    {
                        speed |= cell.Effect == XmEffect.Speed;
                        tempo |= cell.Effect == XmEffect.Tempo;
                    }
                    anySpeed |= speed;
                    anyTempo |= tempo;
                    bothOnOneRow |= speed && tempo;
                }
            }

            // MultiTracker resets the other clock; modules using both on a row use DMP-style timing.
            if (anySpeed && anyTempo && !bothOnOneRow)
            {
                foreach (Mo3Cell[] cells in allCells)
                for (int row = 0; row < rows; row++)
                {
                    Span<Mo3Cell> rowCells = cells.AsSpan(row * channels, channels);
                    XmEffect clock = XmEffect.None;
                    int slot = -1;
                    for (int channel = 0; channel < rowCells.Length; channel++)
                    {
                        XmEffect effect = rowCells[channel].Effect;
                        if (effect is XmEffect.Speed or XmEffect.Tempo) clock = effect;
                        if (effect == XmEffect.None) slot = channel;
                    }
                    if (clock != XmEffect.None && slot >= 0)
                    {
                        rowCells[slot] = rowCells[slot] with
                        {
                            Effect = clock == XmEffect.Speed ? XmEffect.Tempo : XmEffect.Speed,
                            Parameter = clock == XmEffect.Speed ? (byte)125 : (byte)6,
                        };
                    }
                }
            }

            byte[] pans = new byte[channels];
            for (int channel = 0; channel < channels; channel++)
            {
                pans[channel] = (byte)(((PortableLibraryCompat.ReadAt(file, 34 + channel) & 15) << 4) + 8);
            }

            return new Mo3Module
            {
                ModuleType = Mo3ModuleType.Mtm, Name = Text(file.Slice(4, 20)),
                Message = Text(file.Slice(commentOffset, commentSize)),
                Orders = orders, Patterns = allCells.Select(cells => new Mo3Pattern(rows, channels, cells)).ToArray(),
                ChannelCount = channels, TrackCount = trackCount, ChannelPanning = pans,
                ChannelVolumes = Enumerable.Repeat((byte)64, channels).ToArray(),
                DefaultGlobalVolume = 128, DefaultSpeed = 6, DefaultTempo = 125, SamplePreAmp = 48,
                Samples = samples, Instruments = instruments,
            };
        }

        private static string Text(ReadOnlySpan<byte> data)
        {
            int nul = data.IndexOf((byte)0);
            return PortableLibraryCompat.Latin1.GetString(nul < 0 ? data : data[..nul]).TrimEnd();
        }
        private static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
        private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    }
}
