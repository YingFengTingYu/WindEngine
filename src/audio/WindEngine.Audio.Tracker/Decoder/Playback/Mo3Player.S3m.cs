#nullable enable
using System;

// S3M effects adapted from OpenMPT 0.8.7 soundlib/Snd_fx.cpp and Sndmix.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private static Mo3Cell RecallS3mEffect(ref XmChannel channel, Mo3Cell cell)
        {
            if (cell.Effect == XmEffect.None)
            {
                return cell;
            }

            if (cell.Parameter != 0)
            {
                channel.S3mMemory = cell.Parameter;
            }
            else if (cell.Effect is XmEffect.VolumeSlide or XmEffect.PortaUp or XmEffect.PortaDown or XmEffect.Tremor or XmEffect.Arpeggio or XmEffect.Retrigger or XmEffect.Tremolo or XmEffect.S3mExtended or XmEffect.TonePortamentoVolumeSlide or XmEffect.VibratoVolumeSlide)
            {
                cell = cell with
                {
                    Parameter = (byte)channel.S3mMemory
                };
            }

            return cell;
        }

        private bool ProcessTrackerEffect(ref XmChannel channel, int index, bool firstTick)
        {
            Mo3Cell cell = channel.Cell;
            int value = cell.Parameter;
            switch (cell.Effect)
            {
                case XmEffect.PortaUp:
                case XmEffect.PortaDown:
                    if (channel.Period != 0 && (value >= 0xE0 ? firstTick : !firstTick || this.speed == 1))
                    {
                        int amount = value >= 0xF0 ? (value & 15) * 4 : value >= 0xE0 ? value & 15 : value * 4;
                        channel.Period = SlideFrequency(channel.Period, cell.Effect == XmEffect.PortaUp ? amount : -amount);
                    }

                    return true;
                case XmEffect.VolumeSlide:
                case XmEffect.TonePortamentoVolumeSlide:
                case XmEffect.VibratoVolumeSlide:
                    if (cell.Effect == XmEffect.TonePortamentoVolumeSlide)
                    {
                        TonePortamento(ref channel, 0, !firstTick);
                    }
                    else if (cell.Effect == XmEffect.VibratoVolumeSlide)
                    {
                        SetVibrato(ref channel, 0);
                    }

                    channel.Volume = Math.Clamp(channel.Volume + S3mSlide(value, firstTick, this.module.ModuleType == Mo3ModuleType.S3m && (this.module.Flags & 4) != 0) * 4, 0, 256);
                    return true;
                case XmEffect.FineVibrato:
                    SetVibrato(ref channel, value);
                    return true;
                case XmEffect.Tremor:
                    if (firstTick)
                    {
                        if (this.module.ModuleType == Mo3ModuleType.It)
                        {
                            if ((this.module.Flags & 0x800) != 0)
                            {
                                value = Math.Max(0, (value >> 4) - 1) * 16 + Math.Max(0, (value & 15) - 1);
                            }

                            channel.TremorCount |= 0x80;
                        }

                        channel.TremorParameter = value;
                    }

                    return true;
                case XmEffect.Retrigger:
                    if (this.module.ModuleType == Mo3ModuleType.It)
                    {
                        if (firstTick && cell.Note != 0)
                        {
                            channel.RetriggerCount = value & 15;
                        }
                        else if (channel.RetriggerCount == 0 || --channel.RetriggerCount == 0)
                        {
                            channel.RetriggerCount = value & 15;
                            Retrigger(ref channel, index, value >> 4, false);
                        }

                        return true;
                    }

                    int interval = Math.Max(1, value & 15);
                    if (channel.RetriggerCount != 0 && channel.RetriggerCount % interval == 0)
                    {
                        Retrigger(ref channel, index, value >> 4, false);
                    }

                    channel.RetriggerCount++;
                    return true;
                case XmEffect.Speed:
                    if (firstTick && value != 0)
                    {
                        this.speed = value;
                    }

                    return true;
                case XmEffect.Tempo:
                    value = RememberTempo(ref channel.TempoMemory, ExtendedParameter(index, cell, out _));
                    if (value >= 32 && firstTick)
                    {
                        this.tempo = Math.Min(255, value);
                    }
                    else if (value < 32 && !firstTick)
                    {
                        this.tempo = Math.Clamp(this.tempo + (value < 16 ? -value : value & 15), 32, 255);
                    }

                    return true;
                case XmEffect.GlobalVolume:
                    if (firstTick && value <= (this.module.ModuleType == Mo3ModuleType.It ? 128 : 64))
                    {
                        this.globalVolume = value * (this.module.ModuleType == Mo3ModuleType.It ? 2 : 4);
                    }

                    return true;
                case XmEffect.ChannelVolume:
                    if (firstTick && value <= 64)
                    {
                        channel.GlobalVolume = value;
                        channel.FastRamp = true;
                    }

                    return true;
                case XmEffect.ChannelVolumeSlide:
                    value = Remember(ref channel.ChannelVolumeSlide, value);
                    channel.GlobalVolume = Math.Clamp(channel.GlobalVolume + S3mSlide(value, firstTick, false), 0, 64);
                    return true;
                case XmEffect.GlobalVolumeSlide:
                    value = Remember(ref (this.module.ModuleType == Mo3ModuleType.It ? ref channel.GlobalVolumeSlide : ref this.channels[0].GlobalVolumeSlide), value);
                    this.globalVolume = Math.Clamp(this.globalVolume + S3mSlide(value, firstTick, false) * (this.module.ModuleType == Mo3ModuleType.It ? 2 : 4), 0, 256);
                    return true;
                case XmEffect.PanningSlide:
                    value = Remember(ref channel.PanSlide, value);
                    channel.Panning = Math.Clamp(channel.Panning - S3mSlide(value, firstTick, false) * 4, 0, 256);
                    return true;
                case XmEffect.S3mExtended:
                    ProcessS3mExtended(ref channel, index, value, firstTick);
                    return true;
            }

            return false;
        }

        private int S3mSlide(int value, bool firstTick, bool fast)
        {
            int high = value >> 4;
            int low = value & 15;
            if (low == 15 && high != 0)
            {
                return firstTick ? high : 0;
            }

            if (high == 15 && low != 0)
            {
                return firstTick ? -low : 0;
            }

            if (this.module.ModuleType == Mo3ModuleType.It && high != 0 && low != 0)
            {
                return 0;
            }

            return !firstTick || fast || value is 0x0F or 0xF0 ? low != 0 ? -low : high : 0;
        }

        private void ScanS3mCell(ref XmChannel channel, Mo3Cell cell, int ticks)
        {
            switch (cell.Effect)
            {
                case XmEffect.ChannelVolume:
                    if (cell.Parameter <= 64)
                    {
                        channel.GlobalVolume = cell.Parameter;
                    }

                    break;
                case XmEffect.ChannelVolumeSlide:
                    int slide = Remember(ref channel.ChannelVolumeSlide, cell.Parameter);
                    channel.GlobalVolume = Math.Clamp(channel.GlobalVolume + S3mSlide(slide, true, false) + S3mSlide(slide, false, false) * ticks, 0, 64);
                    break;
                case XmEffect.Tempo:
                    Remember(ref channel.TempoMemory, cell.Parameter);
                    break;
                case XmEffect.FineVibrato:
                    SetVibrato(ref channel, cell.Parameter);
                    break;
                case XmEffect.S3mExtended:
                    if ((cell.Parameter >> 4) == 8)
                    {
                        channel.Panning = ((cell.Parameter & 15) * 256 + 8) / 15;
                    }
                    else if ((cell.Parameter >> 4) == 15)
                    {
                        channel.ActiveMacro = cell.Parameter & 15;
                    }

                    break;
            }
        }

        private void ProcessS3mExtended(ref XmChannel channel, int index, int value, bool firstTick)
        {
            int command = value >> 4;
            value &= 15;
            switch (command)
            {
                case 1:
                    channel.Glissando = value != 0;
                    break;
                case 2:
                    if (firstTick)
                    {
                        ReadOnlySpan<uint> frequencies = [7895, 7941, 7985, 8046, 8107, 8169, 8232, 8280, 8363, 8413, 8463, 8529, 8581, 8651, 8723, 8757];
                        channel.C5Speed = PortableLibraryCompat.ReadAt(frequencies, value);
                        if (channel.Period != 0)
                        {
                            channel.Period = NotePeriod(channel.Note, 0, channel.C5Speed);
                        }
                    }

                    break;
                case 3:
                    channel.VibratoType = value & 3;
                    break;
                case 4:
                    channel.TremoloType = value & 3;
                    break;
                case 5:
                    channel.PanbrelloType = value & 7;
                    break;
                case 6:
                    if (firstTick)
                    {
                        this.frameDelay += value;
                    }

                    break;
                case 7:
                    if (firstTick && this.module.ModuleType == Mo3ModuleType.It)
                    {
                        if (value <= 2)
                        {
                            for (int tail = 0; tail < this.tails.Length; tail++)
                            {
                                if (this.tailOwners[tail] != index || !this.tails[tail].Active)
                                {
                                    continue;
                                }

                                if (value == 1)
                                {
                                    KeyOff(ref this.tails[tail]);
                                }
                                else
                                {
                                    this.tails[tail].Fading = true;
                                    if (value == 0)
                                    {
                                        this.tails[tail].FadeOut = 0;
                                    }
                                }
                            }
                        }
                        else if (value <= 6)
                        {
                            channel.NewNoteAction = value - 3;
                        }
                        else if (value <= 12)
                        {
                            int bit = 1 << ((value - 7) / 2);
                            channel.EnvelopeMask = (value & 1) == 0 ? channel.EnvelopeMask | bit : channel.EnvelopeMask & ~bit;
                        }
                    }

                    break;
                case 9:
                    if (firstTick && value is 0 or 1)
                    {
                        channel.Surround = value == 1;
                        if (channel.Surround)
                        {
                            channel.Panning = 128;
                        }
                    }

                    break;
                case 10:
                    channel.HighOffset = value << 16;
                    break;
                case 8:
                    ProcessExtended(ref channel, index, 8, value, firstTick);
                    break;
                case 11:
                    if (firstTick)
                    {
                        int target = ProcessPatternLoop(ref this.channels[this.module.ModuleType == Mo3ModuleType.It ? index : 0], value, CurrentRow, this.channels);
                        if (target >= 0)
                        {
                            this.patternLoopRow = target;
                            ClearLoopVisits(this.visitedRows, CurrentOrder, target, CurrentRow);
                        }
                    }

                    break;
                case 12:
                    if (this.module.ModuleType == Mo3ModuleType.It && value == 0)
                    {
                        value = 1;
                    }

                    if (value != 0 && CurrentTick == value)
                    {
                        if (this.module.ModuleType == Mo3ModuleType.It)
                        {
                            channel.Active = false;
                            channel.Period = 0;
                        }

                        channel.Fading = true;
                        channel.FadeOut = 0;
                        channel.FastRamp = true;
                    }

                    break;
                case 14:
                    if (firstTick && this.patternDelay == 0)
                    {
                        this.patternDelay = value;
                    }

                    break;
                case 15:
                    if (this.module.ModuleType == Mo3ModuleType.It)
                    {
                        channel.ActiveMacro = value;
                    }

                    break;
            }
        }
    }
}
