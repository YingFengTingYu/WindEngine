#nullable enable
using System;
using System.Collections.Generic;

// Seek scanning adapted from OpenMPT 0.8.7 GetLength(eAdjust), soundlib/Snd_fx.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt in the repository.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        internal sealed class SequenceTimeline(int referenceOrder)
        {
            internal readonly int ReferenceOrder = referenceOrder;
            internal readonly List<(int Order, int Row, double Seconds)> Rows = [];
            internal bool ContainsReference;
            internal double Duration;
        }

        internal SequenceTimeline GetSequenceTimeline(int referenceOrder)
        {
            SequenceTimeline timeline = new(referenceOrder);
            timeline.Duration = ScanSequence(-1, -1, false, timeline);
            return timeline;
        }

        private double ScanSequence(int targetOrder, int targetRow, bool restoreState, SequenceTimeline? timeline = null)
        {
            PortableLibraryCompat.ClearArray(this.scanVisitedRows);
            PortableLibraryCompat.ClearArray(this.scanLoopChannels);
            int order = 0;
            int row = 0;
            NormalizeOrder(ref order, ref row);
            int scanSpeed = this.module.DefaultSpeed;
            int scanTempo = this.module.DefaultTempo;
            int scanNextPatternStartRow = 0;
            int scannedRows = 0;
            double elapsed = 0;
            int scanSampleRate = restoreState && this.hasRendered ? SampleRate : 48000;
            if (restoreState)
            {
                this.globalVolume = this.module.DefaultGlobalVolume;
                for (int channel = 0; channel < this.channels.Length; channel++)
                {
                    ResetChannel(ref this.channels[channel], channel);
                }
            }

            while (true)
            {
                if (++scannedRows > 4 * 1024 * 1024)
                {
                    throw new Mo3FormatException("sequence-limit", "Sequence scan exceeds 4194304 rows including pattern loops.");
                }

                if (order == targetOrder && row == targetRow)
                {
                    if (restoreState)
                    {
                        this.speed = scanSpeed;
                        this.tempo = scanTempo;
                        this.nextPatternStartRow = scanNextPatternStartRow;
                        for (int channel = 0; channel < this.channels.Length; channel++)
                        {
                            if (this.channels[channel].ExplicitSeekVolume >= 0)
                            {
                                this.channels[channel].Volume = Math.Min(this.channels[channel].ExplicitSeekVolume, 64) * 4;
                            }
                        }
                    }

                    return elapsed;
                }

                if (timeline != null && !timeline.ContainsReference && order == timeline.ReferenceOrder && row == 0)
                {
                    timeline.ContainsReference = true;
                    elapsed = 0;
                    // 游戏从指定 order 开始，不能把前一个子曲目末尾的空白分隔行算进去。
                    PortableLibraryCompat.ClearArray(this.scanVisitedRows);
                }

                int rowIndex = this.orderOffsets[order] + row;
                if (this.scanVisitedRows[rowIndex])
                {
                    if (timeline?.ContainsReference == true || (targetOrder < 0 && timeline == null))
                    {
                        return elapsed;
                    }

                    bool found = false;
                    for (int candidateOrder = 0; candidateOrder < this.module.Orders.Length && !found; candidateOrder++)
                    {
                        if (PortableLibraryCompat.ReadAt(this.module.Orders.Span, candidateOrder) >= 254)
                        {
                            continue;
                        }

                        int rowCount = this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, candidateOrder)].RowCount;
                        bool unplayed = true;
                        for (int candidateRow = 0; candidateRow < rowCount; candidateRow++)
                        {
                            if (this.scanVisitedRows[this.orderOffsets[candidateOrder] + candidateRow])
                            {
                                unplayed = false;
                                break;
                            }
                        }

                        if (unplayed)
                        {
                            order = candidateOrder;
                            row = 0;
                            found = true;
                        }
                    }

                    if (!found)
                    {
                        if (timeline != null)
                        {
                            timeline.Rows.Clear();
                            return 0;
                        }

                        // An unplayed row in a partly visited order is not a separate subsong.
                        // GetLength(eAdjust) retains SetCurrentOrder's stopped playback state
                        // and restores only default global timing when such a target is not found.
                        this.speed = this.module.DefaultSpeed;
                        this.tempo = this.module.DefaultTempo;
                        this.globalVolume = this.module.DefaultGlobalVolume;
                        for (int channel = 0; channel < this.channels.Length; channel++)
                        {
                            this.channels[channel] = this.seekBackup[channel];
                            if (targetOrder == 0)
                            {
                                ResetChannel(ref this.channels[channel], channel);
                            }
                            else
                            {
                                this.channels[channel].Period = 0;
                                this.channels[channel].Note = 0;
                                this.channels[channel].TargetPeriod = 0;
                                this.channels[channel].Active = false;
                                this.channels[channel].Increment = 0;
                                this.channels[channel].Cell = Mo3Cell.Empty;
                            }
                        }

                        return elapsed;
                    }

                    elapsed = 0;
                    timeline?.Rows.Clear();
                    scanSpeed = this.module.DefaultSpeed;
                    scanTempo = this.module.DefaultTempo;
                    scanNextPatternStartRow = 0;
                    PortableLibraryCompat.ClearArray(this.scanLoopChannels);
                    if (restoreState)
                    {
                        this.globalVolume = this.module.DefaultGlobalVolume;
                        for (int channel = 0; channel < this.channels.Length; channel++)
                        {
                            ResetChannel(ref this.channels[channel], channel);
                        }
                    }

                    continue;
                }

                this.scanVisitedRows[rowIndex] = true;
                if (timeline?.ContainsReference == true)
                {
                    timeline.Rows.Add((order, row, elapsed));
                }

                Mo3Pattern pattern = this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, order)];
                int jumpOrder = -1;
                int breakRow = -1;
                int loopRow = -1;
                int delay = 0;
                int tickDelay = 0;
                for (int channelIndex = 0; channelIndex < this.channels.Length; channelIndex++)
                {
                    Mo3Cell cell = pattern.GetCell(row, channelIndex);
                    if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It)
                    {
                        cell = this.module.ModuleType == Mo3ModuleType.It ? RecallItEffect(ref this.scanLoopChannels[channelIndex], cell) : RecallS3mEffect(ref this.scanLoopChannels[channelIndex], cell);
                    }

                    switch (cell.Effect)
                    {
                        case XmEffect.Speed:
                            if (cell.Parameter != 0)
                            {
                                scanSpeed = cell.Parameter;
                            }

                            break;
                        case XmEffect.Tempo:
                            int tempoValue = RememberTempo(ref this.scanLoopChannels[channelIndex].TempoMemory, ExtendedParameter(pattern, row, channelIndex, cell, out _));
                            if (tempoValue >= 32)
                            {
                                scanTempo = Math.Min(255, tempoValue);
                            }

                            break;
                        case XmEffect.SpeedTempo:
                            if (cell.Parameter != 0 && (cell.Parameter < 32 || (this.module.Flags & 0x80000) != 0))
                            {
                                scanSpeed = cell.Parameter;
                            }
                            else if (cell.Parameter >= 32)
                            {
                                scanTempo = Math.Min(255, ExtendedParameter(pattern, row, channelIndex, cell, out _));
                            }

                            break;
                        case XmEffect.OrderJump:
                            jumpOrder = ExtendedParameter(pattern, row, channelIndex, cell, out _);
                            breakRow = 0;
                            break;
                        case XmEffect.PatternBreak:
                            breakRow = ExtendedParameter(pattern, row, channelIndex, cell, out _);
                            break;
                        case XmEffect.S3mExtended:
                            if ((pattern.GetCell(row, channelIndex).Parameter >> 4) == 6)
                            {
                                tickDelay += cell.Parameter & 15;
                            }
                            else if ((pattern.GetCell(row, channelIndex).Parameter >> 4) == 14 && delay == 0)
                            {
                                delay = cell.Parameter & 15;
                            }
                            else if ((cell.Parameter >> 4) == 11)
                            {
                                XmChannel[] loopChannels = restoreState ? this.channels : this.scanLoopChannels;
                                int target = ProcessPatternLoop(ref loopChannels[this.module.ModuleType == Mo3ModuleType.It ? channelIndex : 0], cell.Parameter & 15, row, loopChannels);
                                if (target >= 0)
                                {
                                    loopRow = target;
                                    ClearLoopVisits(this.scanVisitedRows, order, target, row);
                                }
                            }

                            break;
                        case XmEffect.Extended:
                            if ((cell.Parameter >> 4) == 14)
                            {
                                delay = cell.Parameter & 15;
                            }
                            else if ((cell.Parameter >> 4) == 6)
                            {
                                ref XmChannel loopChannel = ref (restoreState ? ref this.channels[channelIndex] : ref this.scanLoopChannels[channelIndex]);
                                int target = ProcessPatternLoop(ref loopChannel, cell.Parameter & 15, row, restoreState ? this.channels : this.scanLoopChannels);
                                if ((cell.Parameter & 15) == 0)
                                {
                                    scanNextPatternStartRow = row;
                                }

                                if (target >= 0)
                                {
                                    loopRow = scanNextPatternStartRow = target;
                                    if (breakRow >= 0)
                                    {
                                        breakRow = target;
                                    }

                                    ClearLoopVisits(this.scanVisitedRows, order, target, row);
                                }
                            }

                            break;
                    }
                }

                if (restoreState)
                {
                    for (int channelIndex = 0; channelIndex < this.channels.Length; channelIndex++)
                    {
                        Mo3Cell cell = pattern.GetCell(row, channelIndex);
                        if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It)
                        {
                            if (this.module.ModuleType == Mo3ModuleType.S3m)
                            {
                                cell = RecallS3mEffect(ref this.channels[channelIndex], cell);
                            }
                            else if (cell.Effect is not (XmEffect.Arpeggio or XmEffect.Tremor or XmEffect.Retrigger))
                            {
                                cell = RecallItEffect(ref this.channels[channelIndex], cell, true);
                            }
                        }

                        int previousOffset = this.channels[channelIndex].SampleOffset;
                        ScanChannelCell(ref this.channels[channelIndex], cell);
                        if (cell.Effect == XmEffect.SampleOffset && ExtendedParameter(pattern, row, channelIndex, cell, out int offsetRows) >= 0 && offsetRows != 0)
                        {
                            this.channels[channelIndex].SampleOffset = previousOffset;
                        }

                        if (cell.Instrument != 0)
                        {
                            this.channels[channelIndex].MicroTuning = 0;
                        }

                        if (cell.Effect is XmEffect.Finetune or XmEffect.SmoothFinetune)
                        {
                            this.channels[channelIndex].MicroTuning = ExtendedParameter(pattern, row, channelIndex, cell, out _) - 32768;
                        }

                        ScanAdditionalCell(ref this.channels[channelIndex], cell, (scanSpeed + tickDelay) * (delay + 1) - 1);
                        if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It)
                        {
                            ScanS3mCell(ref this.channels[channelIndex], cell, (scanSpeed + tickDelay) * (delay + 1) - 1);
                            this.channels[channelIndex].TempoMemory = this.scanLoopChannels[channelIndex].TempoMemory;
                        }
                    }
                }

                // OpenMPT's classic-tempo scanner uses integral samples per tick too.
                if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It)
                {
                    // GetLength applies the row's complete tempo slide before timing the row.
                    for (int channel = 0; channel < this.channels.Length; channel++)
                    {
                        if (pattern.GetCell(row, channel).Effect == XmEffect.Tempo)
                        {
                            int slide = ExtendedParameter(pattern, row, channel, pattern.GetCell(row, channel), out _);
                            if (slide == 0)
                            {
                                slide = this.scanLoopChannels[channel].TempoMemory;
                            }

                            if (slide < 32)
                            {
                                scanTempo = Math.Clamp(scanTempo + (slide < 16 ? -slide : slide & 15) * ((scanSpeed + tickDelay) * (delay + 1) - 1), 32, 255);
                            }
                        }
                    }
                }

                elapsed += Math.Max(1, (long)scanSampleRate * 5 / (2 * scanTempo)) * (scanSpeed + tickDelay) * (delay + 1) / (double)scanSampleRate;
                if (jumpOrder >= 0 || breakRow >= 0)
                {
                    order = jumpOrder >= 0 ? jumpOrder : order + 1;
                    row = breakRow >= 0 ? breakRow : 0;
                }
                else if (loopRow >= 0)
                {
                    row = loopRow;
                }
                else
                {
                    row++;
                    if (row >= pattern.RowCount)
                    {
                        order++;
                        row = scanNextPatternStartRow;
                        scanNextPatternStartRow = 0;
                    }
                }

                NormalizeOrder(ref order, ref row);
                if (row >= this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, order)].RowCount)
                {
                    row = 0;
                }
            }
        }

        private void ScanChannelCell(ref XmChannel channel, Mo3Cell cell)
        {
            if (cell.Instrument != 0)
            {
                channel.PendingInstrument = cell.Instrument;
                channel.ExplicitSeekVolume = -1;
            }

            if (cell.Note is >= 1 and <= 96 || cell.Instrument != 0)
            {
                if (this.module.ModuleType != Mo3ModuleType.Xm && channel.PendingInstrument > 0 && channel.PendingInstrument <= this.module.Samples.Count)
                {
                    int pan = this.module.Samples[channel.PendingInstrument - 1].Panning;
                    if (pan >= 0)
                    {
                        channel.Panning = pan;
                    }
                }
                else if (this.module.ModuleType == Mo3ModuleType.Xm && channel.PendingInstrument > 0 && channel.PendingInstrument <= this.module.Instruments.Count)
                {
                    Mo3Instrument instrument = this.module.Instruments[channel.PendingInstrument - 1];
                    if (instrument.Panning >= 0)
                    {
                        channel.Panning = instrument.Panning;
                    }

                    Mo3Sample? sample = ResolveSample(channel.PendingInstrument, cell.Note, out _);
                    if (sample != null && sample.Panning >= 0)
                    {
                        channel.Panning = sample.Panning;
                    }
                }
            }

            XmEffect effect = cell.Effect;
            if (cell.VolumeEffect == XmVolumeEffect.Volume)
            {
                channel.ExplicitSeekVolume = cell.Volume;
            }
            else if (cell.VolumeEffect == XmVolumeEffect.TonePortamento && cell.Volume != 0)
            {
                ReadOnlySpan<byte> portaSpeeds = [0, 1, 4, 8, 16, 32, 64, 96, 128, 255];
                channel.TonePortamento = this.module.ModuleType == Mo3ModuleType.It ? PortableLibraryCompat.ReadAt(portaSpeeds, Math.Min(9, (int)cell.Volume)) : cell.Volume * 16;
                if (effect == XmEffect.TonePortamento && this.module.ModuleType == Mo3ModuleType.Xm)
                {
                    channel.TonePortamento *= 2;
                    effect = XmEffect.None;
                }
            }

            switch (effect)
            {
                case XmEffect.PortaUp:
                    if (cell.Parameter != 0)
                    {
                        channel.PortaUp = cell.Parameter;
                    }

                    break;
                case XmEffect.PortaDown:
                    if (cell.Parameter != 0)
                    {
                        channel.PortaDown = cell.Parameter;
                    }

                    break;
                case XmEffect.TonePortamento:
                    if (cell.Parameter != 0)
                    {
                        channel.TonePortamento = cell.Parameter;
                    }

                    break;
                case XmEffect.SampleOffset:
                    if (cell.Parameter != 0)
                    {
                        channel.SampleOffset = cell.Parameter * 256;
                    }

                    break;
                case XmEffect.VolumeSlide:
                    if (cell.Parameter != 0)
                    {
                        channel.VolumeSlide = cell.Parameter;
                    }

                    break;
                case XmEffect.SetVolume:
                    channel.ExplicitSeekVolume = cell.Parameter;
                    break;
                case XmEffect.Panning:
                    channel.Panning = cell.Parameter;
                    break;
            }
        }
    }
}
