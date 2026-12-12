#nullable enable
using System;

// Resonant filter adapted from OpenMPT 0.8.7 Snd_flt.cpp, Snd_fx.cpp and IntMixer.h.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private void ProcessMidiMacro(ref XmChannel channel, int parameter, bool smooth = false, int voice = -1)
        {
            int index = parameter < 128 ? channel.ActiveMacro : 16 + (parameter & 127);
            foreach (Mo3MidiMessage message in this.module.MidiMacros[index])
            {
                int value = message.Value < 0 ? parameter : message.Value;
                int ticks = Math.Max(1, this.speed * (this.patternDelay + 1) - CurrentTick);
                if (message.Code == 0 && value < 128)
                {
                    channel.RestoreCutoff = 0;
                    channel.FilterCutoff = smooth ? (int)Math.Round(channel.FilterCutoff + (value - channel.FilterCutoff) / (double)ticks, MidpointRounding.AwayFromZero) : value;
                }
                else if (message.Code == 1 && value < 128)
                {
                    channel.RestoreResonance = 0;
                    channel.FilterResonance = smooth ? (int)Math.Round(channel.FilterResonance + (value - channel.FilterResonance) / (double)ticks, MidpointRounding.AwayFromZero) : value;
                }
                else if (message.Code == 2 && value < 32)
                {
                    channel.FilterHighPass = value >= 16;
                }
                else
                {
                    continue;
                }

                int cutoff = SetupFilter(ref channel, !channel.FilterEnabled);
                if (message.Code == 0 && cutoff >= 0 && voice >= 0 && channel.Sample?.IsOpl == true)
                {
                    this.opl?.Volume(voice, cutoff / 4, true);
                }
            }
        }

        private int SetupFilter(ref XmChannel channel, bool reset, int envelope = 256)
        {
            channel.FilterCutoff = Math.Clamp(channel.FilterCutoff + channel.CutoffSwing, 0, 127);
            channel.FilterResonance = Math.Clamp(channel.FilterResonance + channel.ResonanceSwing, 0, 127);
            channel.CutoffSwing = channel.ResonanceSwing = 0;
            int computedCutoff = channel.FilterCutoff * (envelope + 256) / 256;
            if (this.module.ModuleType == Mo3ModuleType.It && channel.FilterResonance == 0 && computedCutoff >= 254)
            {
                if (channel.TriggeredNote)
                {
                    channel.FilterEnabled = false;
                }

                return -1;
            }

            float cutoff = channel.FilterCutoff * (envelope + 256);
            float frequency = 110f * MathF.Pow(2f, 0.25f + cutoff / ((this.module.Flags & 0x200000) != 0 ? 20f * 512f : 24f * 512f));
            frequency = Math.Min(Math.Clamp(frequency, 120f, 20000f), SampleRate * 0.5f);
            float damping = MathF.Pow(10f, -channel.FilterResonance * ((24f / 128f) / 20f));
            float ratio = frequency * (2f * MathF.PI) / SampleRate;
            float d = Math.Min((1f - 2f * damping) * ratio, 2f);
            d = (2f * damping - d) / ratio;
            float e = 1f / (ratio * ratio);
            if (this.module.ModuleType == Mo3ModuleType.It && (this.module.Flags & 0x200000) == 0)
            {
                float r = SampleRate / (frequency * (2f * MathF.PI));
                d = damping * r + damping - 1f;
                e = r * r;
            }

            float a = 1f / (1f + d + e);
            channel.FilterA = (int)MathF.Round((channel.FilterHighPass ? 1f - a : a) * 16777216f, MidpointRounding.AwayFromZero);
            channel.FilterB = (int)MathF.Round((d + e + e) / (1f + d + e) * 16777216f, MidpointRounding.AwayFromZero);
            channel.FilterC = (int)MathF.Round(-e / (1f + d + e) * 16777216f, MidpointRounding.AwayFromZero);
            if (!channel.FilterHighPass && channel.FilterA == 0)
            {
                channel.FilterA = 1;
            }

            channel.FilterEnabled = true;
            if (reset)
            {
                channel.FilterLeft1 = channel.FilterLeft2 = channel.FilterRight1 = channel.FilterRight2 = 0;
            }

            return computedCutoff;
        }

        private static int FilterSample(ref XmChannel channel, int sample, ref int previous, ref int previous2)
        {
            int input = sample * 256;
            long sum = (long)input * channel.FilterA + (long)Math.Clamp(previous, -16777216, 16776704) * channel.FilterB + (long)Math.Clamp(previous2, -16777216, 16776704) * channel.FilterC + 8388608;
            int value = (int)(sum >> 24);
            previous2 = previous;
            previous = value - (channel.FilterHighPass ? input : 0);
            return value / 256;
        }
    }
}
