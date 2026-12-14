#nullable enable
using System;

// IT effect memory adapted from OpenMPT 0.8.7 soundlib/Snd_fx.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private void ProcessItVolumeColumn(ref XmChannel channel, bool firstTick)
        {
            XmVolumeEffect effect = channel.Cell.VolumeEffect;
            int value = channel.Cell.Volume;
            if (effect is XmVolumeEffect.VolumeSlideUp or XmVolumeEffect.VolumeSlideDown or XmVolumeEffect.FineVolumeUp or XmVolumeEffect.FineVolumeDown or XmVolumeEffect.PortaUp or XmVolumeEffect.PortaDown)
            {
                if (effect is XmVolumeEffect.PortaUp or XmVolumeEffect.PortaDown)
                {
                    value = channel.PortaUp;
                    if (!firstTick)
                    {
                        channel.Period = SlideFrequency(channel.Period, (effect == XmVolumeEffect.PortaUp ? 1 : -1) * value * 4);
                    }
                }
                else
                {
                    value = Remember(ref channel.VolumeColumnMemory, value);
                    if (firstTick == (effect is XmVolumeEffect.FineVolumeUp or XmVolumeEffect.FineVolumeDown))
                    {
                        int delta = effect is XmVolumeEffect.VolumeSlideUp or XmVolumeEffect.FineVolumeUp ? value : -value;
                        channel.Volume = Math.Clamp(channel.Volume + delta * 4, 0, 256);
                    }
                }
            }
            else if (effect == XmVolumeEffect.SampleOffset && firstTick && channel.Cell.Note is >= 1 and <= 120)
            {
                if (value != 0)
                {
                    channel.SampleOffset = value << 11;
                }

                ApplySampleOffset(ref channel, channel.SampleOffset);
            }
            else if (effect == XmVolumeEffect.VibratoDepth)
            {
                SetVibrato(ref channel, value);
            }
        }

        private void TriggerItInstrument(ref XmChannel channel, bool portamento, int index)
        {
            Mo3Cell cell = channel.Cell;
            int instrument = cell.Instrument != 0 ? cell.Instrument : channel.Instrument;
            if (instrument < 1 || instrument > this.module.Instruments.Count)
            {
                return;
            }

            Mo3Instrument data = this.module.Instruments[instrument - 1];
            int note = cell.Note;
            bool sameInstrument = channel.InstrumentData == data;
            if (note == 0 && cell.Instrument != 0 && (!sameInstrument || !channel.Active))
            {
                note = channel.PatternNote;
            }

            if (note >= 253)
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

            int patternNote = note != 0 ? note : channel.PatternNote;
            if (patternNote < 1 || patternNote > data.SampleMap.Length)
            {
                return;
            }

            int sampleIndex = PortableLibraryCompat.ReadAt(data.SampleMap.Span, patternNote - 1);
            if ((uint)sampleIndex >= this.module.Samples.Count)
            {
                return;
            }

            Mo3Sample sample = this.module.Samples[sampleIndex];
            Mo3Sample panSample = sample;
            bool sliding = portamento && channel.Active && channel.Period != 0;
            if (sliding && (this.module.Flags & 0x400) == 0 && channel.Sample != null)
            {
                sampleIndex = channel.SampleIndex;
                sample = this.module.Samples[sampleIndex];
            }

            int mappedNote = PortableLibraryCompat.ReadAt(data.NoteMap.Span, patternNote - 1);
            if (cell.Instrument != 0)
            {
                channel.Volume = sample.Volume * 4;
                channel.FastRamp = true;
            }

            if (note == 0)
            {
                return;
            }

            if (!portamento || !channel.Active)
            {
                ApplyItDuplicates(ref channel, data, patternNote, sampleIndex);
                for (int tail = 0; tail < this.tails.Length; tail++)
                {
                    if (this.tailOwners[tail] == index)
                    {
                        ApplyItDuplicates(ref this.tails[tail], data, patternNote, sampleIndex);
                    }
                }

                StartTail(ref channel, index);
            }

            if (sliding)
            {
                channel.FastRamp = cell.Instrument != 0 && ((this.module.Flags & 0x400) == 0 || cell.Note == 0);
                if (channel.SampleIndex != sampleIndex)
                {
                    this.dryOffsetLeft = unchecked(this.dryOffsetLeft + channel.LastLeft);
                    this.dryOffsetRight = unchecked(this.dryOffsetRight + channel.LastRight);
                    channel.LastLeft = channel.LastRight = 0;
                    channel.Position = 0;
                    channel.HasLooped = channel.Reverse = false;
                    channel.Sample = this.sustainSamples[sampleIndex];
                    channel.SampleIndex = sampleIndex;
                    channel.AutoVibratoDepth = channel.AutoVibratoPosition = 0;
                }

                channel.Instrument = instrument;
                channel.InstrumentData = data;
                channel.C5Speed = sample.C5Speed;
                channel.Note = channel.PatternNote = patternNote;
                channel.TargetPeriod = NotePeriod(mappedNote, 0, sample.C5Speed);
                channel.PanbrelloOffset = 0;
                if (!sameInstrument)
                {
                    channel.NewNoteAction = data.NewNoteAction;
                    channel.KeyOff = channel.Fading = false;
                }

                if (cell.Instrument != 0 && (this.module.Flags & 0x400) == 0)
                {
                    if (!sameInstrument || !data.VolumeEnvelope.Carry)
                    {
                        channel.VolumeEnvelopeTick = 0;
                        channel.LastVolumeEnvelopeTick = -1;
                        channel.ReleaseEnvelopeValue = -1;
                    }

                    if (!sameInstrument || !data.PanningEnvelope.Carry)
                    {
                        channel.PanningEnvelopeTick = 0;
                        channel.LastPanningEnvelopeTick = -1;
                    }

                    if (!sameInstrument || !data.PitchEnvelope.Carry)
                    {
                        channel.PitchEnvelopeTick = 0;
                        channel.LastPitchEnvelopeTick = -1;
                    }
                }

                if (data.Panning >= 0)
                {
                    channel.Panning = data.Panning;
                }

                if (panSample.Panning >= 0)
                {
                    channel.Panning = panSample.Panning;
                }

                return;
            }

            if (cell.Instrument != 0)
            {
                channel.Volume = sample.Volume * 4;
            }

            channel.Instrument = instrument;
            channel.InstrumentData = data;
            channel.NewNoteAction = data.NewNoteAction;
            channel.EnvelopeMask = (data.VolumeEnvelope.Enabled ? 1 : 0) | (data.PanningEnvelope.Enabled ? 2 : 0) | (data.PitchEnvelope.Enabled ? 4 : 0);
            channel.SampleIndex = sampleIndex;
            channel.Sample = this.sustainSamples[sampleIndex];
            channel.C5Speed = sample.C5Speed;
            channel.Note = patternNote;
            channel.PatternNote = patternNote;
            channel.Period = NotePeriod(mappedNote, 0, sample.C5Speed);
            channel.Position = 0;
            channel.Active = sample.Length > 0;
            channel.HasLooped = channel.Reverse = channel.KeyOff = channel.Fading = false;
            channel.FadeOut = 65536;
            channel.LeftVolume = channel.RightVolume = 0;
            channel.FastRamp = true;
            channel.PanbrelloOffset = 0;
            channel.AutoVibratoDepth = channel.AutoVibratoPosition = 0;
            channel.VibratoPosition = 0;
            if (!sameInstrument || !data.VolumeEnvelope.Carry)
            {
                channel.VolumeEnvelopeTick = 0;
                channel.LastVolumeEnvelopeTick = -1;
                channel.ReleaseEnvelopeValue = -1;
            }

            if (!sameInstrument || !data.PanningEnvelope.Carry)
            {
                channel.PanningEnvelopeTick = 0;
                channel.LastPanningEnvelopeTick = -1;
            }

            if (!sameInstrument || !data.PitchEnvelope.Carry)
            {
                channel.PitchEnvelopeTick = 0;
                channel.LastPitchEnvelopeTick = -1;
            }

            if (data.Panning >= 0)
            {
                channel.Panning = data.Panning;
            }

            if (sample.Panning >= 0)
            {
                channel.Panning = sample.Panning;
            }

            int instrumentVolume = data.GlobalVolume * sample.GlobalVolume / 64;
            channel.VolumeSwing = data.VolumeSwing == 0 ? 0 : ((this.random.Next(256) - 128) * data.VolumeSwing / 64 + 1) * instrumentVolume / 199;
            channel.PanSwing = data.PanSwing == 0 ? 0 : (this.random.Next(256) - 128) * data.PanSwing * 4 / 128;
            channel.FilterEnabled = false;
            if (channel.RestoreCutoff > 0)
            {
                channel.FilterCutoff = channel.RestoreCutoff - 1;
                channel.RestoreCutoff = 0;
            }

            if (channel.RestoreResonance > 0)
            {
                channel.FilterResonance = channel.RestoreResonance - 1;
                channel.RestoreResonance = 0;
            }

            if (data.FilterMode != 255)
            {
                channel.FilterHighPass = data.FilterMode == 1;
            }

            if (data.FilterCutoff >= 0)
            {
                channel.FilterCutoff = data.FilterCutoff;
            }

            if (data.FilterResonance >= 0)
            {
                channel.FilterResonance = data.FilterResonance;
            }

            channel.CutoffSwing = channel.ResonanceSwing = 0;
            if (data.CutoffSwing != 0)
            {
                int delta = data.CutoffSwing * (this.random.Next(256) - 127) / 128;
                channel.CutoffSwing = (delta * channel.FilterCutoff + 1) / 128;
                channel.RestoreCutoff = channel.FilterCutoff + 1;
            }

            if (data.ResonanceSwing != 0)
            {
                int delta = data.ResonanceSwing * (this.random.Next(256) - 127) / 128;
                channel.ResonanceSwing = (delta * channel.FilterResonance + 1) / 128;
                channel.RestoreResonance = channel.FilterResonance + 1;
            }

            if (channel.FilterCutoff < 127 || channel.FilterResonance != 0)
            {
                SetupFilter(ref channel, true);
            }
        }

        private void ApplyItDuplicates(ref XmChannel voice, Mo3Instrument instrument, int note, int sample)
        {
            Mo3Instrument? previous = voice.InstrumentData;
            if (previous == null || previous != instrument || !voice.Active)
            {
                return;
            }

            bool match = previous.DuplicateCheck switch
            {
                1 => voice.PatternNote == note,
                2 => voice.SampleIndex == sample,
                3 => true,
                _ => false,
            };
            if (!match)
            {
                return;
            }

            if (previous.DuplicateAction is 0 or 1)
            {
                KeyOff(ref voice);
            }

            if (previous.DuplicateAction == 0)
            {
                voice.Volume = voice.FadeOut = 0;
                voice.Fading = voice.FastRamp = true;
            }
            else if (previous.DuplicateAction == 2)
            {
                voice.Fading = true;
            }
        }

        private uint ItAutoVibratoFrequency(ref XmChannel channel, int period)
        {
            Mo3Sample? sample = channel.Sample;
            if (sample == null || sample.VibratoDepth == 0 || sample.VibratoRate == 0)
            {
                return PeriodFrequency(period, channel.C5Speed);
            }

            int phase = channel.AutoVibratoPosition & 255;
            channel.AutoVibratoDepth = Math.Min(sample.VibratoDepth * 256, channel.AutoVibratoDepth + sample.VibratoSweep);
            int depth = channel.AutoVibratoDepth / 256;
            channel.AutoVibratoPosition += sample.VibratoRate;
            int wave = sample.VibratoType == 4 ? (phase + 1) / 2 - 64 : ItWaveform(sample.VibratoType, phase);
            int delta = wave * depth / 64;
            int absolute = Math.Abs(delta);
            long baseValue = (long)Math.Min(period, int.MaxValue / 256) * 256;
            uint ratio = (delta < 0 ? linearSlideDownTable : linearSlideUpTable)[absolute / 4];
            long change = baseValue * ratio / 65536 - baseValue;
            if ((absolute & 3) != 0)
            {
                ratio = (delta < 0 ? fineLinearSlideDownTable : fineLinearSlideUpTable)[absolute & 3];
                change += baseValue * ratio / 65536 - baseValue;
            }

            return (uint)Math.Min(uint.MaxValue, (baseValue + change) >> 4);
        }

        private Mo3Cell RecallItEffect(ref XmChannel channel, Mo3Cell cell, bool scanning = false)
        {
            int value = cell.Parameter;
            bool toneEffect = cell.Effect is XmEffect.TonePortamento or XmEffect.TonePortamentoVolumeSlide;
            if (toneEffect)
            {
                InitializeItTonePortamento(ref channel, cell.Effect == XmEffect.TonePortamento ? value : 0);
            }

            if (!scanning && cell.VolumeEffect == XmVolumeEffect.TonePortamento)
            {
                ReadOnlySpan<byte> speeds = [0, 1, 4, 8, 16, 32, 64, 96, 128, 255];
                InitializeItTonePortamento(ref channel, PortableLibraryCompat.ReadAt(speeds, Math.Min(9, (int)cell.Volume)));
            }

            if (!scanning && cell.Volume != 0 && cell.VolumeEffect is XmVolumeEffect.PortaUp or XmVolumeEffect.PortaDown)
            {
                channel.PortaUp = channel.PortaDown = cell.Volume * 4;
                if (!toneEffect && (this.module.Flags & 0x400) != 0)
                {
                    channel.TonePortamento = channel.PortaUp;
                }
            }

            switch (cell.Effect)
            {
                case XmEffect.Arpeggio:
                    value = Remember(ref channel.Arpeggio, value);
                    break;
                case XmEffect.PortaUp:
                case XmEffect.PortaDown:
                    value = Remember(ref channel.PortaUp, value);
                    channel.PortaDown = value;
                    if ((this.module.Flags & 0x400) != 0)
                    {
                        channel.TonePortamento = value;
                    }

                    break;
                case XmEffect.TonePortamento:
                    value = channel.TonePortamento;
                    break;
                case XmEffect.VolumeSlide:
                case XmEffect.TonePortamentoVolumeSlide:
                case XmEffect.VibratoVolumeSlide:
                    value = Remember(ref channel.VolumeSlide, value);
                    break;
                case XmEffect.Tremor:
                    value = Remember(ref channel.TremorMemory, value);
                    break;
                case XmEffect.Retrigger:
                    value = Remember(ref channel.RetriggerParameter, value);
                    break;
                case XmEffect.S3mExtended:
                    value = Remember(ref channel.S3mMemory, value);
                    break;
            }

            return cell with
            {
                Parameter = (byte)value
            };
        }

        private void InitializeItTonePortamento(ref XmChannel channel, int value)
        {
            if ((this.module.Flags & 0x400) != 0)
            {
                value = value == 0 ? channel.PortaUp : value;
                channel.PortaUp = channel.PortaDown = value;
            }

            if (value != 0)
            {
                channel.TonePortamento = value;
            }
        }

        private int ItWaveform(int type, int position)
        {
            position &= 255;
            return (type & 3) switch
            {
                1 => 64 - ((position + 1) >> 1),
                2 => position < 128 ? 64 : 0,
                3 => this.random.Next(128) - 64,
                _ => XmPitch.ITSinusTable[position],
            };
        }
    }
}
