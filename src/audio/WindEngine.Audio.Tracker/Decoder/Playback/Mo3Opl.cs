#nullable enable
using System;

// Adapted from OpenMPT 0.8.7 soundlib/OPL.cpp, BSD-3-Clause.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors.
// Includes Schism Tracker contributions relicensed to BSD with permission.
// See licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    internal sealed class Mo3Opl
    {
        private readonly OpalSynth synth;
        private readonly int[] channelToVoice = new int[256];
        private readonly int[] voiceToChannel = new int[18];
        private readonly int[] keyOnBlock = new int[18];
        private readonly byte[][] patches = new byte[18][];
        private bool active;
        public Mo3Opl(int sampleRate)
        {
            this.synth = new OpalSynth(sampleRate);
            for (int voice = 0; voice < this.patches.Length; voice++)
            {
                this.patches[voice] = new byte[12];
            }

            Reset();
        }

        public void Reset()
        {
            if (this.active)
            {
                for (int channel = 0; channel < this.channelToVoice.Length; channel++)
                {
                    Cut(channel);
                }
            }

            this.active = false;
            Array.Fill(this.channelToVoice, -1);
            Array.Fill(this.voiceToChannel, -1);
            PortableLibraryCompat.ClearArray(this.keyOnBlock);
            this.synth.Port(0x105, 1);
            this.synth.Port(0x104, 0);
        }

        private static int ChannelRegister(int voice) => voice < 9 ? voice : (voice - 9) | 0x100;
        private static int OperatorRegister(int voice)
        {
            ReadOnlySpan<int> map = [0, 1, 2, 8, 9, 10, 16, 17, 18];
            return PortableLibraryCompat.ReadAt(map, voice % 9) | (voice < 9 ? 0 : 0x100);
        }

        public bool HasVoice(int channel) => Voice(channel) >= 0;
        private int Voice(int channel)
        {
            int voice = this.channelToVoice[channel];
            return voice >= 0 && (voice & 0x80) == 0 ? voice : -1;
        }

        private int Allocate(int channel)
        {
            int previous = this.channelToVoice[channel];
            if (previous >= 0)
            {
                int hint = previous & 0x7F;
                if ((previous & 0x80) == 0 || this.voiceToChannel[hint] < 0 || this.voiceToChannel[hint] == channel)
                {
                    this.voiceToChannel[hint] = channel;
                    return this.channelToVoice[channel] = hint;
                }
            }

            int released = -1;
            int cut = -1;
            for (int voice = 0; voice < 18; voice++)
            {
                if (this.voiceToChannel[voice] < 0)
                {
                    this.voiceToChannel[voice] = channel;
                    return this.channelToVoice[channel] = voice;
                }

                if ((this.keyOnBlock[voice] & 0x20) == 0)
                {
                    released = voice;
                    if ((this.channelToVoice[this.voiceToChannel[voice]] & 0x80) != 0)
                    {
                        cut = voice;
                    }
                }
            }

            if (cut >= 0)
            {
                released = cut;
            }

            if (released >= 0)
            {
                this.channelToVoice[this.voiceToChannel[released]] = -1;
                this.voiceToChannel[released] = channel;
                this.channelToVoice[channel] = released;
            }

            return Voice(channel);
        }

        public void Move(int from, int to)
        {
            int voice = Voice(from);
            if (voice < 0)
            {
                return;
            }

            Cut(to);
            this.voiceToChannel[voice] = to;
            this.channelToVoice[from] = -1;
            this.channelToVoice[to] = voice;
        }

        public void NoteOff(int channel)
        {
            int voice = Voice(channel);
            if (voice >= 0 && (this.keyOnBlock[voice] & 0x20) != 0)
            {
                this.keyOnBlock[voice] &= ~0x20;
                this.synth.Port(0xB0 | ChannelRegister(voice), this.keyOnBlock[voice]);
            }
        }

        public void Cut(int channel)
        {
            int voice = Voice(channel);
            if (voice < 0)
            {
                return;
            }

            NoteOff(channel);
            Volume(channel, 0);
            this.voiceToChannel[voice] = -1;
            this.channelToVoice[channel] |= 0x80;
        }

        public void Patch(int channel, ReadOnlySpan<byte> patch)
        {
            int voice = Allocate(channel);
            if (voice < 0)
            {
                return;
            }

            patch.CopyTo(this.patches[voice]);
            int modulator = OperatorRegister(voice);
            for (int op = 0; op < 2; op++)
            {
                int address = modulator + op * 3;
                this.synth.Port(0x20 | address, PortableLibraryCompat.ReadAt(patch, op));
                this.synth.Port(0x40 | address, PortableLibraryCompat.ReadAt(patch, 2 + op));
                this.synth.Port(0x60 | address, PortableLibraryCompat.ReadAt(patch, 4 + op));
                this.synth.Port(0x80 | address, PortableLibraryCompat.ReadAt(patch, 6 + op));
                this.synth.Port(0xE0 | address, PortableLibraryCompat.ReadAt(patch, 8 + op));
            }

            this.synth.Port(0xC0 | ChannelRegister(voice), PortableLibraryCompat.ReadAt(patch, 10));
        }

        public void Frequency(int channel, uint frequency16, bool keyOff)
        {
            int voice = Voice(channel);
            if (voice < 0)
            {
                return;
            }

            uint milliHertz = (uint)(((ulong)frequency16 * 261625 + (8363 * 16) / 2) / (8363 * 16));
            int block = 7;
            int number = 1023;
            if (milliHertz <= 6208431)
            {
                block = milliHertz > 3104215 ? 7 : milliHertz > 1552107 ? 6 : milliHertz > 776053 ? 5 : milliHertz > 388026 ? 4 : milliHertz > 194013 ? 3 : milliHertz > 97006 ? 2 : milliHertz > 48503 ? 1 : 0;
                number = (int)(((ulong)milliHertz * (1u << (20 - block)) + 49716000 / 2) / 49716000);
            }

            number |= block << 10;
            this.keyOnBlock[voice] = (keyOff ? 0 : 0x20) | (number >> 8);
            this.synth.Port(0xA0 | ChannelRegister(voice), number & 255);
            this.synth.Port(0xB0 | ChannelRegister(voice), this.keyOnBlock[voice]);
            this.active = true;
        }

        private static int ScaledVolume(int volume, int level)
        {
            if (volume >= 63)
            {
                return level;
            }

            if (volume > 0)
            {
                volume++;
            }

            return (level & 0xC0) | (63 - ((63 - (level & 63)) * volume) / 64);
        }

        public void Volume(int channel, int volume, bool modulatorOnly = false)
        {
            int voice = Voice(channel);
            if (voice < 0)
            {
                return;
            }

            byte[] patch = this.patches[voice];
            int modulator = OperatorRegister(voice);
            if ((patch[10] & 1) != 0 || modulatorOnly)
            {
                this.synth.Port(0x40 | modulator, ScaledVolume(volume, patch[2]));
            }

            if (!modulatorOnly)
            {
                this.synth.Port(0x40 | (modulator + 3), ScaledVolume(volume, patch[3]));
            }
        }

        public void Pan(int channel, int panning)
        {
            int voice = Voice(channel);
            if (voice >= 0)
            {
                int value = this.patches[voice][10] & ~0x30;
                value |= (panning <= 170 ? 0x10 : 0) | (panning >= 85 ? 0x20 : 0);
                this.synth.Port(0xC0 | ChannelRegister(voice), value);
            }
        }

        public void Mix(Span<int> output)
        {
            if (!this.active)
            {
                return;
            }

            for (int i = 0; i < output.Length; i += 2)
            {
                this.synth.Sample(out int left, out int right);
                output[i] = unchecked(output[i] + left * 6169);
                output[i + 1] = unchecked(output[i + 1] + right * 6169);
            }
        }
    }
}
