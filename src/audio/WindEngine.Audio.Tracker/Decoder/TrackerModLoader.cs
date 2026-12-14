using System.Buffers.Binary;
using System.Text;

namespace WindEngine.Audio.Tracker.Decoder
{
    // MOD layout and nearest-period conversion follow OpenMPT Load_mod.cpp and MODTools.cpp.
    // Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
    // Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause; see
    // licenses/components/Mo3/LICENSE.OpenMPT.txt.
    internal static class TrackerModLoader
    {
        private const int SampleCount = 31;
        private const int Rows = 64;
        private const int OrdersOffset = 952;
        private const int PatternOffset = 1084;

        public static Mo3Module Load(ReadOnlyMemory<byte> data)
        {
            ReadOnlySpan<byte> bytes = data.Span;
            if (bytes.Length < PatternOffset)
            {
                throw new Mo3FormatException("mod-header", "Expected a 31-sample MOD header.");
            }

            int channels = ReadChannelCount(bytes.Slice(1080, 4));
            int orderCount = PortableLibraryCompat.ReadAt(bytes, 950);
            if (orderCount is < 1 or > 128)
            {
                throw new Mo3FormatException("mod-orders", "Expected between 1 and 128 orders.");
            }

            byte[] orders = bytes.Slice(OrdersOffset, orderCount).ToArray();
            int patternCount = 0;
            foreach (byte index in orders)
            {
                if (index >= 128)
                {
                    throw new Mo3FormatException("mod-orders", $"Invalid pattern index {index}.");
                }

                patternCount = Math.Max(patternCount, index + 1);
            }

            int sampleBytes = 0;
            for (int i = 0; i < SampleCount; i++)
            {
                sampleBytes += Word(bytes, 20 + i * 30 + 22) * 2;
            }

            int patternSize = Rows * channels * 4;
            // Some writers leave hidden patterns in the unused order table. Don't
            // mistake their pattern bytes for sample data if the file size matches.
            int storedPatterns = (bytes.Length - PatternOffset - sampleBytes) / patternSize;
            if (storedPatterns > patternCount && storedPatterns <= 128 &&
                bytes.Length == PatternOffset + storedPatterns * patternSize + sampleBytes)
            {
                var unusedOrders = bytes.Slice(OrdersOffset + orderCount, 128 - orderCount);
                for (int i = 0; i < unusedOrders.Length; i++)
                {
                    byte index = PortableLibraryCompat.ReadAt(unusedOrders, i);
                    if (index == storedPatterns - 1)
                    {
                        patternCount = storedPatterns;
                        break;
                    }
                }
            }

            int sampleOffset = PatternOffset + patternCount * patternSize;
            if (sampleOffset > bytes.Length - sampleBytes)
            {
                throw new Mo3FormatException("mod-data", "Truncated patterns or PCM samples, or unsupported packed sample variant.");
            }

            Mo3Pattern[] patterns = new Mo3Pattern[patternCount];
            int cursor = PatternOffset;
            for (int pattern = 0; pattern < patternCount; pattern++)
            {
                Mo3Cell[] cells = new Mo3Cell[Rows * channels];
                for (int i = 0; i < cells.Length; i++, cursor += 4)
                {
                    byte a = PortableLibraryCompat.ReadAt(bytes, cursor);
                    byte b = PortableLibraryCompat.ReadAt(bytes, cursor + 1);
                    byte c = PortableLibraryCompat.ReadAt(bytes, cursor + 2);
                    byte value = PortableLibraryCompat.ReadAt(bytes, cursor + 3);
                    int period = ((a & 15) << 8) | b;
                    int instrument = (a & 16) | (c >> 4);
                    var effect = (XmEffect)(c & 15);
                    if (effect == XmEffect.Arpeggio && value == 0)
                    {
                        effect = XmEffect.None;
                    }
                    else if (effect == XmEffect.PatternBreak)
                    {
                        value = (byte)((value >> 4) * 10 + (value & 15));
                    }

                    cells[i] = new Mo3Cell(FindNote(period), (ushort)instrument, XmVolumeEffect.None, 0, effect, value);
                }

                patterns[pattern] = new Mo3Pattern(Rows, channels, cells);
            }

            Mo3Sample[] samples = new Mo3Sample[SampleCount];
            for (int i = 0; i < samples.Length; i++)
            {
                int header = 20 + i * 30;
                int length = Word(bytes, header + 22) * 2;
                int fineTune = PortableLibraryCompat.ReadAt(bytes, header + 24) & 15;
                if (fineTune >= 8)
                {
                    fineTune -= 16;
                }

                int loopStart = Word(bytes, header + 26) * 2;
                int loopLength = Word(bytes, header + 28) * 2;
                if (loopLength > 2 && loopStart + loopLength > length && loopStart / 2 + loopLength <= length)
                {
                    // Some early exporters recorded the offset in bytes rather than words.
                    loopStart /= 2;
                }

                int loopEnd = Math.Min(length, loopStart + loopLength);
                bool loop = loopEnd - loopStart >= 4;
                if (channels == 4 && loopStart == 0 && loopEnd <= 8 && length > loopEnd)
                {
                    loop = false;
                }

                // Trackers often stored one word as the marker for an empty sample.
                short[] pcm = length <= 2 ? [] : new short[length];
                for (int frame = 0; frame < pcm.Length; frame++)
                {
                    pcm[frame] = (short)(unchecked((sbyte)PortableLibraryCompat.ReadAt(bytes, sampleOffset + frame)) * 256);
                }

                sampleOffset += length;
                samples[i] = new Mo3Sample
                {
                    Name = ReadName(bytes.Slice(header, 22)),
                    Data = pcm,
                    SourceBitDepth = 8,
                    FineTune = fineTune * 16,
                    Volume = Math.Min((int)PortableLibraryCompat.ReadAt(bytes, header + 25), 64),
                    DeclaredLength = pcm.Length,
                    DecodedFrameCount = pcm.Length,
                    LoopStart = loop ? loopStart : 0,
                    LoopEnd = loop ? loopEnd : 0,
                    LoopMode = loop ? Mo3LoopMode.Forward : Mo3LoopMode.None,
                };
            }

            byte[] panning = new byte[channels];
            byte[] channelVolumes = new byte[channels];
            Array.Fill(channelVolumes, (byte)64);
            for (int i = 0; i < channels; i++)
            {
                panning[i] = i % 4 is 0 or 3 ? (byte)64 : (byte)192;
            }

            int restart = PortableLibraryCompat.ReadAt(bytes, 951);
            return new Mo3Module
            {
                Name = ReadName(bytes[..20]),
                Flags = 0x80,
                ModuleType = Mo3ModuleType.Mod,
                ChannelCount = channels,
                TrackCount = patternCount * channels,
                Orders = orders,
                RestartOrder = restart < orderCount && (restart != 0x78 || channels != 4) ? restart : 0,
                DefaultSpeed = 6,
                DefaultTempo = 125,
                ChannelPanning = panning,
                ChannelVolumes = channelVolumes,
                SamplePreAmp = Math.Clamp(256 / channels, 32, 128),
                Patterns = patterns,
                Samples = samples,
            };
        }

