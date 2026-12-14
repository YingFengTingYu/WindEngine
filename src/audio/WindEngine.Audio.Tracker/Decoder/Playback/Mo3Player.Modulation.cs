#nullable enable
using System;

// XM effects adapted from OpenMPT 0.8.7 Snd_fx.cpp and Sndmix.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private void ProcessAdditionalEffects(ref XmChannel channel, int index, bool firstTick)
        {
            Mo3Cell cell = channel.Cell;
            int value = cell.Volume;
            // FT2 executes slides before a delayed note, but skips tick 0 and
            // the delayed tick when that cell also supplies an instrument.
            bool doVolumeColumn = channel.DelayTick == 0 || (!firstTick && (CurrentTick != channel.DelayTick || cell.Instrument == 0));
            switch (doVolumeColumn && this.module.ModuleType != Mo3ModuleType.It ? cell.VolumeEffect : XmVolumeEffect.None)
            {
                case XmVolumeEffect.VolumeSlideUp:
                case XmVolumeEffect.VolumeSlideDown:
                    if (!firstTick)
                    {
                        channel.Volume = Math.Clamp(channel.Volume + (cell.VolumeEffect == XmVolumeEffect.VolumeSlideUp ? value : -value) * 4, 0, 256);
                    }

                    break;
                case XmVolumeEffect.FineVolumeUp:
                case XmVolumeEffect.FineVolumeDown:
                    if (firstTick)
                    {
                        channel.Volume = Math.Clamp(channel.Volume + (cell.VolumeEffect == XmVolumeEffect.FineVolumeUp ? value : -value) * 4, 0, 256);
                    }

                    break;
                case XmVolumeEffect.PanSlideLeft:
                case XmVolumeEffect.PanSlideRight:
                    if (!firstTick)
                    {
                        channel.Panning = cell.VolumeEffect == XmVolumeEffect.PanSlideLeft && value == 0 ? 0 : Math.Clamp(channel.Panning + (cell.VolumeEffect == XmVolumeEffect.PanSlideRight ? value : -value), 0, 256);
                    }

                    break;
                case XmVolumeEffect.VibratoSpeed:
                    if (value != 0)
                    {
                        channel.VibratoSpeed = value;
                    }

                    break;
                case XmVolumeEffect.VibratoDepth:
                    SetVibrato(ref channel, value);
                    break;
            }

            value = cell.Parameter;
            switch (cell.Effect)
            {
                case XmEffect.Panbrello:
                    if ((value >> 4) != 0)
                    {
                        channel.PanbrelloSpeed = value >> 4;
                    }

                    if ((value & 15) != 0)
                    {
                        channel.PanbrelloDepth = value & 15;
                    }

                    break;
                case XmEffect.Vibrato:
                    SetVibrato(ref channel, value);
                    break;
                case XmEffect.VibratoVolumeSlide:
                    SetVibrato(ref channel, 0);
                    break;
                case XmEffect.TonePortamentoVolumeSlide:
                    TonePortamento(ref channel, 0, !firstTick);
                    break;
                case XmEffect.Tremolo:
                    if ((value >> 4) != 0)
                    {
                        channel.TremoloSpeed = value >> 4;
                    }

                    if ((value & 15) != 0)
                    {
                        channel.TremoloDepth = (value & 15) * 4;
                    }

                    break;
                case XmEffect.Tremor:
                    if (firstTick)
                    {
                        if (value != 0)
                        {
                            channel.TremorParameter = value;
                        }

                        channel.TremorCount |= 0x80;
                    }

                    break;
                case XmEffect.GlobalVolume:
                    if (firstTick)
                    {
                        this.globalVolume = Math.Min(value, 64) * 4;
                    }

                    break;
                case XmEffect.GlobalVolumeSlide:
                    value = Remember(ref channel.GlobalVolumeSlide, value);
                    if (!firstTick)
                    {
                        this.globalVolume = Math.Clamp(this.globalVolume + Slide(value) * 4, 0, 256);
                    }

                    break;
                case XmEffect.PanningSlide:
                    value = Remember(ref channel.PanSlide, value);
                    if (!firstTick)
                    {
                        channel.Panning = Math.Clamp(channel.Panning + Slide(value), 0, 256);
                    }

                    break;
                case XmEffect.KeyOff:
                    if (CurrentTick == value)
                    {
                        KeyOff(ref channel);
                        if (channel.InstrumentData?.VolumeEnvelope.Enabled != true)
                        {
                            channel.Volume = 0;
                            channel.FastRamp = true;
                        }
                    }

                    break;
                case XmEffect.EnvelopePosition:
                    if (firstTick)
                    {
                        channel.VolumeEnvelopeTick = value;
                        // FT2 checks the volume envelope's sustain flag before setting pan position.
                        if (channel.InstrumentData?.VolumeEnvelope.Sustain == true)
                        {
                            channel.PanningEnvelopeTick = value;
                            channel.PanningEnvelopePaused = false;
                        }
                    }

                    break;
                case XmEffect.ExtraFinePortamento:
                    if ((value >> 4) == 1)
                    {
                        FinePortamento(ref channel, ref channel.ExtraFinePortaUp, value & 15, -1, firstTick);
                    }
                    else if ((value >> 4) == 2)
                    {
                        FinePortamento(ref channel, ref channel.ExtraFinePortaDown, value & 15, 1, firstTick);
                    }

                    break;
                case XmEffect.Retrigger:
                    if ((value & 15) == 0)
                    {
                        value |= channel.RetriggerParameter & 15;
                    }

                    if ((value & 240) == 0)
                    {
                        value |= channel.RetriggerParameter & 240;
                    }

                    channel.RetriggerParameter = value;
                    if (firstTick && cell.Instrument != 0 && cell.Note != 255)
                    {
                        channel.RetriggerCount = 1;
                    }

                    if (!(firstTick && cell.VolumeEffect == XmVolumeEffect.Volume && cell.Volume != 0))
                    {
                        if (channel.RetriggerCount >= (value & 15) && (!firstTick || cell.Note == 0))
                        {
                            Retrigger(ref channel, index, value >> 4, false);
                            channel.RetriggerCount = 0;
                        }

                        channel.RetriggerCount++;
                    }

                    break;
                case XmEffect.Extended:
                    ProcessExtended(ref channel, index, value >> 4, value & 15, firstTick);
                    break;
            }
        }

        private void ProcessExtended(ref XmChannel channel, int index, int command, int value, bool firstTick)
        {
            switch (command)
            {
                case 1:
                    FinePortamento(ref channel, ref channel.FinePortaUp, value, -4, firstTick);
                    break;
                case 2:
                    FinePortamento(ref channel, ref channel.FinePortaDown, value, 4, firstTick);
                    break;
                case 3:
                    channel.Glissando = value != 0;
                    break;
                case 4:
                    channel.VibratoType = value & 7;
                    break;
                case 5:
                    if (firstTick && channel.Cell.Note is >= 1 and <= 96)
                    {
                        channel.FineTune = this.module.ModuleType == Mo3ModuleType.Xm ? (value - 8) * 16 : this.module.ModuleType == Mo3ModuleType.Mod ? (value < 8 ? value : value - 16) * 16 : value * 16;
                        channel.Period = NotePeriod(channel.Note, channel.FineTune);
                    }

                    break;
                case 6:
                    if (firstTick)
                    {
                        int target = ProcessPatternLoop(ref channel, value, CurrentRow, this.channels);
                        if (value == 0)
                        {
                            this.nextPatternStartRow = CurrentRow;
                        }

                        if (target >= 0)
                        {
                            this.patternLoopRow = this.nextPatternStartRow = target;
                            if (this.pendingRow >= 0)
                            {
                                this.pendingRow = target;
                            }

                            ClearLoopVisits(this.visitedRows, CurrentOrder, target, CurrentRow);
                        }
                    }

                    break;
                case 7:
                    channel.TremoloType = value & 7;
                    break;
                case 8:
                    if (firstTick)
                    {
                        channel.Panning = (value * 256 + 8) / 15;
                        channel.Surround = false;
                        channel.FastRamp = true;
                    }

                    break;
                case 9:
                    if (this.module.ModuleType == Mo3ModuleType.Mod ? value != 0 && CurrentTick % this.speed % value == 0 && (!firstTick || channel.Cell.Note == 0) : this.module.ModuleType == Mo3ModuleType.Mtm ? value != 0 && CurrentTick == value : value == 0 ? firstTick : !firstTick && CurrentTick % value == 0)
                    {
                        Retrigger(ref channel, index, 0, true);
                    }

                    break;
                case 10:
                case 11:
                    value = this.module.ModuleType != Mo3ModuleType.Xm ? value : command == 10 ? Remember(ref channel.FineVolumeUp, value) : Remember(ref channel.FineVolumeDown, value);
                    if (firstTick)
                    {
                        channel.Volume = Math.Clamp(channel.Volume + (command == 10 ? value : -value) * 4, 0, 256);
                        channel.FastRamp |= this.module.ModuleType == Mo3ModuleType.Mod;
                    }

                    break;
                case 12:
                    if (CurrentTick == value)
                    {
                        channel.Volume = 0;
                        channel.FastRamp = true;
                    }

                    break;
                case 15:
                    if (this.module.ModuleType == Mo3ModuleType.Mod)
                    {
                        channel.InvertLoopSpeed = value;
                        if (firstTick)
                        {
                            InvertLoop(ref channel);
                        }
                    }
                    else
                    {
                        channel.ActiveMacro = value;
                    }

                    break;
                case 14:
                    if (firstTick)
                    {
                        this.patternDelay = value;
                    }

                    break;
            }
        }

        private int ProcessPatternLoop(ref XmChannel channel, int value, int row, XmChannel[] loopChannels)
        {
            if (value == 0)
            {
                channel.PatternLoopStart = row;
                return -1;
            }

            if (channel.PatternLoopCount != 0)
            {
                channel.PatternLoopCount--;
                if (channel.PatternLoopCount == 0)
                {
                    if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It)
                    {
                        channel.PatternLoopStart = row + 1;
                    }

                    return -1;
                }
            }
            else
            {
                if (this.module.ModuleType == Mo3ModuleType.Mtm)
                {
                    foreach (XmChannel other in loopChannels)
                    {
                        if (other.PatternLoopCount != 0)
                        {
                            return -1;
                        }
                    }
                }

                channel.PatternLoopCount = value;
            }

            return channel.PatternLoopStart;
        }

        private void ClearLoopVisits(bool[] visits, int order, int start, int end)
        {
            int rows = this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, order)].RowCount;
            start = Math.Clamp(start, 0, rows - 1);
            end = Math.Clamp(end, start, rows - 1);
            Array.Clear(visits, this.orderOffsets[order] + start, end - start + 1);
        }

        private void Retrigger(ref XmChannel channel, int index, int volumeCommand, bool resetEnvelopes)
        {
            var sample = channel.Sample;
            if (sample == null || channel.Note <= 0)
            {
                return;
            }

            channel.FilterEnabled = false;
            if (channel.FilterCutoff < 127)
            {
                SetupFilter(ref channel, true);
            }

            int volume = channel.Volume;
            if (channel.Cell.VolumeEffect != XmVolumeEffect.Volume)
            {
                ReadOnlySpan<int> factors = [0, 0, 0, 0, 0, 0, 10, 8, 0, 0, 0, 0, 0, 0, 24, 32];
                ReadOnlySpan<int> offsets = [0, -1, -2, -4, -8, -16, 0, 0, 0, 1, 2, 4, 8, 16, 0, 0];
                volume = PortableLibraryCompat.ReadAt(factors, volumeCommand) == 0 ? volume + PortableLibraryCompat.ReadAt(offsets, volumeCommand) * 4 : volume * PortableLibraryCompat.ReadAt(factors, volumeCommand) / 16;
            }

            if (this.module.ModuleType == Mo3ModuleType.S3m && sample.IsOpl)
            {
                channel.Volume = Math.Clamp(volume, 0, 256);
                return;
            }

            StartTail(ref channel, index);
            channel.Position = 0;
            channel.OplNewNote = sample.IsOpl;
            PrimeOplNote(ref channel, index);
            channel.Active = sample.Length > 0;
            channel.HasLooped = channel.Reverse = false;
            channel.LeftVolume = channel.RightVolume = 0;
            channel.Volume = Math.Clamp(volume, 0, 256);
            channel.FastRamp = true;
            if (resetEnvelopes)
            {
                ResetEnvelopes(ref channel);
            }
        }

        private static int Remember(ref int memory, int value)
        {
            if (value != 0)
            {
                memory = value;
            }

            return memory;
        }

        private void ScanAdditionalCell(ref XmChannel channel, Mo3Cell cell, int nonRowTicks)
        {
            switch (cell.Effect)
            {
                case XmEffect.MidiMacro:
                case XmEffect.SmoothMidiMacro:
                    ProcessMidiMacro(ref channel, cell.Parameter);
                    break;
                case XmEffect.Extended when (cell.Parameter >> 4) == 15:
                    channel.ActiveMacro = cell.Parameter & 15;
                    break;
                case XmEffect.Panbrello:
                    if ((cell.Parameter >> 4) != 0)
                    {
                        channel.PanbrelloSpeed = cell.Parameter >> 4;
                    }

                    if ((cell.Parameter & 15) != 0)
                    {
                        channel.PanbrelloDepth = cell.Parameter & 15;
                    }

                    channel.PanbrelloPosition = (channel.PanbrelloPosition + channel.PanbrelloSpeed * (nonRowTicks + 1)) & 255;
                    break;
                case XmEffect.Vibrato:
                    SetVibrato(ref channel, cell.Parameter);
                    break;
                case XmEffect.Tremolo:
                    if ((cell.Parameter >> 4) != 0)
                    {
                        channel.TremoloSpeed = cell.Parameter >> 4;
                    }

                    if ((cell.Parameter & 15) != 0)
                    {
                        channel.TremoloDepth = (cell.Parameter & 15) * 4;
                    }

                    break;
                case XmEffect.TonePortamentoVolumeSlide:
                case XmEffect.VibratoVolumeSlide:
                    Remember(ref channel.VolumeSlide, cell.Parameter);
                    break;
                case XmEffect.GlobalVolume:
                    int maximum = this.module.ModuleType == Mo3ModuleType.It ? 128 : 64;
                    if (cell.Parameter <= maximum || this.module.ModuleType is not (Mo3ModuleType.It or Mo3ModuleType.S3m))
                    {
                        this.globalVolume = Math.Min((int)cell.Parameter, maximum) * 256 / maximum;
                    }

                    break;
                case XmEffect.GlobalVolumeSlide:
                    int slide = Remember(ref channel.GlobalVolumeSlide, cell.Parameter);
                    int delta = this.module.ModuleType is Mo3ModuleType.It or Mo3ModuleType.S3m ? S3mSlide(slide, true, false) + S3mSlide(slide, false, false) * nonRowTicks : Slide(slide) * nonRowTicks;
                    this.globalVolume = Math.Clamp(this.globalVolume + delta * (this.module.ModuleType == Mo3ModuleType.It ? 2 : 4), 0, 256);
                    break;
                case XmEffect.Extended when (cell.Parameter >> 4) == 8:
                    channel.Panning = ((cell.Parameter & 15) * 256 + 8) / 15;
                    break;
            }

            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                int ticks = nonRowTicks + ((this.module.Flags & 0x800) != 0 ? 1 : 0);
                if (cell.Effect == XmEffect.Tremolo)
                {
                    channel.TremoloPosition = (channel.TremoloPosition + channel.TremoloSpeed * ticks * 4) & 255;
                }

                if (cell.Effect is XmEffect.Vibrato or XmEffect.FineVibrato or XmEffect.VibratoVolumeSlide)
                {
                    channel.VibratoPosition = (channel.VibratoPosition + channel.VibratoSpeed * ticks * 4) & 255;
                }
            }

            if (cell.VolumeEffect == XmVolumeEffect.Panning)
            {
                channel.Panning = Math.Min((int)cell.Volume, 64) * 4;
            }
            else if (cell.VolumeEffect == XmVolumeEffect.VibratoSpeed)
            {
                channel.VibratoSpeed = cell.Volume & 15;
            }
            else if (cell.VolumeEffect == XmVolumeEffect.VibratoDepth)
            {
                SetVibrato(ref channel, cell.Volume);
            }
        }

        private static int Slide(int value) => (value >> 4) != 0 ? value >> 4 : -(value & 15);
        private static void FinePortamento(ref XmChannel channel, ref int memory, int value, int scale, bool firstTick)
        {
            value = Remember(ref memory, value);
            if (firstTick && channel.Period != 0)
            {
                channel.Period = Math.Clamp(channel.Period + value * scale, 1, 65535);
            }
        }

        private static void SetVibrato(ref XmChannel channel, int value)
        {
            if ((value >> 4) != 0)
            {
                channel.VibratoSpeed = value >> 4;
            }

            if ((value & 15) != 0)
            {
                channel.VibratoDepth = (value & 15) * 4;
            }

            channel.VibratoActive = true;
        }

        private static int Waveform(int type, int position)
        {
            position &= 63;
            return (type & 3) switch
            {
                1 => (position < 32 ? 0 : 255) - position * 4,
                2 => position < 32 ? 127 : -127,
                3 => XmPitch.ModRandomTable[position],
                _ => XmPitch.ModSinusTable[position],
            };
        }

        private int ModulatePeriod(ref XmChannel channel, int period)
        {
            if (channel.Glissando && (channel.Cell.Effect is XmEffect.TonePortamento or XmEffect.TonePortamentoVolumeSlide || channel.Cell.VolumeEffect == XmVolumeEffect.TonePortamento))
            {
                period = XmPitch.Period(XmPitch.NoteFromPeriod(period, channel.FineTune, this.module.LinearSlides), channel.FineTune, this.module.LinearSlides);
            }

            if (channel.VibratoActive)
            {
                bool it = this.module.ModuleType == Mo3ModuleType.It;
                bool advance = CurrentTick != 0 || it && (this.module.Flags & 0x800) != 0;
                if (it && advance)
                {
                    channel.VibratoPosition = (channel.VibratoPosition + channel.VibratoSpeed * 4) & 255;
                }

                int delta = it ? ItWaveform(channel.VibratoType, channel.VibratoPosition) : Waveform(channel.VibratoType, channel.VibratoPosition);
                if ((channel.VibratoType & 3) == 1 && this.module.ModuleType is Mo3ModuleType.Xm or Mo3ModuleType.Mod)
                {
                    delta = -delta;
                }

                int depth = channel.VibratoDepth;
                if (it)
                {
                    if (channel.Cell.Effect == XmEffect.FineVibrato)
                    {
                        depth /= 4;
                    }

                    int amount = (this.module.Flags & 0x800) == 0 ? -delta * depth / 32 : delta * depth / 64;
                    period = SlideFrequency(period, amount);
                }
                else
                {
                    int amount = delta * depth / (this.module.ModuleType == Mo3ModuleType.Mtm ? 128 : channel.Cell.Effect == XmEffect.FineVibrato ? 256 : 64);
                    period = this.module.ModuleType == Mo3ModuleType.S3m ? SlideFrequency(period, -amount) : period + amount;
                }

                if (!it && advance)
                {
                    channel.VibratoPosition = (channel.VibratoPosition + channel.VibratoSpeed) & 63;
                }
            }

            Mo3Instrument? instrument = channel.InstrumentData;
            if (instrument != null && instrument.VibratoDepth != 0)
            {
                int depth = channel.AutoVibratoDepth;
                int full = instrument.VibratoDepth * 256;
                if (instrument.VibratoSweep == 0)
                {
                    depth = full;
                }
                else
                {
                    if (!channel.KeyOff && depth <= full)
                    {
                        depth += full / instrument.VibratoSweep;
                        channel.AutoVibratoDepth = depth;
                    }

                    if (depth > full)
                    {
                        depth = full;
                    }
                    else if (channel.KeyOff)
                    {
                        depth = full / instrument.VibratoSweep;
                    }
                }

                int phase = channel.AutoVibratoPosition = (channel.AutoVibratoPosition + instrument.VibratoRate) & 255;
                int delta = instrument.VibratoType switch
                {
                    1 => (phase & 128) != 0 ? 64 : -64,
                    2 => ((64 + phase / 2) & 127) - 64,
                    3 => ((64 - phase / 2) & 127) - 64,
                    _ => -XmPitch.ITSinusTable[phase],
                };
                period += (delta * depth / 256) / 64;
            }

            return period;
        }

        private int ModulateVolume(ref XmChannel channel)
        {
            int volume = channel.Volume;
            if (channel.Cell.Effect == XmEffect.Tremolo)
            {
                int delta = this.module.ModuleType == Mo3ModuleType.It ? ItWaveform(channel.TremoloType, channel.TremoloPosition) : Waveform(channel.TremoloType, channel.TremoloPosition);
                if ((channel.TremoloType & 3) == 1 && this.module.ModuleType is Mo3ModuleType.Xm or Mo3ModuleType.Mod)
                {
                    int ramp = (channel.TremoloPosition * 4) & 127;
                    int phase = channel.VibratoPosition + (CurrentTick != 0 && channel.VibratoActive ? channel.VibratoSpeed : 0);
                    if ((phase & 63) >= 32)
                    {
                        ramp ^= 127;
                    }

                    delta = (channel.TremoloPosition & 63) >= 32 ? -ramp : ramp;
                }

                if (volume > 0 || this.module.ModuleType == Mo3ModuleType.It)
                {
                    volume += delta * channel.TremoloDepth / (this.module.ModuleType is Mo3ModuleType.Mtm or Mo3ModuleType.S3m ? 64 : 32);
                }

                if (CurrentTick != 0 || this.module.ModuleType == Mo3ModuleType.It && (this.module.Flags & 0x800) != 0)
                {
                    channel.TremoloPosition = (channel.TremoloPosition + channel.TremoloSpeed * (this.module.ModuleType == Mo3ModuleType.It ? 4 : 1)) & (this.module.ModuleType == Mo3ModuleType.It ? 255 : 63);
                }
            }

            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                if (channel.Cell.Effect == XmEffect.Tremor)
                {
                    if ((channel.TremorCount & 0x80) != 0 && channel.Active)
                    {
                        channel.TremorCount = channel.TremorCount switch
                        {
                            0x80 => (channel.TremorParameter >> 4) | 0xC0,
                            0xC0 => (channel.TremorParameter & 15) | 0x80,
                            _ => channel.TremorCount - 1,
                        };
                    }

                    if ((channel.TremorCount & 0xC0) == 0x80)
                    {
                        volume = 0;
                    }

                    channel.FastRamp = true;
                }

                return volume;
            }

            if (this.module.ModuleType == Mo3ModuleType.S3m)
            {
                if (channel.Cell.Effect == XmEffect.Tremor)
                {
                    int on = (channel.TremorParameter >> 4) + 1;
                    int total = on + (channel.TremorParameter & 15) + 1;
                    channel.TremorCount %= total;
                    if (channel.TremorCount >= on)
                    {
                        volume = 0;
                    }

                    channel.TremorCount++;
                    channel.FastRamp = true;
                }

                return volume;
            }

            if ((channel.TremorCount & 0x80) != 0)
            {
                if (CurrentTick != 0 && channel.Cell.Effect == XmEffect.Tremor)
                {
                    channel.TremorCount &= ~0x20;
                    channel.TremorCount = channel.TremorCount switch
                    {
                        0x80 => (channel.TremorParameter >> 4) | 0xC0,
                        0xC0 => (channel.TremorParameter & 15) | 0x80,
                        _ => channel.TremorCount - 1,
                    };
                    channel.FastRamp = true;
                }

                if ((channel.TremorCount & 0xE0) == 0x80)
                {
                    volume = 0;
                }
            }

            return volume;
        }
    }
}
