#nullable enable
using System;

// Effect and envelope algorithms adapted from OpenMPT 0.8.7, Snd_fx.cpp and Sndmix.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt in the repository.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private void ProcessChannelTick(ref XmChannel channel, int channelIndex)
        {
            if (this.module.ModuleType == Mo3ModuleType.Mtm && channel.Cell.Effect == XmEffect.Arpeggio)
            {
                channel.Cell = channel.Cell with
                {
                    Parameter = (byte)Remember(ref channel.Arpeggio, channel.Cell.Parameter)
                };
            }

            channel.TriggeredNote = false;
            Mo3Cell cell = channel.Cell;
            if (this.module.ModuleType == Mo3ModuleType.S3m && cell.Effect == XmEffect.S3mExtended && cell.Parameter == 0xD0)
            {
                return;
            }

            bool firstTick = CurrentTick == 0;
            if (!firstTick)
            {
                InvertLoop(ref channel);
            }
            else if (cell.Instrument != 0)
            {
                channel.InvertLoopOffset = 0;
            }

            bool noteTick = CurrentTick == channel.DelayTick || this.module.ModuleType != Mo3ModuleType.Xm && channel.DelayTick > 0 && CurrentTick % (this.speed + this.frameDelay) == channel.DelayTick;
            bool portamento = cell.Effect is XmEffect.TonePortamento or XmEffect.TonePortamentoVolumeSlide || cell.VolumeEffect == XmVolumeEffect.TonePortamento;
            if (firstTick)
            {
                channel.VibratoActive = false;
            }

            if (cell.Effect == XmEffect.DelayCut && CurrentTick == (cell.Parameter >> 4) + (cell.Parameter & 15))
            {
                channel.Active = false;
                channel.Period = 0;
                channel.Fading = channel.FastRamp = true;
                channel.FadeOut = 0;
                this.opl?.Cut(channelIndex);
            }

            if (noteTick)
            {
                Mo3Sample? previousSample = channel.Sample;
                Mo3Instrument? previousInstrument = channel.InstrumentData;
                TriggerCell(ref channel, portamento, channelIndex);
                if (cell.Instrument != 0 && (!portamento || previousInstrument != channel.InstrumentData || previousSample != channel.Sample))
                {
                    channel.MicroTuning = 0;
                }

                channel.TriggeredNote = cell.Note is >= 1 and <= 120 && (!portamento || previousSample != channel.Sample);
                if (!this.channelMuted[channelIndex] && !portamento && cell.Note is >= 1 and <= 120 && channel.Sample?.IsOpl == true)
                {
                    channel.OplNewNote = true;
                    PrimeOplNote(ref channel, channelIndex);
                }

                if (channel.Sample?.IsOpl == true && this.opl != null && !this.channelMuted[channelIndex])
                {
                    if (!this.opl.HasVoice(channelIndex) || cell.Instrument != 0)
                    {
                        this.opl.Patch(channelIndex, channel.Sample.OplPatch.Span);
                    }

                    if (cell.Note >= 253)
                    {
                        this.opl.NoteOff(channelIndex);
                    }
                }

                if (cell.VolumeEffect == XmVolumeEffect.Volume)
                {
                    channel.Volume = Math.Min(64, (int)cell.Volume) * 4;
                    channel.FastRamp = true;
                }
                else if (cell.VolumeEffect == XmVolumeEffect.Panning && !(cell.Note == 255 && channel.DelayTick > 0))
                {
                    channel.PanSwing = channel.PanbrelloOffset = 0;
                    channel.Panning = Math.Min(64, (int)cell.Volume) * 4;
                    channel.FastRamp = true;
                }
            }

            ProcessMicroTuning(ref channel, channelIndex, firstTick);
            bool doVolumePortamento = cell.VolumeEffect == XmVolumeEffect.TonePortamento;
            if (channel.DelayTick > 0)
            {
                // FT2 executes gxx on intervening ticks but not tick 0 or the delayed note tick.
                doVolumePortamento &= !firstTick && !noteTick;
            }

            if (doVolumePortamento)
            {
                ReadOnlySpan<byte> portaSpeeds = [0, 1, 4, 8, 16, 32, 64, 96, 128, 255];
                int parameter = this.module.ModuleType == Mo3ModuleType.It ? PortableLibraryCompat.ReadAt(portaSpeeds, Math.Min(9, (int)cell.Volume)) : channel.DelayTick > 0 ? 0 : cell.Volume * 16;
                if (cell.Effect == XmEffect.TonePortamento && this.module.ModuleType != Mo3ModuleType.It)
                {
                    parameter *= 2;
                }

                TonePortamento(ref channel, this.module.ModuleType == Mo3ModuleType.It ? 0 : parameter, !firstTick);
            }

            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                ProcessItVolumeColumn(ref channel, firstTick);
            }

            if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It && ProcessTrackerEffect(ref channel, channelIndex, firstTick))
            {
                return;
            }

            if (this.module.ModuleType == Mo3ModuleType.Mtm && cell.Effect is XmEffect.PortaUp or XmEffect.PortaDown)
            {
                int slide = Remember(ref channel.PortaUp, cell.Parameter);
                channel.PortaDown = slide;
                channel.Cell = cell with
                {
                    Parameter = (byte)slide
                };
                ProcessTrackerEffect(ref channel, channelIndex, firstTick);
                return;
            }

            ProcessAdditionalEffects(ref channel, channelIndex, firstTick);
            switch (cell.Effect)
            {
                case XmEffect.PortaUp:
                    if (cell.Parameter != 0 || this.module.ModuleType == Mo3ModuleType.Mod)
                    {
                        channel.PortaUp = cell.Parameter;
                    }

                    if (!firstTick && channel.Period != 0)
                    {
                        channel.Period = Math.Max(1, channel.Period - channel.PortaUp * 4);
                    }

                    break;
                case XmEffect.PortaDown:
                    if (cell.Parameter != 0 || this.module.ModuleType == Mo3ModuleType.Mod)
                    {
                        channel.PortaDown = cell.Parameter;
                    }

                    if (!firstTick && channel.Period != 0)
                    {
                        channel.Period += channel.PortaDown * 4;
                    }

                    break;
                case XmEffect.TonePortamento:
                    if (cell.VolumeEffect != XmVolumeEffect.TonePortamento || this.module.ModuleType == Mo3ModuleType.It)
                    {
                        TonePortamento(ref channel, cell.Parameter, !firstTick);
                    }

                    break;
                case XmEffect.Panning:
                    if (firstTick)
                    {
                        channel.Surround = this.module.ModuleType is Mo3ModuleType.Mtm or Mo3ModuleType.S3m && cell.Parameter == 0xA4;
                        channel.PanSwing = channel.PanbrelloOffset = 0;
                        channel.Panning = channel.Surround ? 128 : this.module.ModuleType is Mo3ModuleType.Mtm or Mo3ModuleType.S3m ? Math.Min(256, cell.Parameter * 2) : cell.Parameter;
                        channel.FastRamp = true;
                    }

                    break;
                case XmEffect.SampleOffset:
                    if (firstTick)
                    {
                        int offset = ExtendedParameter(channelIndex, cell, out int extendedRows);
                        if (extendedRows == 0)
                        {
                            if (cell.Parameter != 0 && (this.module.ModuleType != Mo3ModuleType.Xm || cell.Note is >= 1 and <= 120))
                            {
                                channel.SampleOffset = cell.Parameter * 256;
                            }

                            offset = channel.SampleOffset + channel.HighOffset;
                        }

                        if (!portamento && (cell.Note is >= 1 and <= 120 || this.module.ModuleType == Mo3ModuleType.Mtm || this.module.ModuleType == Mo3ModuleType.It && cell.Instrument != 0))
                        {
                            ApplySampleOffset(ref channel, offset);
                        }
                    }

                    break;
                case XmEffect.VolumeSlide:
                case XmEffect.TonePortamentoVolumeSlide:
                case XmEffect.VibratoVolumeSlide:
                    if (cell.Parameter != 0 || this.module.ModuleType == Mo3ModuleType.Mod)
                    {
                        channel.VolumeSlide = cell.Parameter;
                    }

                    if (!firstTick)
                    {
                        int up = channel.VolumeSlide >> 4;
                        int delta = up != 0 ? up : -(channel.VolumeSlide & 15);
                        channel.Volume = Math.Clamp(channel.Volume + delta * 4, 0, 256);
                        channel.FastRamp |= this.module.ModuleType == Mo3ModuleType.Mod;
                    }

                    break;
                case XmEffect.OrderJump:
                    if (firstTick)
                    {
                        this.pendingOrder = ExtendedParameter(channelIndex, cell, out _);
                        // FT2 Bxx clears a preceding Dxx; Dxx in a later channel wins again.
                        this.pendingRow = 0;
                    }

                    break;
                case XmEffect.PatternBreak:
                    if (firstTick)
                    {
                        this.pendingRow = ExtendedParameter(channelIndex, cell, out _);
                    }

                    break;
                case XmEffect.SetVolume:
                    if (firstTick)
                    {
                        channel.Volume = Math.Min((int)cell.Parameter, 64) * 4;
                        channel.FastRamp = true;
                    }

                    break;
                case XmEffect.SpeedTempo:
                    if (firstTick && cell.Parameter != 0)
                    {
                        if (cell.Parameter < 32 || (this.module.Flags & 0x80000) != 0)
                        {
                            this.speed = cell.Parameter;
                        }
                        else
                        {
                            this.tempo = Math.Min(255, ExtendedParameter(channelIndex, cell, out _));
                        }
                    }

                    break;
            }
        }

        private void ApplySampleOffset(ref XmChannel channel, int offset)
        {
            Mo3Sample? sample = channel.Sample;
            if (sample == null || sample.IsOpl)
            {
                return;
            }

            int length = sample.LoopMode == Mo3LoopMode.None ? sample.Length : sample.LoopEnd;
            if (offset >= length)
            {
                if (sample.LoopMode != Mo3LoopMode.None && this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.Mtm)
                {
                    offset = (offset - sample.LoopStart) % (sample.LoopEnd - sample.LoopStart) + sample.LoopStart;
                }
                else if (this.module.ModuleType == Mo3ModuleType.It)
                {
                    offset = this.module.ModPlugMode ? (this.module.Flags & 0x800) == 0 && length > 4 ? length - 2 : sample.LoopStart : (this.module.Flags & 0x800) == 0 ? length : 0;
                }
                else if (this.module.ModuleType == Mo3ModuleType.Mod && sample.LoopMode != Mo3LoopMode.None)
                {
                    offset = sample.LoopStart;
                }
                else if (this.module.ModuleType == Mo3ModuleType.S3m && this.module.ModPlugMode)
                {
                    offset = sample.LoopStart;
                }
                else if (this.module.ModuleType != Mo3ModuleType.Mod && !this.module.ModPlugMode)
                {
                    channel.Period = 0;
                    channel.Active = false;
                }
            }

            channel.Position = (long)offset << 32;
        }

        private void TriggerCell(ref XmChannel channel, bool portamento, int channelIndex)
        {
            if (this.module.ModuleType == Mo3ModuleType.It && this.module.InstrumentMode)
            {
                TriggerItInstrument(ref channel, portamento, channelIndex);
                return;
            }

            if (this.module.ModuleType != Mo3ModuleType.Xm)
            {
                TriggerLegacyCell(ref channel, portamento, channelIndex);
                return;
            }

            Mo3Cell cell = channel.Cell;
            int note = cell.Note;
            int instrument = cell.Instrument < 256 ? cell.Instrument : 0;
            if (note == 254)
            {
                KeyOff(ref channel);
                channel.Volume = channel.FadeOut = 0;
                channel.Fading = channel.FastRamp = true;
                return;
            }

            if (instrument != 0)
            {
                channel.PendingInstrument = instrument;
                channel.TremorCount = 0x20;
            }

            if (note == 255 && (channel.InstrumentData == null || !channel.InstrumentData.VolumeEnvelope.Enabled) && instrument == 0 && cell.VolumeEffect != XmVolumeEffect.Volume && cell.Effect != XmEffect.SetVolume)
            {
                channel.Volume = 0;
                channel.FastRamp = true;
                if (CurrentTick == 0)
                {
                    channel.Fading = true;
                }

                return;
            }

            bool delayed = channel.DelayTick > 0;
            bool retriggerEnvelopes = note == 0 && instrument != 0;
            bool reloadDefaults = instrument != 0;
            if (delayed)
            {
                portamento = false;
                retriggerEnvelopes = true;
                if (note == 0)
                {
                    note = channel.Note - channel.RelativeNote;
                }
                else if (note == 255)
                {
                    note = 0;
                    reloadDefaults = true;
                }
                else if (instrument != 0)
                {
                    reloadDefaults = true;
                }
            }

            if (reloadDefaults && channel.Sample != null)
            {
                channel.Volume = channel.Sample.Volume * 4;
                channel.Panning = channel.Sample.Panning < 0 ? 128 : channel.Sample.Panning;
                channel.FastRamp = true;
            }

            if (retriggerEnvelopes)
            {
                ResetEnvelopes(ref channel);
            }

            if (note == 255)
            {
                KeyOff(ref channel);
                return;
            }

            if (note <= 0 || note > 108)
            {
                return;
            }

            // FT2 rejects transposed notes outside its internal 119-note range.
            int transpose = channel.RelativeNote;
            if (instrument != 0 && !portamento)
            {
                Mo3Sample? target = ResolveSample(instrument, note, out _);
                if (target != null)
                {
                    transpose = target.RelativeNote;
                }
            }

            if (note + transpose < 0 || note + transpose > 119)
            {
                return;
            }

            if (!portamento)
            {
                StartTail(ref channel, channelIndex);
            }

            if (instrument != 0)
            {
                Mo3Sample? previousSample = channel.Sample;
                ChangeInstrument(ref channel, instrument, note, portamento, true, true);
                if (previousSample != null && previousSample != channel.Sample)
                {
                    this.dryOffsetLeft = unchecked(this.dryOffsetLeft + channel.LastLeft);
                    this.dryOffsetRight = unchecked(this.dryOffsetRight + channel.LastRight);
                    channel.LastLeft = channel.LastRight = 0;
                }

                channel.PendingInstrument = 0;
            }
            else if (channel.PendingInstrument != 0)
            {
                bool updateDefaults = channel.Sample == null && channel.InstrumentData == null;
                ChangeInstrument(ref channel, channel.PendingInstrument, note, portamento, updateDefaults, false);
                channel.PendingInstrument = 0;
            }

            Mo3Sample? sample = ResolveSample(channel.Instrument, note, out int sampleIndex);
            if (sample == null)
            {
                sample = channel.Sample;
                sampleIndex = channel.SampleIndex;
            }

            if (portamento)
            {
                if (!channel.Active || channel.Increment == 0 || channel.Sample == null || channel.Period == 0)
                {
                    channel.Period = 0;
                    return;
                }

                channel.PatternNote = note;
                channel.Note = Math.Clamp(note + channel.RelativeNote, 0, 119);
                channel.TargetPeriod = NotePeriod(channel.Note, channel.FineTune);
                if (instrument != 0)
                {
                    ResetEnvelopes(ref channel);
                }

                return;
            }

            if (sample == null)
            {
                return;
            }

            // A note without an instrument retriggers the sample, but keeps its volume/envelope position.
            channel.Sample = sample;
            channel.SampleIndex = sampleIndex;
            channel.RelativeNote = sample.RelativeNote;
            channel.FineTune = sample.FineTune;
            channel.PatternNote = note;
            channel.Note = Math.Clamp(note + channel.RelativeNote, 0, 119);
            channel.Period = NotePeriod(channel.Note, channel.FineTune);
            channel.FilterEnabled = false;
            if (channel.FilterCutoff < 127)
            {
                SetupFilter(ref channel, true);
            }

            channel.Position = 0;
            channel.Active = sample.Length > 0;
            channel.HasLooped = channel.Reverse = false;
            channel.KeyOff = false;
            if (instrument != 0)
            {
                channel.Fading = false;
                channel.FadeOut = 65536;
            }

            channel.LeftVolume = channel.RightVolume = 0;
            channel.FastRamp = true;
            if ((channel.VibratoType & 4) == 0)
            {
                channel.VibratoPosition = 0;
            }

            if ((channel.TremoloType & 4) == 0)
            {
                channel.TremoloPosition = 0;
            }
        }

        private Mo3Sample? ResolveSample(int instrument, int note, out int sampleIndex)
        {
            sampleIndex = -1;
            if (instrument <= 0 || instrument > this.module.Instruments.Count || note < 1 || note > 96)
            {
                return null;
            }

            Mo3Instrument data = this.module.Instruments[instrument - 1];
            int mapped = PortableLibraryCompat.ReadAt(data.SampleMap.Span, note - 1);
            if (mapped >= this.module.Samples.Count)
            {
                return null;
            }

            sampleIndex = mapped;
            return this.module.Samples[mapped];
        }

        private void ChangeInstrument(ref XmChannel channel, int instrument, int note, bool portamento, bool updateVolume, bool resetEnvelopes)
        {
            Mo3Instrument? data = instrument > 0 && instrument <= this.module.Instruments.Count ? this.module.Instruments[instrument - 1] : null;
            Mo3Sample? sample = ResolveSample(instrument, note, out int sampleIndex);
            if (portamento && (channel.InstrumentData != null || channel.Sample != null))
            {
                // FT2 ignores a new instrument during tone portamento, even across multisample mappings.
                data = channel.InstrumentData;
                sample = channel.Sample;
                sampleIndex = channel.SampleIndex;
                instrument = channel.Instrument;
            }

            channel.Instrument = instrument;
            channel.InstrumentData = data;
            if (updateVolume)
            {
                channel.Volume = (sample?.Volume ?? 0) * 4;
                if (data != null && data.Panning >= 0)
                {
                    channel.Panning = data.Panning;
                }

                if (sample != null && sample.Panning >= 0)
                {
                    channel.Panning = sample.Panning;
                }
            }

            if (resetEnvelopes)
            {
                ResetEnvelopes(ref channel);
            }

            channel.Sample = sample;
            channel.SampleIndex = sampleIndex;
            if (sample == null)
            {
                channel.Active = false;
                return;
            }

            if (!portamento)
            {
                channel.FineTune = sample.FineTune;
                channel.RelativeNote = sample.RelativeNote;
            }

            if (!portamento || channel.Cell.Instrument != 0)
            {
                channel.KeyOff = channel.Fading = false;
            }
        }

        private static void ResetEnvelopes(ref XmChannel channel)
        {
            channel.AutoVibratoDepth = channel.AutoVibratoPosition = 0;
            channel.VolumeEnvelopeTick = channel.PanningEnvelopeTick = 0;
            channel.LastVolumeEnvelopeTick = channel.LastPanningEnvelopeTick = -1;
            channel.ReleaseEnvelopeValue = -1;
            channel.PanningEnvelopePaused = false;
            channel.FadeOut = 65536;
            channel.KeyOff = channel.Fading = false;
            channel.FastRamp = true;
        }

        private void KeyOff(ref XmChannel channel)
        {
            channel.KeyOff = true;
            Mo3Envelope? releaseEnvelope = channel.InstrumentData?.VolumeEnvelope;
            if (releaseEnvelope != null && releaseEnvelope.ReleasePoint < releaseEnvelope.Points.Length && channel.ReleaseEnvelopeValue < 0)
            {
                channel.ReleaseEnvelopeValue = EnvelopeValue(releaseEnvelope, channel.VolumeEnvelopeTick, 256);
                channel.VolumeEnvelopeTick = PortableLibraryCompat.ReadAt(releaseEnvelope.Points.Span, releaseEnvelope.ReleasePoint).Tick;
            }

            if (this.module.ModuleType == Mo3ModuleType.It && (uint)channel.SampleIndex < this.module.Samples.Count)
            {
                channel.Sample = this.module.Samples[channel.SampleIndex];
                channel.HasLooped = false;
                if (channel.Sample.LoopMode != Mo3LoopMode.PingPong)
                {
                    channel.Reverse = false;
                }
            }

            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                if (channel.InstrumentData != null && ((channel.EnvelopeMask & 1) == 0 || channel.InstrumentData.VolumeEnvelope.Loop && channel.InstrumentData.FadeOut != 0))
                {
                    channel.Fading = true;
                }

                return;
            }

            if (channel.InstrumentData == null || !channel.InstrumentData.VolumeEnvelope.Enabled || channel.InstrumentData.FadeOut != 0)
            {
                channel.Fading = true;
            }
        }

        private void TonePortamento(ref XmChannel channel, int parameter, bool slide)
        {
            if (parameter != 0 && this.module.ModuleType != Mo3ModuleType.It)
            {
                channel.TonePortamento = parameter;
            }

            if (!slide || channel.Period == 0 || channel.TargetPeriod == 0)
            {
                return;
            }

            int delta = channel.TonePortamento * 4;
            if (this.module.ModuleType == Mo3ModuleType.It || this.module.ModuleType == Mo3ModuleType.S3m && this.module.LinearSlides)
            {
                if (this.module.ModuleType == Mo3ModuleType.It && delta == 0 && channel.Cell.Effect == XmEffect.TonePortamentoVolumeSlide)
                {
                    if (this.module.LinearSlides && channel.Period > 1)
                    {
                        channel.Period--;
                    }

                    channel.Period = Math.Max(channel.Period, channel.TargetPeriod);
                    if (channel.Period == channel.TargetPeriod)
                    {
                        channel.TargetPeriod = 0;
                    }

                    return;
                }

                bool increase = channel.Period < channel.TargetPeriod;
                int amount = increase == (this.module.ModuleType == Mo3ModuleType.It) ? delta : -delta;
                int changed = SlideFrequency(channel.Period, amount);
                channel.Period = increase ? Math.Min(channel.TargetPeriod, changed) : Math.Max(channel.TargetPeriod, changed);
                if (this.module.ModuleType == Mo3ModuleType.It && channel.Period == channel.TargetPeriod)
                {
                    channel.TargetPeriod = 0;
                }

                return;
            }

            if (channel.Period < channel.TargetPeriod)
            {
                channel.Period = Math.Min(channel.TargetPeriod, channel.Period + delta);
            }
            else if (channel.Period > channel.TargetPeriod)
            {
                channel.Period = Math.Max(channel.TargetPeriod, channel.Period - delta);
            }
        }

        private int GetEffectivePeriod(ref XmChannel channel)
        {
            int period = channel.Period;
            if (channel.Cell.Effect == XmEffect.Arpeggio && channel.Cell.Parameter != 0 && CurrentTick != 0 && period != 0)
            {
                int phase = this.speed - CurrentTick % this.speed;
                phase = phase > 16 ? 2 : phase == 16 ? 0 : phase % 3;
                if (phase != 0)
                {
                    int semitone = phase == 1 ? channel.Cell.Parameter >> 4 : channel.Cell.Parameter & 15;
                    int note = XmPitch.NoteFromPeriod(period, channel.FineTune, this.module.LinearSlides) + semitone;
                    period = XmPitch.Period(note, channel.FineTune, this.module.LinearSlides);
                    if (note >= 97)
                    {
                        period = Math.Max(period, XmPitch.Period(97, 0, this.module.LinearSlides));
                    }
                }
            }

            if (this.module.ModuleType != Mo3ModuleType.Xm && channel.Cell.Effect == XmEffect.Arpeggio && channel.Cell.Parameter != 0)
            {
                int note = channel.Note;
                if (this.module.ModuleType == Mo3ModuleType.Mod)
                {
                    note = 1;
                    while (note < 108 && NotePeriod(note, channel.FineTune) > channel.Period)
                    {
                        note++;
                    }
                }

                int phase = CurrentTick % 3;
                period = NotePeriod(note + (phase == 1 ? channel.Cell.Parameter >> 4 : phase == 2 ? channel.Cell.Parameter & 15 : 0), channel.FineTune, channel.C5Speed);
            }

            if (this.module.ModuleType == Mo3ModuleType.It && channel.Cell.Effect == XmEffect.Arpeggio)
            {
                int phase = CurrentTick % (this.speed + this.frameDelay) % 3;
                int offset = phase == 1 ? channel.Cell.Parameter >> 4 : phase == 2 ? channel.Cell.Parameter & 15 : 0;
                period = (int)Math.Min(int.MaxValue, ((long)channel.Period * linearSlideUpTable[offset * 16] + 32768) / 65536);
            }

            return ModulatePeriod(ref channel, period);
        }

        private static int EnvelopeValue(Mo3Envelope envelope, int position, int range)
        {
            ReadOnlySpan<Mo3EnvelopePoint> points = envelope.Points.Span;
            int pointIndex = points.Length - 1;
            for (int index = 0; index < points.Length - 1; index++)
            {
                if (position <= PortableLibraryCompat.ReadAt(points, index).Tick)
                {
                    pointIndex = index;
                    break;
                }
            }

            Mo3EnvelopePoint point = PortableLibraryCompat.ReadAt(points, pointIndex);
            int value;
            if (position >= point.Tick)
            {
                value = point.Value * 1024;
            }
            else
            {
                int previousTick = pointIndex == 0 ? 0 : PortableLibraryCompat.ReadAt(points, pointIndex - 1).Tick;
                value = pointIndex == 0 ? 0 : PortableLibraryCompat.ReadAt(points, pointIndex - 1).Value * 1024;
                if (point.Tick > previousTick && position > previousTick)
                {
                    value += (int)((long)(position - previousTick) * (point.Value * 1024 - value) / (point.Tick - previousTick));
                }
            }

            return (Math.Clamp(value, 0, 65536) * range + 32768) / 65536;
        }

        private void AdvanceEnvelope(Mo3Envelope envelope, ref int position, bool keyOff, ref bool panningPaused, bool isPanning)
        {
            if ((!envelope.Enabled && this.module.ModuleType != Mo3ModuleType.It) || envelope.Points.IsEmpty || (isPanning && panningPaused))
            {
                return;
            }

            ReadOnlySpan<Mo3EnvelopePoint> points = envelope.Points.Span;
            position++;
            if (this.module.ModuleType == Mo3ModuleType.It)
            {
                if (envelope.Sustain && !keyOff)
                {
                    if (position > PortableLibraryCompat.ReadAt(points, envelope.SustainEndPoint).Tick)
                    {
                        position = PortableLibraryCompat.ReadAt(points, envelope.SustainPoint).Tick;
                    }
                }
                else if (envelope.Loop)
                {
                    if (position > PortableLibraryCompat.ReadAt(points, envelope.LoopEndPoint).Tick)
                    {
                        position = PortableLibraryCompat.ReadAt(points, envelope.LoopStartPoint).Tick;
                    }
                }
                else
                {
                    position = Math.Min(position, PortableLibraryCompat.ReadAt(points, ^1).Tick);
                }

                return;
            }

            if (envelope.Loop)
            {
                bool escape = envelope.Sustain && envelope.LoopEndPoint == envelope.SustainPoint && keyOff;
                if (position == PortableLibraryCompat.ReadAt(points, envelope.LoopEndPoint).Tick && !escape)
                {
                    position = PortableLibraryCompat.ReadAt(points, envelope.LoopStartPoint).Tick;
                }
            }

            if (envelope.Sustain && !keyOff)
            {
                if (position == PortableLibraryCompat.ReadAt(points, envelope.SustainPoint).Tick + 1)
                {
                    position = PortableLibraryCompat.ReadAt(points, envelope.SustainPoint).Tick;
                    if (isPanning)
                    {
                        panningPaused = true;
                    }
                }
            }
            else
            {
                position = Math.Min(position, PortableLibraryCompat.ReadAt(points, ^1).Tick);
            }
        }
    }
}
