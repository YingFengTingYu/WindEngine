#nullable enable
using System;

// MOD / MTM pitch and sample-mode playback adapted from OpenMPT 0.8.7,
// soundlib/Snd_fx.cpp, Tables.cpp and Load_mo3.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private int NotePeriod(int note, int fineTune, uint c5Speed = 8363)
        {
            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                int index = Math.Clamp(note - 1, 0, 119);
                return (int)Math.Min(int.MaxValue, (ulong)(c5Speed == 0 ? 8363 : c5Speed) * (linearSlideUpTable[(index % 12) * 16] << (index / 12)) / (65536 << 5));
            }

            if (this.module.ModuleType == Mo3ModuleType.S3m)
            {
                ReadOnlySpan<int> periods = [1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907];
                int index = Math.Max(0, note + 11);
                long period = (long)PortableLibraryCompat.ReadAt(periods, index % 12) << 5;
                return (int)(this.module.LinearSlides ? period >> (index / 12) : 8363 * period / ((long)(c5Speed == 0 ? 8363 : c5Speed) << (index / 12)));
            }

            if (this.module.ModuleType == Mo3ModuleType.Mod && !this.module.LinearSlides)
            {
                int index = Math.Max(0, note + 11);
                int fine = (fineTune >> 4) & 15;
                return fine != 0 || index < 24 || index >= 108 ? (proTrackerTunedPeriods[fine * 12 + index % 12] << 5) >> (index / 12) : proTrackerPeriodTable[index - 24] << 2;
            }

            return XmPitch.Period(note, fineTune, this.module.LinearSlides);
        }

        private uint PeriodFrequency(int period, uint c5Speed)
        {
            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                return (uint)Math.Min(uint.MaxValue, (long)period * 16);
            }

            if (this.module.ModuleType == Mo3ModuleType.S3m)
            {
                return (uint)((ulong)(this.module.LinearSlides ? c5Speed : 8363u) * 1712 * 16 / (uint)period);
            }

            return this.module.ModuleType == Mo3ModuleType.Mod && !this.module.LinearSlides ? (uint)((3546895L * 4 * 16) / period) : XmPitch.Frequency16(period, this.module.LinearSlides, !this.module.ModPlugMode);
        }

        private void TriggerLegacyCell(ref XmChannel channel, bool portamento, int index)
        {
            Mo3Cell cell = channel.Cell;
            int note = cell.Note;
            if (cell.Instrument != 0)
            {
                channel.PendingInstrument = cell.Instrument;
                if (cell.Instrument <= this.module.Samples.Count)
                {
                    Mo3Sample selected = this.module.Samples[cell.Instrument - 1];
                    channel.Volume = selected.Volume * 4;
                    if (selected.Panning >= 0)
                    {
                        channel.Panning = selected.Panning;
                        channel.Surround = false;
                    }

                    channel.FastRamp = true;
                }
            }

            if (this.module.ModuleType == Mo3ModuleType.S3m && note >= 253 && channel.Sample?.IsOpl == true)
            {
                channel.KeyOff = true;
                return;
            }

            if (this.module.ModuleType == Mo3ModuleType.It && note >= 253)
            {
                if (note == 255)
                {
                    KeyOff(ref channel);
                }
                else
                {
                    channel.Fading = true;
                    if (note == 254)
                    {
                        channel.FadeOut = 0;
                        channel.Active = false;
                        channel.Note = 0;
                    }
                }

                return;
            }

            if (note == 255)
            {
                channel.Volume = 0;
                channel.FastRamp = true;
                return;
            }

            if (note == 0)
            {
                return;
            }

            int sampleIndex = (channel.PendingInstrument != 0 ? channel.PendingInstrument : channel.Instrument) - 1;
            if ((uint)sampleIndex >= this.module.Samples.Count)
            {
                return;
            }

            Mo3Sample sample = this.playbackSamples[sampleIndex];
            int fineTune = this.module.ModuleType == Mo3ModuleType.Mtm ? sample.FineTune * 16 : sample.FineTune;
            int pitchNote = note + sample.RelativeNote + (this.module.ModuleType == Mo3ModuleType.Mtm ? 1 : 0);
            int period = NotePeriod(pitchNote, fineTune, sample.C5Speed);
            channel.C5Speed = sample.C5Speed;
            channel.Note = pitchNote;
            channel.PatternNote = note;
            channel.FineTune = fineTune;
            if (portamento && channel.Period != 0)
            {
                channel.TargetPeriod = period;
                return;
            }

            StartTail(ref channel, index);
            if (channel.Sample == null && channel.PendingInstrument != 0)
            {
                channel.Volume = sample.Volume * 4;
            }

            channel.Instrument = sampleIndex + 1;
            channel.PendingInstrument = 0;
            channel.Sample = this.module.ModuleType == Mo3ModuleType.It ? this.sustainSamples[sampleIndex] : sample;
            channel.AutoVibratoDepth = channel.AutoVibratoPosition = 0;
            channel.SampleIndex = sampleIndex;
            channel.RelativeNote = sample.RelativeNote;
            channel.InstrumentData = null;
            channel.Period = period;
            channel.Position = 0;
            channel.Active = sample.Length != 0;
            channel.HasLooped = channel.Reverse = channel.KeyOff = channel.Fading = false;
            channel.FadeOut = 65536;
            channel.PanbrelloOffset = 0;
            if (this.module.ModuleType != Mo3ModuleType.It)
            {
                channel.RetriggerCount = channel.TremorCount = 0;
            }

            channel.LeftVolume = channel.RightVolume = 0;
            channel.FastRamp = true;
            if ((channel.VibratoType & 4) == 0)
            {
                channel.VibratoPosition = this.module.ModuleType == Mo3ModuleType.Mtm ? 32 : 0;
            }

            if (this.module.ModuleType != Mo3ModuleType.It && (channel.TremoloType & 4) == 0)
            {
                channel.TremoloPosition = 0;
            }
        }

        private void InvertLoop(ref XmChannel channel)
        {
            Mo3Sample? sample = channel.Sample;
            if (this.module.ModuleType != Mo3ModuleType.Mod || channel.InvertLoopSpeed == 0 || sample == null || sample.LoopMode == Mo3LoopMode.None || (uint)channel.SampleIndex >= this.mutableSamples.Length)
            {
                return;
            }

            short[]? pcm = this.mutableSamples[channel.SampleIndex];
            if (pcm == null)
            {
                return;
            }

            ReadOnlySpan<int> speeds = [0, 5, 6, 7, 8, 10, 11, 13, 16, 19, 22, 26, 32, 43, 64, 128];
            channel.InvertLoopDelay = (channel.InvertLoopDelay + PortableLibraryCompat.ReadAt(speeds, channel.InvertLoopSpeed & 15)) & 255;
            if (channel.InvertLoopDelay < 128)
            {
                return;
            }

            channel.InvertLoopDelay = 0;
            channel.InvertLoopOffset++;
            if (channel.InvertLoopOffset >= sample.LoopEnd - sample.LoopStart)
            {
                channel.InvertLoopOffset = 0;
            }

            int position = (sample.LoopStart + channel.InvertLoopOffset) * sample.Channels;
            for (int i = 0; i < sample.Channels; i++)
            {
                pcm[position + i] = unchecked((short)(~pcm[position + i] & (sample.SourceBitDepth == 8 ? 0xFF00 : 0xFFFF)));
            }
        }

        private static readonly int[] proTrackerPeriodTable = [2 * 1712, 2 * 1616, 2 * 1524, 2 * 1440, 2 * 1356, 2 * 1280, 2 * 1208, 2 * 1140, 2 * 1076, 2 * 1016, 2 * 960, 2 * 906, 1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907, 856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453, 428, 404, 381, 360, 339, 320, 302, 285, 269, 254, 240, 226, 214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113, 107, 101, 95, 90, 85, 80, 75, 71, 67, 63, 60, 56, 53, 50, 47, 45, 42, 40, 37, 35, 33, 31, 30, 28];
        private static readonly int[] proTrackerTunedPeriods = [1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907, 1700, 1604, 1514, 1430, 1348, 1274, 1202, 1134, 1070, 1010, 954, 900, 1688, 1592, 1504, 1418, 1340, 1264, 1194, 1126, 1064, 1004, 948, 894, 1676, 1582, 1492, 1408, 1330, 1256, 1184, 1118, 1056, 996, 940, 888, 1664, 1570, 1482, 1398, 1320, 1246, 1176, 1110, 1048, 990, 934, 882, 1652, 1558, 1472, 1388, 1310, 1238, 1168, 1102, 1040, 982, 926, 874, 1640, 1548, 1460, 1378, 1302, 1228, 1160, 1094, 1032, 974, 920, 868, 1628, 1536, 1450, 1368, 1292, 1220, 1150, 1086, 1026, 968, 914, 862, 1814, 1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 1800, 1700, 1604, 1514, 1430, 1350, 1272, 1202, 1134, 1070, 1010, 954, 1788, 1688, 1592, 1504, 1418, 1340, 1264, 1194, 1126, 1064, 1004, 948, 1774, 1676, 1582, 1492, 1408, 1330, 1256, 1184, 1118, 1056, 996, 940, 1762, 1664, 1570, 1482, 1398, 1320, 1246, 1176, 1110, 1048, 988, 934, 1750, 1652, 1558, 1472, 1388, 1310, 1238, 1168, 1102, 1040, 982, 926, 1736, 1640, 1548, 1460, 1378, 1302, 1228, 1160, 1094, 1032, 974, 920, 1724, 1628, 1536, 1450, 1368, 1292, 1220, 1150, 1086, 1026, 968, 914];
    }
}
