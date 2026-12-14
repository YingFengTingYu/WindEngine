#nullable enable
using System;
// Integer mixer, volume ramps and loop handling adapted from OpenMPT 0.8.7,
// Sndmix.cpp, Fastmix.cpp, IntMixer.h and MixerLoops.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt in the repository.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private void BeginSongFade()
        {
            this.fadingSong = true;
            this.samplesUntilNextTick = Math.Max(1, SampleRate / 10);
            for (int channel = 0; channel < this.channels.Length; channel++)
            {
                if (!this.channelMixedThisTick[channel])
                {
                    continue;
                }

                FadeChannel(ref this.channels[channel], this.samplesUntilNextTick);
            }

            for (int tail = 0; tail < this.tails.Length; tail++)
            {
                if (this.tailMixedThisTick[tail])
                {
                    FadeChannel(ref this.tails[tail], this.samplesUntilNextTick);
                }
            }
        }

        private static void FadeChannel(ref XmChannel channel, int frames)
        {
            if (!channel.Active)
            {
                return;
            }

            channel.TargetLeftVolume = channel.TargetRightVolume = 0;
            channel.LeftRamp = -channel.LeftVolume * 4096 / frames;
            channel.RightRamp = -channel.RightVolume * 4096 / frames;
            channel.RampLeftVolume = channel.LeftVolume * 4096;
            channel.RampRightVolume = channel.RightVolume * 4096;
            channel.RampRemaining = frames;
        }

        private void StartTail(ref XmChannel channel, int index)
        {
            if (channel.Sample?.IsOpl == true && (this.module.ModuleType != Mo3ModuleType.It || channel.InstrumentData == null || channel.NewNoteAction != 1))
            {
                this.opl?.NoteOff(index);
                return;
            }

            if (this.channelMuted[index] || !channel.Active || (channel.LeftVolume | channel.RightVolume) == 0 && !(this.module.ModuleType == Mo3ModuleType.It && channel.InstrumentData != null))
            {
                return;
            }

            int slot = -1;
            for (int tail = 0; tail < this.tails.Length; tail++)
            {
                if (!this.tails[tail].Active)
                {
                    slot = tail;
                    break;
                }
            }

            if (slot < 0)
            {
                if (channel.FadeOut == 0)
                {
                    return;
                }

                // The upstream mixer has 256 total voices. Cut tails with zero
                // fade volume are the first candidates when every slot is in use.
                for (int tail = 0; tail < this.tails.Length; tail++)
                {
                    if (this.tails[tail].FadeOut == 0)
                    {
                        slot = tail;
                        break;
                    }
                }
            }

            if (slot < 0)
            {
                int volume = (channel.RealVolume << 9) | channel.Volume;
                int envelope = 0;
                for (int tail = 0; tail < this.tails.Length; tail++)
                {
                    ref XmChannel candidate = ref this.tails[tail];
                    int candidateVolume = (candidate.RealVolume << 9) | candidate.Volume;
                    if (candidate.Sample?.LoopMode != Mo3LoopMode.None)
                    {
                        candidateVolume /= 2;
                    }

                    if (candidateVolume < volume || candidateVolume == volume && (candidate.VolumeEnvelopeTick > envelope || candidate.InstrumentData?.VolumeEnvelope.Enabled != true))
                    {
                        slot = tail;
                        volume = candidateVolume;
                        envelope = candidate.VolumeEnvelopeTick;
                    }
                }

                if (slot < 0)
                {
                    return;
                }
            }

            this.tailOwners[slot] = index;
            if (channel.Sample?.IsOpl == true)
            {
                this.opl?.Move(index, this.channels.Length + slot);
            }

            // An XM new note cuts the old voice through OpenMPT's short NNA volume ramp.
            this.tails[slot] = channel;
            this.tails[slot].Fading = true;
            this.tails[slot].FadeOut = 0;
            if (this.module.ModuleType == Mo3ModuleType.It && channel.InstrumentData != null)
            {
                this.tails[slot].Fading = channel.Fading;
                this.tails[slot].FadeOut = channel.FadeOut;
                switch (channel.NewNoteAction)
                {
                    case 0:
                        this.tails[slot].Fading = true;
                        this.tails[slot].FadeOut = 0;
                        break;
                    case 2:
                        KeyOff(ref this.tails[slot]);
                        break;
                    case 3:
                        this.tails[slot].Fading = true;
                        break;
                }
            }

            this.tails[slot].FastRamp = this.module.ModuleType != Mo3ModuleType.It || channel.InstrumentData == null || channel.NewNoteAction == 0;
            this.tails[slot].Cell = Mo3Cell.Empty;
            this.tails[slot].VibratoActive = false;
            this.tails[slot].PanbrelloOffset = 0;
            channel.Active = false;
            channel.LeftVolume = channel.RightVolume = 0;
            channel.LastLeft = channel.LastRight = 0;
        }

        private int PlayingEnvelopePosition(ref XmChannel channel, Mo3Envelope envelope, int bit, int nextPosition)
        {
            if (this.module.ModuleType != Mo3ModuleType.It)
            {
                return envelope.Enabled ? nextPosition : -1;
            }

            // IT's S7x commands pause the envelope counter and hold its last value.
            ref int previous = ref bit == 1 ? ref channel.LastVolumeEnvelopeTick : ref bit == 2 ? ref channel.LastPanningEnvelopeTick : ref channel.LastPitchEnvelopeTick;
            if ((channel.EnvelopeMask & bit) != 0)
            {
                previous = nextPosition;
            }

            return previous;
        }

        private void PrimeOplNote(ref XmChannel channel, int index)
        {
            if (channel.OplNewNote && channel.Sample?.IsOpl == true && this.opl != null)
            {
                this.opl.NoteOff(index);
                this.opl.Patch(index, channel.Sample.OplPatch.Span);
                channel.OplNewNote = false;
            }
        }

        private void PrepareChannelMix(ref XmChannel channel, int channelVolume, int voiceIndex)
        {
            int volume = 0;
            int panning = Math.Clamp(channel.Panning + channel.PanSwing, 0, 256);
            uint oplFrequency = 0;
            if (channel.Active && channel.Period != 0)
            {
                volume = Math.Clamp(ModulateVolume(ref channel), 0, 256) * 64;
                Mo3Instrument? instrument = channel.InstrumentData;
                if (instrument != null)
                {
                    Mo3Envelope envelope = instrument.VolumeEnvelope;
                    int envelopePosition = PlayingEnvelopePosition(ref channel, envelope, 1, channel.VolumeEnvelopeTick);
                    if (envelopePosition >= 0 && !envelope.Points.IsEmpty)
                    {
                        int envelopeValue = EnvelopeValue(envelope, envelopePosition, 256);
                        if (envelope.ReleasePoint < envelope.Points.Length && channel.ReleaseEnvelopeValue >= 0)
                        {
                            int releaseValue = PortableLibraryCompat.ReadAt(envelope.Points.Span, envelope.ReleasePoint).Value * 4;
                            envelopeValue = releaseValue > 0 ? channel.ReleaseEnvelopeValue * envelopeValue / releaseValue : 0;
                        }

                        volume = volume * Math.Clamp(envelopeValue, 0, 512) / 256;
                    }

                    if (channel.Fading)
                    {
                        channel.FadeOut = Math.Max(0, channel.FadeOut - instrument.FadeOut * 2);
                        volume = (int)((long)volume * channel.FadeOut / 65536);
                    }

                    envelope = instrument.PanningEnvelope;
                    envelopePosition = PlayingEnvelopePosition(ref channel, envelope, 2, channel.PanningEnvelopeTick);
                    if (envelopePosition >= 0 && !envelope.Points.IsEmpty)
                    {
                        int offset = EnvelopeValue(envelope, envelopePosition, 64) - 32;
                        panning += offset * Math.Min(panning, 256 - panning) / 32;
                        panning = Math.Clamp(panning, 0, 256);
                    }
                }
                else if (channel.Fading)
                {
                    volume = 0;
                    channel.FadeOut = 0;
                }

                channel.Period = Math.Max(16, channel.Period);
                channel.EffectivePeriod = GetEffectivePeriod(ref channel);
                if (this.module.ModuleType == Mo3ModuleType.It && instrument != null)
                {
                    panning = Math.Clamp(panning + (channel.PatternNote - instrument.PitchPanCenter - 1) * instrument.PitchPanSeparation / 2, 0, 256);
                    Mo3Envelope pitch = instrument.PitchEnvelope;
                    int envelopePosition = PlayingEnvelopePosition(ref channel, pitch, 4, channel.PitchEnvelopeTick);
                    if (envelopePosition >= 0 && !pitch.Points.IsEmpty)
                    {
                        int value = EnvelopeValue(pitch, envelopePosition, 512) - 256;
                        if (pitch.Filter)
                        {
                            int cutoff = SetupFilter(ref channel, !channel.FilterEnabled, value);
                            if (cutoff >= 0 && channel.Sample?.IsOpl == true)
                            {
                                this.opl?.Volume(voiceIndex, cutoff / 4, true);
                            }
                        }
                        else
                        {
                            uint ratio = (value < 0 ? linearSlideDownTable : linearSlideUpTable)[Math.Min(255, Math.Abs(value))];
                            channel.EffectivePeriod = (int)Math.Min(int.MaxValue, (long)channel.EffectivePeriod * ratio / 65536);
                        }
                    }
                }

                uint frequency = Math.Min(this.module.ModuleType == Mo3ModuleType.It ? ItAutoVibratoFrequency(ref channel, Math.Max(16, channel.EffectivePeriod)) : PeriodFrequency(Math.Max(16, channel.EffectivePeriod), channel.C5Speed), int.MaxValue);
                if (channel.MicroTuning != 0)
                {
                    double tuning = channel.MicroTuning * (double)(instrument?.MidiPitchWheelDepth ?? 1);
                    frequency = (uint)Math.Clamp(Math.Round(frequency * Math.Pow(2, tuning / (12 * 256 * 128)), MidpointRounding.AwayFromZero), 0, int.MaxValue);
                }

                if (instrument?.PitchTempoLock > 0)
                {
                    frequency = (uint)Math.Min(int.MaxValue, ((ulong)frequency * (uint)this.tempo * 10000 + instrument.PitchTempoLock / 2) / instrument.PitchTempoLock);
                }

                oplFrequency = frequency;
                channel.Increment = Math.Max(1, (long)(((ulong)frequency << 32) / ((uint)SampleRate * 16)));
                if (channel.Cell.Effect == XmEffect.Panbrello)
                {
                    int delta = this.module.ModuleType == Mo3ModuleType.It ? ItWaveform(channel.PanbrelloType, channel.PanbrelloPosition) : Waveform(channel.PanbrelloType, (channel.PanbrelloPosition + 16) >> 2);
                    if (this.module.ModuleType == Mo3ModuleType.It && channel.PanbrelloType == 3)
                    {
                        if (channel.PanbrelloPosition == 0 || channel.PanbrelloPosition >= channel.PanbrelloSpeed)
                        {
                            channel.PanbrelloPosition = 0;
                            channel.PanbrelloRandomMemory = delta;
                        }

                        channel.PanbrelloPosition++;
                        delta = channel.PanbrelloRandomMemory;
                    }
                    else
                    {
                        channel.PanbrelloPosition = (channel.PanbrelloPosition + channel.PanbrelloSpeed) & 255;
                    }

                    if (this.module.ModuleType == Mo3ModuleType.It)
                    {
                        channel.PanbrelloOffset = unchecked((sbyte)delta);
                    }

                    panning = Math.Clamp(panning + (delta * channel.PanbrelloDepth + 2) / 8, 0, 256);
                }
            }

            if (channel.Cell.Effect != XmEffect.Panbrello && this.module.ModuleType == Mo3ModuleType.It)
            {
                panning = Math.Clamp(panning + (channel.PanbrelloOffset * channel.PanbrelloDepth + 2) / 8, 0, 256);
            }

            // These integer truncation steps deliberately follow MixLevels::Compatible.
            int realVolume = volume * channelVolume / 64;
            if (this.module.ModuleType is Mo3ModuleType.S3m or Mo3ModuleType.It)
            {
                int instrumentVolume = (channel.Sample?.GlobalVolume ?? 64) * (channel.InstrumentData?.GlobalVolume ?? 64) / 64;
                instrumentVolume = Math.Clamp(instrumentVolume + channel.VolumeSwing, 0, 64);
                realVolume = realVolume * channel.GlobalVolume / 64;
                realVolume = realVolume * instrumentVolume / 64;
            }

            if (channel.InstrumentData?.Muted == true)
            {
                realVolume = 0;
            }

            channel.RealVolume = realVolume;
            if (this.opl != null)
            {
                if (channel.Sample?.IsOpl == true && this.module.ModuleType == Mo3ModuleType.It && channel.Fading)
                {
                    this.opl.NoteOff(voiceIndex);
                }
                else if (channel.Sample?.IsOpl == true && channel.Active && channel.Period != 0)
                {
                    PrimeOplNote(ref channel, voiceIndex);
                    if (this.module.ModuleType == Mo3ModuleType.S3m && channel.KeyOff)
                    {
                        this.opl.NoteOff(voiceIndex);
                    }
                    else
                    {
                        this.opl.Frequency(voiceIndex, oplFrequency, channel.KeyOff || channel.Fading && channel.FadeOut == 0);
                    }

                    this.opl.Volume(voiceIndex, Math.Clamp((realVolume * 63 + 8192) / 16384, 0, 63));
                    this.opl.Pan(voiceIndex, panning);
                    if (channel.Fading && channel.FadeOut == 0)
                    {
                        this.opl.Cut(voiceIndex);
                    }
                }
                else
                {
                    this.opl.Cut(voiceIndex);
                }
            }

            realVolume = realVolume * this.module.SamplePreAmp / 128;
            realVolume /= 2;
            channel.TargetLeftVolume = realVolume * (256 - panning) / 256 / 2;
            channel.TargetRightVolume = realVolume * panning / 256 / 2;
            if (channel.Surround)
            {
                channel.TargetRightVolume = -channel.TargetRightVolume;
            }

            SetRamp(ref channel);
            if (channel.InstrumentData != null)
            {
                bool unused = false;
                if (this.module.ModuleType == Mo3ModuleType.It)
                {
                    Mo3Envelope volumeEnvelope = channel.InstrumentData.VolumeEnvelope;
                    if ((channel.EnvelopeMask & 1) != 0 && !volumeEnvelope.Points.IsEmpty && !volumeEnvelope.Loop && (!volumeEnvelope.Sustain || channel.KeyOff) && channel.VolumeEnvelopeTick >= PortableLibraryCompat.ReadAt(volumeEnvelope.Points.Span, ^1).Tick)
                    {
                        channel.Fading = true;
                        if (PortableLibraryCompat.ReadAt(volumeEnvelope.Points.Span, ^1).Value == 0)
                        {
                            channel.FadeOut = 0;
                        }
                    }

                    if ((channel.EnvelopeMask & 4) != 0)
                    {
                        AdvanceEnvelope(channel.InstrumentData.PitchEnvelope, ref channel.PitchEnvelopeTick, channel.KeyOff, ref unused, false);
                    }
                }

                if (this.module.ModuleType != Mo3ModuleType.It || (channel.EnvelopeMask & 1) != 0)
                {
                    AdvanceEnvelope(channel.InstrumentData.VolumeEnvelope, ref channel.VolumeEnvelopeTick, channel.KeyOff, ref unused, false);
                }

                if (this.module.ModuleType != Mo3ModuleType.It || (channel.EnvelopeMask & 2) != 0)
                {
                    AdvanceEnvelope(channel.InstrumentData.PanningEnvelope, ref channel.PanningEnvelopeTick, channel.KeyOff, ref channel.PanningEnvelopePaused, true);
                }
            }
        }

        private void SetRamp(ref XmChannel channel)
        {
            channel.RampRemaining = 0;
            channel.LeftRamp = channel.RightRamp = 0;
            if (channel.LeftVolume != channel.TargetLeftVolume || channel.RightVolume != channel.TargetRightVolume)
            {
                bool rampUp = channel.TargetLeftVolume > channel.LeftVolume || channel.TargetRightVolume > channel.RightVolume;
                int microseconds = VolumeRamping ? (rampUp ? 363 : 952) : 0;
                int length = Math.Max(1, (int)(((long)microseconds * SampleRate + 500000) / 1000000));
                bool customRamp = rampUp && channel.InstrumentData?.VolumeRampUp > 0;
                if (customRamp)
                {
                    length = Math.Max(1, (int)((long)SampleRate * channel.InstrumentData!.VolumeRampUp / 100000));
                }

                if (!customRamp && (channel.LeftVolume | channel.RightVolume) != 0 && (channel.TargetLeftVolume | channel.TargetRightVolume) != 0 && !channel.FastRamp)
                {
                    length = Math.Clamp(this.samplesUntilNextTick, length, 2048);
                }

                channel.LeftRamp = (channel.TargetLeftVolume - channel.LeftVolume) * 4096 / length;
                channel.RightRamp = (channel.TargetRightVolume - channel.RightVolume) * 4096 / length;
                channel.LeftVolume = channel.TargetLeftVolume - channel.LeftRamp * length / 4096;
                channel.RightVolume = channel.TargetRightVolume - channel.RightRamp * length / 4096;
                if ((channel.LeftRamp | channel.RightRamp) != 0)
                {
                    channel.RampRemaining = length;
                }
                else
                {
                    channel.LeftVolume = channel.TargetLeftVolume;
                    channel.RightVolume = channel.TargetRightVolume;
                }
            }

            channel.RampLeftVolume = channel.LeftVolume * 4096;
            channel.RampRightVolume = channel.RightVolume * 4096;
            channel.FastRamp = false;
        }

        private void Mix(Span<float> output, int frames, bool additive, float songGain)
        {
            Span<int> mix = this.mixBuffer.AsSpan(0, frames * 2);
            // StereoFill runs before any voice can release a new offset into this block.
            FillGlobalOffset(mix, frames);
            for (int index = 0; index < this.channels.Length; index++)
            {
                if (!this.channelMixedThisTick[index])
                {
                    continue;
                }

                MixChannel(ref this.channels[index], mix, frames);
            }

            for (int tail = 0; tail < this.tails.Length; tail++)
            {
                if (this.tailMixedThisTick[tail])
                {
                    MixChannel(ref this.tails[tail], mix, frames);
                }
            }

            this.opl?.Mix(mix);
            float gain = (float)(this.masterGain * this.globalVolume / 256 / 134217728.0);
            if (additive)
            {
                for (int index = 0; index < output.Length; index++)
                {
                    float pcm = mix[index] * gain;
                    float scaled = pcm * songGain;
                    output[index] += scaled;
                }
            }
            else
            {
                for (int index = 0; index < output.Length; index++)
                {
                    output[index] = mix[index] * gain;
                }
            }
        }

        private void FillGlobalOffset(Span<int> mix, int frames)
        {
            if (this.dryOffsetLeft == 0 && this.dryOffsetRight == 0)
            {
                mix.Clear();
                return;
            }

            for (int frame = 0; frame < frames; frame++)
            {
                this.dryOffsetLeft -= DecayStep(this.dryOffsetLeft);
                this.dryOffsetRight -= DecayStep(this.dryOffsetRight);
                mix[frame * 2] = this.dryOffsetLeft;
                mix[frame * 2 + 1] = this.dryOffsetRight;
            }
        }

        private void EndChannelOffset(ref XmChannel channel, Span<int> mix, int firstFrame, int frames)
        {
            int left = channel.LastLeft;
            int right = channel.LastRight;
            if (left == 0 && right == 0)
            {
                return;
            }

            for (int frame = firstFrame; frame < frames; frame++)
            {
                left -= DecayStep(left);
                right -= DecayStep(right);
                mix[frame * 2] = unchecked(mix[frame * 2] + left);
                mix[frame * 2 + 1] = unchecked(mix[frame * 2 + 1] + right);
            }

            // This residue joins StereoFill on the next block, including across order/row seeks.
            this.dryOffsetLeft = unchecked(this.dryOffsetLeft + left);
            this.dryOffsetRight = unchecked(this.dryOffsetRight + right);
            channel.LastLeft = channel.LastRight = 0;
        }

        private void MixChannel(ref XmChannel channel, Span<int> mix, int frames)
        {
            Mo3Interpolation voiceInterpolation = channel.InstrumentData?.ResamplingMode switch
            {
                0 => Mo3Interpolation.Nearest,
                1 => Mo3Interpolation.Linear,
                2 => Mo3Interpolation.Cubic,
                3 => Mo3Interpolation.Sinc8,
                4 => Mo3Interpolation.WindowedFir,
                _ => this.interpolation,
            };
            if (channel.Sample?.IsOpl == true)
            {
                return;
            }

            if (!channel.Active && channel.LastLeft == 0 && channel.LastRight == 0)
            {
                return;
            }

            for (int frame = 0; frame < frames; frame++)
            {
                if (!channel.Active || !NormalizeSamplePosition(ref channel))
                {
                    channel.Active = false;
                    channel.Position = 0;
                    channel.RampRemaining = 0;
                    channel.Reverse = false;
                    EndChannelOffset(ref channel, mix, frame, frames);
                    return;
                }

                int contiguousFrames = MixContiguousSinc(ref channel, mix.Slice(frame * 2), frames - frame, voiceInterpolation);
                if (contiguousFrames != 0)
                {
                    frame += contiguousFrames - 1;
                    continue;
                }

                int value = XmResampler.Interpolate(ref channel, voiceInterpolation);
                bool stereo = channel.Sample!.Channels == 2;
                int rightValue = stereo ? XmResampler.Interpolate(ref channel, voiceInterpolation, 1) : value;
                if (channel.FilterEnabled)
                {
                    value = FilterSample(ref channel, value, ref channel.FilterLeft1, ref channel.FilterLeft2);
                    rightValue = stereo ? FilterSample(ref channel, rightValue, ref channel.FilterRight1, ref channel.FilterRight2) : value;
                }

                bool rampCompleted = false;
                if (channel.RampRemaining > 0)
                {
                    channel.RampLeftVolume += channel.LeftRamp;
                    channel.RampRightVolume += channel.RightRamp;
                    channel.LeftVolume = channel.RampLeftVolume >> 12;
                    channel.RightVolume = channel.RampRightVolume >> 12;
                    channel.RampRemaining--;
                    rampCompleted = channel.RampRemaining == 0;
                }

                int left = unchecked(value * channel.LeftVolume);
                int right = unchecked(rightValue * channel.RightVolume);
                channel.LastLeft = left;
                channel.LastRight = right;
                channel.Position += channel.Reverse ? -channel.Increment : channel.Increment;
                if (channel.RampRemaining == 0)
                {
                    channel.LeftVolume = channel.TargetLeftVolume;
                    channel.RightVolume = channel.TargetRightVolume;
                    if (rampCompleted && channel.Fading && channel.FadeOut == 0)
                    {
                        channel.Active = false;
                    }
                }

                mix[frame * 2] = unchecked(mix[frame * 2] + left);
                mix[frame * 2 + 1] = unchecked(mix[frame * 2 + 1] + right);
            }
        }

        // Consume a region whose eight taps need no endpoint or loop mapping. Boundary frames
        // still use the scalar control path above, including direction changes and DC release.
        private int MixContiguousSinc(ref XmChannel channel, Span<int> mix, int frames, Mo3Interpolation voiceInterpolation)
        {
            if (channel.FilterEnabled || voiceInterpolation != Mo3Interpolation.Sinc8 || channel.Increment == 0x100000000L || channel.Sample!.Channels != 1)
            {
                return 0;
            }

            Mo3Sample sample = channel.Sample!;
            int position = (int)(channel.Position >> 32);
            bool hasLoop = sample.LoopMode != Mo3LoopMode.None;
            int wrapThreshold = Math.Max(sample.LoopStart, sample.LoopEnd - 16);
            bool wrapLookbehind = sample.LoopMode == Mo3LoopMode.Forward && channel.HasLooped || hasLoop && position >= wrapThreshold;
            long lower = (long)((wrapLookbehind ? sample.LoopStart : 0) + 3) << 32;
            long upper = (long)((hasLoop ? sample.LoopEnd : sample.Length) - 4) << 32;
            if (hasLoop && !wrapLookbehind && !channel.Reverse)
            {
                // Lookbehind changes at this threshold. Re-evaluate the next run there.
                upper = Math.Min(upper, (long)wrapThreshold << 32);
            }

            if (hasLoop && channel.Reverse)
            {
                lower = Math.Max(lower, (long)sample.LoopStart << 32);
            }

            long samplePosition = channel.Position;
            if (samplePosition < lower || samplePosition >= upper)
            {
                return 0;
            }

            long available = channel.Reverse ? (samplePosition - lower) / channel.Increment + 1 : (upper - 1 - samplePosition) / channel.Increment + 1;
            int count = (int)Math.Min(frames, available);
            bool ramping = channel.RampRemaining != 0;
            if (ramping)
            {
                count = Math.Min(count, channel.RampRemaining);
            }
            else if (channel.LeftVolume != channel.TargetLeftVolume || channel.RightVolume != channel.TargetRightVolume)
            {
                return 0;
            }

            if (count < 4)
            {
                return 0;
            }

            ref short data = ref MemoryMarshal.GetReference(sample.Data.Span);
            ref short table = ref PortableLibraryCompat.GetArrayDataReference(XmResampler.GetSincTable(channel.Increment));
            long increment = channel.Reverse ? -channel.Increment : channel.Increment;
            int leftVolume = channel.LeftVolume;
            int rightVolume = channel.RightVolume;
            int left = 0;
            int right = 0;
            if (ramping)
            {
                int rampLeft = channel.RampLeftVolume;
                int rampRight = channel.RampRightVolume;
                int leftStep = channel.LeftRamp;
                int rightStep = channel.RightRamp;
                for (int frame = 0; frame < count; frame++)
                {
                    int value = XmResampler.Dot8(ref Unsafe.Add(ref data, (int)(samplePosition >> 32) - 3), ref Unsafe.Add(ref table, (int)((uint)samplePosition >> 20) * 8)) / 32768;
                    rampLeft += leftStep;
                    rampRight += rightStep;
                    leftVolume = rampLeft >> 12;
                    rightVolume = rampRight >> 12;
                    left = unchecked(value * leftVolume);
                    right = unchecked(value * rightVolume);
                    mix[frame * 2] = unchecked(mix[frame * 2] + left);
                    mix[frame * 2 + 1] = unchecked(mix[frame * 2 + 1] + right);
                    samplePosition += increment;
                }

                channel.RampLeftVolume = rampLeft;
                channel.RampRightVolume = rampRight;
                channel.RampRemaining -= count;
                if (channel.RampRemaining == 0)
                {
                    leftVolume = channel.TargetLeftVolume;
                    rightVolume = channel.TargetRightVolume;
                    if (channel.Fading && channel.FadeOut == 0)
                    {
                        channel.Active = false;
                    }
                }
            }
            else
            {
                for (int frame = 0; frame < count; frame++)
                {
                    int value = XmResampler.Dot8(ref Unsafe.Add(ref data, (int)(samplePosition >> 32) - 3), ref Unsafe.Add(ref table, (int)((uint)samplePosition >> 20) * 8)) / 32768;
                    left = unchecked(value * leftVolume);
                    right = unchecked(value * rightVolume);
                    mix[frame * 2] = unchecked(mix[frame * 2] + left);
                    mix[frame * 2 + 1] = unchecked(mix[frame * 2 + 1] + right);
                    samplePosition += increment;
                }
            }

            channel.Position = samplePosition;
            channel.LeftVolume = leftVolume;
            channel.RightVolume = rightVolume;
            channel.LastLeft = left;
            channel.LastRight = right;
            return count;
        }

        private static int DecayStep(int value) => value > 0 ? (int)(((long)value + 255) / 256) : (int)(((long)value - 255) / 256);
        private bool NormalizeSamplePosition(ref XmChannel channel)
        {
            Mo3Sample? sample = channel.Sample;
            if (sample == null || sample.Length == 0 || channel.Period == 0 || channel.Increment == 0)
            {
                return false;
            }

            if (sample.LoopMode == Mo3LoopMode.None)
            {
                return channel.Position >= 0 && channel.Position < ((long)sample.Length << 32);
            }

            long start = (long)sample.LoopStart << 32;
            long end = (long)sample.LoopEnd << 32;
            long length = end - start;
            if (sample.LoopMode == Mo3LoopMode.Forward)
            {
                if (channel.Position >= end)
                {
                    channel.Position = start + (channel.Position - start) % length;
                    channel.HasLooped = true;
                }
            }
            else if (channel.Reverse && channel.Position < start)
            {
                channel.Position = start + start - channel.Position;
                if ((channel.Position >> 32) >= (sample.LoopStart + sample.LoopEnd) / 2)
                {
                    channel.Position = start;
                }

                channel.Reverse = false;
                channel.HasLooped = true;
            }
            else if (!channel.Reverse && channel.Position >= end)
            {
                long overshoot = channel.Position - end;
                long endpoint = this.module.ModuleType == Mo3ModuleType.It ? 1L << 32 : 0;
                channel.Position = overshoot < length - endpoint ? end - endpoint - overshoot : start;
                channel.Reverse = true;
                channel.HasLooped = true;
            }

            return true;
        }
    }
}