        private static int ReadChannelCount(ReadOnlySpan<byte> signature)
        {
            if (signature.SequenceEqual("M.K."u8) || signature.SequenceEqual("M!K!"u8) || signature.SequenceEqual("PATT"u8))
            {
                return 4;
            }

            if (PortableLibraryCompat.ReadAt(signature, 0) is >= (byte)'1' and <= (byte)'9' && signature[1..].SequenceEqual("CHN"u8))
            {
                return PortableLibraryCompat.ReadAt(signature, 0) - '0';
            }

            if (PortableLibraryCompat.ReadAt(signature, 0) is >= (byte)'1' and <= (byte)'9' && PortableLibraryCompat.ReadAt(signature, 1) is >= (byte)'0' and <= (byte)'9' &&
                (signature[2..].SequenceEqual("CH"u8) || signature[2..].SequenceEqual("CN"u8)))
            {
                int count = 10 * (PortableLibraryCompat.ReadAt(signature, 0) - '0') + PortableLibraryCompat.ReadAt(signature, 1) - '0';
                if (count <= 32)
                {
                    return count;
                }
            }

            throw new Mo3FormatException("mod-signature", "Expected ProTracker M.K./M!K!/PATT or a 1–32-channel CHN/CH/CN MOD.");
        }

        private static byte FindNote(int period)
        {
            if (period is 0 or 0xFFF)
            {
                return 0;
            }

            // These are the renderer's untuned Paula periods, ordered from C to B.
            ReadOnlySpan<int> periods =
            [
                3424, 3232, 3048, 2880, 2712, 2560, 2416, 2280, 2152, 2032, 1920, 1812,
                1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907,
                856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453,
                428, 404, 381, 360, 339, 320, 302, 285, 269, 254, 240, 226,
                214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113,
                107, 101, 95, 90, 85, 80, 75, 71, 67, 63, 60, 56,
                53, 50, 47, 45, 42, 40, 37, 35, 33, 31, 30, 28,
                27, 25, 24, 23, 21, 20, 19, 18, 17, 16, 15, 14,
            ];
            int left = 0;
            int right = periods.Length - 1;
            while (left < right)
            {
                int middle = left + (right - left) / 2;
                if (PortableLibraryCompat.ReadAt(periods, middle) > period)
                {
                    left = middle + 1;
                }
                else
                {
                    right = middle;
                }
            }

            if (left > 0 && PortableLibraryCompat.ReadAt(periods, left - 1) - period < period - PortableLibraryCompat.ReadAt(periods, left))
            {
                left--;
            }

            return (byte)(left + 13);
        }

        private static int Word(ReadOnlySpan<byte> bytes, int offset) =>
            BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]);

        private static string ReadName(ReadOnlySpan<byte> bytes)
        {
            int end = bytes.IndexOf((byte)0);
            return PortableLibraryCompat.Latin1.GetString(end >= 0 ? bytes[..end] : bytes).TrimEnd();
        }
    }
}
