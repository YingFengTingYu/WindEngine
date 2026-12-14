#nullable disable
using System;

// Managed port of OpenMPT 0.8.7 soundlib/opal.h.
// Opal by Shayde / Reality, released into the public domain; fixes by OpenMPT and JP Cimalando.
// Register timing, envelope tables and sample-rate conversion follow that pinned source.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    internal sealed class OpalSynth
    {
        private const int OPL3SampleRate = 49716, NumChannels = 18, NumOperators = 36;
        private const int EnvOff = -1, EnvAtt = 0, EnvDec = 1, EnvSus = 2, EnvRel = 3;
        private int sampleRate, sampleAccum, clock, tremoloClock, tremoloLevel, vibratoTick, vibratoClock;
        private readonly int[] lastOutput = new int[2], currOutput = new int[2];
        private readonly Channel[] chan = new Channel[NumChannels];
        private readonly Operator[] op = new Operator[NumOperators];
        private bool noteSel, tremoloDepth, vibratoDepth;
        private static readonly int[][] rateTables = [[1, 0, 1, 0, 1, 0, 1, 0], [1, 0, 1, 0, 0, 0, 1, 0], [1, 0, 0, 0, 1, 0, 0, 0], [1, 0, 0, 0, 0, 0, 0, 0],];
        private static readonly int[] expTable = [1018, 1013, 1007, 1002, 996, 991, 986, 980, 975, 969, 964, 959, 953, 948, 942, 937, 932, 927, 921, 916, 911, 906, 900, 895, 890, 885, 880, 874, 869, 864, 859, 854, 849, 844, 839, 834, 829, 824, 819, 814, 809, 804, 799, 794, 789, 784, 779, 774, 770, 765, 760, 755, 750, 745, 741, 736, 731, 726, 722, 717, 712, 708, 703, 698, 693, 689, 684, 680, 675, 670, 666, 661, 657, 652, 648, 643, 639, 634, 630, 625, 621, 616, 612, 607, 603, 599, 594, 590, 585, 581, 577, 572, 568, 564, 560, 555, 551, 547, 542, 538, 534, 530, 526, 521, 517, 513, 509, 505, 501, 496, 492, 488, 484, 480, 476, 472, 468, 464, 460, 456, 452, 448, 444, 440, 436, 432, 428, 424, 420, 416, 412, 409, 405, 401, 397, 393, 389, 385, 382, 378, 374, 370, 367, 363, 359, 355, 352, 348, 344, 340, 337, 333, 329, 326, 322, 318, 315, 311, 308, 304, 300, 297, 293, 290, 286, 283, 279, 276, 272, 268, 265, 262, 258, 255, 251, 248, 244, 241, 237, 234, 231, 227, 224, 220, 217, 214, 210, 207, 204, 200, 197, 194, 190, 187, 184, 181, 177, 174, 171, 168, 164, 161, 158, 155, 152, 148, 145, 142, 139, 136, 133, 130, 126, 123, 120, 117, 114, 111, 108, 105, 102, 99, 96, 93, 90, 87, 84, 81, 78, 75, 72, 69, 66, 63, 60, 57, 54, 51, 48, 45, 42, 40, 37, 34, 31, 28, 25, 22, 20, 17, 14, 11, 8, 6, 3, 0,];
        private static readonly int[] logSinTable = [2137, 1731, 1543, 1419, 1326, 1252, 1190, 1137, 1091, 1050, 1013, 979, 949, 920, 894, 869, 846, 825, 804, 785, 767, 749, 732, 717, 701, 687, 672, 659, 646, 633, 621, 609, 598, 587, 576, 566, 556, 546, 536, 527, 518, 509, 501, 492, 484, 476, 468, 461, 453, 446, 439, 432, 425, 418, 411, 405, 399, 392, 386, 380, 375, 369, 363, 358, 352, 347, 341, 336, 331, 326, 321, 316, 311, 307, 302, 297, 293, 289, 284, 280, 276, 271, 267, 263, 259, 255, 251, 248, 244, 240, 236, 233, 229, 226, 222, 219, 215, 212, 209, 205, 202, 199, 196, 193, 190, 187, 184, 181, 178, 175, 172, 169, 167, 164, 161, 159, 156, 153, 151, 148, 146, 143, 141, 138, 136, 134, 131, 129, 127, 125, 122, 120, 118, 116, 114, 112, 110, 108, 106, 104, 102, 100, 98, 96, 94, 92, 91, 89, 87, 85, 83, 82, 80, 78, 77, 75, 74, 72, 70, 69, 67, 66, 64, 63, 62, 60, 59, 57, 56, 55, 53, 52, 51, 49, 48, 47, 46, 45, 43, 42, 41, 40, 39, 38, 37, 36, 35, 34, 33, 32, 31, 30, 29, 28, 27, 26, 25, 24, 23, 23, 22, 21, 20, 20, 19, 18, 17, 17, 16, 15, 15, 14, 13, 13, 12, 12, 11, 10, 10, 9, 9, 8, 8, 7, 7, 7, 6, 6, 5, 5, 5, 4, 4, 4, 3, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0,];
        public OpalSynth(int sample_rate)
        {
            Init(sample_rate);
        }

        public void Init(int sample_rate)
        {
            this.clock = 0;
            this.tremoloClock = 0;
            this.tremoloLevel = 0;
            this.vibratoTick = 0;
            this.vibratoClock = 0;
            this.noteSel = false;
            this.tremoloDepth = false;
            this.vibratoDepth = false;
            for (int i = 0; i < NumOperators; i++)
            {
                this.op[i] = new Operator();
                this.op[i].SetMaster(this);
            }

            for (int i = 0; i < NumChannels; i++)
            {
                this.chan[i] = new Channel();
                this.chan[i].SetMaster(this);
            }

            ReadOnlySpan<int> chan_ops = [0, 1, 2, 6, 7, 8, 12, 13, 14, 18, 19, 20, 24, 25, 26, 30, 31, 32,];
            for (int i = 0; i < NumChannels; i++)
            {
                Channel chan = this.chan[i];
                int op = PortableLibraryCompat.ReadAt(chan_ops, i);
                if (i < 3 || (i >= 9 && i < 12))
                {
                    chan.SetOperators(this.op[op], this.op[op + 3], this.op[op + 6], this.op[op + 9]);
                }
                else
                {
                    chan.SetOperators(this.op[op], this.op[op + 3], null, null);
                }
            }

            for (int i = 0; i < NumOperators; i++)
            {
                this.op[i].ComputeRates();
            }

            SetSampleRate(sample_rate);
        }

        public void SetSampleRate(int sample_rate)
        {
            if (sample_rate == 0)
            {
                sample_rate = OPL3SampleRate;
            }

            this.sampleRate = sample_rate;
            this.sampleAccum = 0;
            this.lastOutput[0] = this.lastOutput[1] = 0;
            this.currOutput[0] = this.currOutput[1] = 0;
        }

        public void Port(int reg_num, int val)
        {
            ReadOnlySpan<int> op_lookup = [0, 1, 2, 3, 4, 5, -1, -1, 6, 7, 8, 9, 10, 11, -1, -1, 12, 13, 14, 15, 16, 17, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,];
            int type = reg_num & 0xE0;
            if (reg_num == 0xBD)
            {
                this.tremoloDepth = (val & 0x80) != 0;
                this.vibratoDepth = (val & 0x40) != 0;
                return;
            }

            if (type == 0x00)
            {
                if (reg_num == 0x104)
                {
                    int mask = 1;
                    for (int i = 0; i < 6; i++, mask <<= 1)
                    {
                        int chan = (ushort)(i < 3 ? i : i + 6);
                        Channel primary = this.chan[chan];
                        Channel secondary = this.chan[chan + 3];
                        if ((val & mask) != 0)
                        {
                            primary.SetChannelPair(secondary);
                            secondary.SetEnable(false);
                        }
                        else
                        {
                            primary.SetChannelPair(null);
                            secondary.SetEnable(true);
                        }
                    }
                }
                else if (reg_num == 0x08)
                {
                    this.noteSel = (val & 0x40) != 0;
                    for (int i = 0; i < NumChannels; i++)
                    {
                        this.chan[i].ComputeKeyScaleNumber();
                    }
                }
            }
            else if (type >= 0xA0 && type <= 0xC0)
            {
                int chan_num = reg_num & 15;
                if (chan_num >= 9)
                {
                    return;
                }

                if ((reg_num & 0x100) != 0)
                {
                    chan_num += 9;
                }

                Channel chan = this.chan[chan_num];
                Channel pair = chan.GetChannelPair();
                int numchans = pair != null ? 2 : 1;
                switch (reg_num & 0xF0)
                {
                    case 0xA0:
                        {
                            for (int i = 0; i < numchans; i++)
                            {
                                (i == 0 ? chan : pair).SetFrequencyLow(val);
                            }

                            break;
                        }

                    case 0xB0:
                        {
                            for (int i = 0; i < numchans; i++)
                            {
                                (i == 0 ? chan : pair).SetKeyOn((val & 0x20) != 0);
                                (i == 0 ? chan : pair).SetOctave(val >> 2 & 7);
                                (i == 0 ? chan : pair).SetFrequencyHigh(val & 3);
                            }

                            break;
                        }

                    case 0xC0:
                        {
                            chan.SetRightEnable((val & 0x20) != 0);
                            chan.SetLeftEnable((val & 0x10) != 0);
                            chan.SetFeedback(val >> 1 & 7);
                            chan.SetModulationType(val & 1);
                            break;
                        }
                }
            }
            else if ((type >= 0x20 && type <= 0x80) || type == 0xE0)
            {
                int op_num = PortableLibraryCompat.ReadAt(op_lookup, reg_num & 0x1F);
                if (op_num < 0)
                {
                    return;
                }

                if ((reg_num & 0x100) != 0)
                {
                    op_num += 18;
                }

                Operator op = this.op[op_num];
                switch (type)
                {
                    case 0x20:
                        {
                            op.SetTremoloEnable((val & 0x80) != 0);
                            op.SetVibratoEnable((val & 0x40) != 0);
                            op.SetSustainMode((val & 0x20) != 0);
                            op.SetEnvelopeScaling((val & 0x10) != 0);
                            op.SetFrequencyMultiplier(val & 15);
                            break;
                        }

                    case 0x40:
                        {
                            op.SetKeyScale(val >> 6);
                            op.SetOutputLevel(val & 0x3F);
                            break;
                        }

                    case 0x60:
                        {
                            op.SetAttackRate(val >> 4);
                            op.SetDecayRate(val & 15);
                            break;
                        }

                    case 0x80:
                        {
                            op.SetSustainLevel(val >> 4);
                            op.SetReleaseRate(val & 15);
                            break;
                        }

                    case 0xE0:
                        {
                            op.SetWaveform(val & 7);
                            break;
                        }
                }
            }
        }

        public void Sample(out int left, out int right)
        {
            while (this.sampleAccum >= this.sampleRate)
            {
                this.lastOutput[0] = this.currOutput[0];
                this.lastOutput[1] = this.currOutput[1];
                Output(out this.currOutput[0], out this.currOutput[1]);
                this.sampleAccum -= this.sampleRate;
            }

            int fract = (int)(((long)this.sampleAccum * 65536 + this.sampleRate / 2) / this.sampleRate);
            left = (short)(this.lastOutput[0] + ((fract * (this.currOutput[0] - this.lastOutput[0])) / 65536));
            right = (short)(this.lastOutput[1] + ((fract * (this.currOutput[1] - this.lastOutput[1])) / 65536));
            this.sampleAccum += OPL3SampleRate;
        }

        public void Output(out int left, out int right)
        {
            int leftmix = 0, rightmix = 0;
            for (int i = 0; i < NumChannels; i++)
            {
                int chanleft, chanright;
                this.chan[i].Output(out chanleft, out chanright);
                leftmix += chanleft;
                rightmix += chanright;
            }

            if (leftmix < -0x8000)
            {
                left = -0x8000;
            }
            else if (leftmix > 0x7FFF)
            {
                left = 0x7FFF;
            }
            else
            {
                left = (short)(leftmix);
            }

            if (rightmix < -0x8000)
            {
                right = -0x8000;
            }
            else if (rightmix > 0x7FFF)
            {
                right = 0x7FFF;
            }
            else
            {
                right = (short)(rightmix);
            }

            this.clock = (this.clock + 1) & 65535;
            this.tremoloClock = (this.tremoloClock + 1) % 13440;
            this.tremoloLevel = ((this.tremoloClock < 13440 / 2) ? this.tremoloClock : 13440 - this.tremoloClock) / 256;
            if (!this.tremoloDepth)
            {
                this.tremoloLevel >>= 2;
            }

            this.vibratoTick++;
            if (this.vibratoTick >= 1024)
            {
                this.vibratoTick = 0;
                this.vibratoClock = (this.vibratoClock + 1) & 7;
            }
        }

        private sealed class Channel
        {
            private readonly Operator[] op = new Operator[4];
            private OpalSynth master;
            private Channel channelPair;
            private int freq, octave, phaseStep, keyScaleNumber, feedbackShift, modulationType;
            private bool enable, leftEnable, rightEnable;
            public void SetMaster(OpalSynth master)
            {
                this.master = master;
            }

            public void SetOperators(Operator a, Operator b, Operator c, Operator d)
            {
                this.op[0] = a;
                this.op[1] = b;
                this.op[2] = c;
                this.op[3] = d;
                a?.SetChannel(this);
                b?.SetChannel(this);
                c?.SetChannel(this);
                d?.SetChannel(this);
            }

            public void SetEnable(bool on)
            {
                this.enable = on;
            }

            public void SetChannelPair(Channel pair)
            {
                this.channelPair = pair;
            }

            public int GetFreq() => this.freq;
            public int GetOctave() => this.octave;
            public int GetKeyScaleNumber() => this.keyScaleNumber;
            public int GetModulationType() => this.modulationType;
            public Channel GetChannelPair() => this.channelPair;
            public Channel()
            {
                this.master = null;
                this.freq = 0;
                this.octave = 0;
                this.phaseStep = 0;
                this.keyScaleNumber = 0;
                this.feedbackShift = 0;
                this.modulationType = 0;
                this.channelPair = null;
                this.enable = true;
                this.leftEnable = true;
                this.rightEnable = true;
            }

            public void Output(out int left, out int right)
            {
                if (!this.enable)
                {
                    left = right = 0;
                    return;
                }

                int vibrato = (this.freq >> 7) & 7;
                if (!this.master.vibratoDepth)
                {
                    vibrato >>= 1;
                }

                int clk = this.master.vibratoClock;
                if ((clk & 3) == 0)
                {
                    vibrato = 0;
                }
                else
                {
                    if ((clk & 1) != 0)
                    {
                        vibrato >>= 1;
                    }

                    vibrato <<= this.octave;
                    if ((clk & 4) != 0)
                    {
                        vibrato = -vibrato;
                    }
                }

                int output, acc;
                if (this.channelPair != null)
                {
                    if (this.channelPair.GetModulationType() == 0)
                    {
                        if (this.modulationType == 0)
                        {
                            output = this.op[0].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, this.feedbackShift);
                            output = this.op[1].Output(this.keyScaleNumber, this.phaseStep, vibrato, output, 0);
                            output = this.op[2].Output(this.keyScaleNumber, this.phaseStep, vibrato, output, 0);
                            output = this.op[3].Output(this.keyScaleNumber, this.phaseStep, vibrato, output, 0);
                        }
                        else
                        {
                            output = this.op[0].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, this.feedbackShift);
                            acc = this.op[1].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, 0);
                            acc = this.op[2].Output(this.keyScaleNumber, this.phaseStep, vibrato, acc, 0);
                            output += this.op[3].Output(this.keyScaleNumber, this.phaseStep, vibrato, acc, 0);
                        }
                    }
                    else
                    {
                        if (this.modulationType == 0)
                        {
                            output = this.op[0].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, this.feedbackShift);
                            output = this.op[1].Output(this.keyScaleNumber, this.phaseStep, vibrato, output, 0);
                            acc = this.op[2].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, 0);
                            output += this.op[3].Output(this.keyScaleNumber, this.phaseStep, vibrato, acc, 0);
                        }
                        else
                        {
                            output = this.op[0].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, this.feedbackShift);
                            acc = this.op[1].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, 0);
                            output += this.op[2].Output(this.keyScaleNumber, this.phaseStep, vibrato, acc, 0);
                            output += this.op[3].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, 0);
                        }
                    }
                }
                else
                {
                    if (this.modulationType == 0)
                    {
                        output = this.op[0].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, this.feedbackShift);
                        output = this.op[1].Output(this.keyScaleNumber, this.phaseStep, vibrato, output, 0);
                    }
                    else
                    {
                        output = this.op[0].Output(this.keyScaleNumber, this.phaseStep, vibrato, 0, this.feedbackShift);
                        output += this.op[1].Output(this.keyScaleNumber, this.phaseStep, vibrato);
                    }
                }

                left = this.leftEnable ? (short)output : 0;
                right = this.rightEnable ? (short)output : 0;
            }

            public void SetFrequencyLow(int freq)
            {
                this.freq = (this.freq & 0x300) | (freq & 0xFF);
                ComputePhaseStep();
            }

            public void SetFrequencyHigh(int freq)
            {
                this.freq = (this.freq & 0xFF) | ((freq & 3) << 8);
                ComputePhaseStep();
                ComputeKeyScaleNumber();
            }

            public void SetOctave(int oct)
            {
                this.octave = oct & 7;
                ComputePhaseStep();
                ComputeKeyScaleNumber();
            }

            public void SetKeyOn(bool on)
            {
                this.op[0].SetKeyOn(on);
                this.op[1].SetKeyOn(on);
            }

            public void SetLeftEnable(bool on)
            {
                this.leftEnable = on;
            }

            public void SetRightEnable(bool on)
            {
                this.rightEnable = on;
            }

            public void SetFeedback(int val)
            {
                this.feedbackShift = val != 0 ? 9 - val : 0;
            }

            public void SetModulationType(int type)
            {
                this.modulationType = type;
            }

            public void ComputePhaseStep()
            {
                this.phaseStep = (this.freq) << this.octave;
            }

            public void ComputeKeyScaleNumber()
            {
                int lsb = this.master.noteSel ? this.freq >> 9 : (this.freq >> 8) & 1;
                this.keyScaleNumber = this.octave << 1 | lsb;
                for (int i = 0; i < 4; i++)
                {
                    if (this.op[i] == null)
                    {
                        continue;
                    }

                    this.op[i].ComputeRates();
                    this.op[i].ComputeKeyScaleLevel();
                }
            }
        }

        private sealed class Operator
        {
            private OpalSynth master;
            private Channel chan;
            private uint phase;
            private int waveform, freqMultTimes2, envelopeStage, envelopeLevel, outputLevel, attackRate, decayRate, sustainLevel, releaseRate;
            private int attackShift, attackMask, attackAdd, decayShift, decayMask, decayAdd, releaseShift, releaseMask, releaseAdd, keyScaleShift, keyScaleLevel;
            private int[] attackTab, decayTab, releaseTab;
            private readonly int[] @out = new int[2];
            private bool keyOn, keyScaleRate, sustainMode, tremoloEnable, vibratoEnable;
            public void SetMaster(OpalSynth master)
            {
                this.master = master;
            }

            public void SetChannel(Channel channel)
            {
                this.chan = channel;
            }

            public Operator()
            {
                this.master = null;
                this.chan = null;
                this.phase = 0;
                this.waveform = 0;
                this.freqMultTimes2 = 1;
                this.envelopeStage = EnvOff;
                this.envelopeLevel = 0x1FF;
                this.attackRate = 0;
                this.decayRate = 0;
                this.sustainLevel = 0;
                this.releaseRate = 0;
                this.keyScaleShift = 0;
                this.keyScaleLevel = 0;
                this.@out[0] = this.@out[1] = 0;
                this.keyOn = false;
                this.keyScaleRate = false;
                this.sustainMode = false;
                this.tremoloEnable = false;
                this.vibratoEnable = false;
            }

            public int Output(int keyscalenum, int phase_step, int vibrato, int mod = 0, int fbshift = 0)
            {
                if (this.vibratoEnable)
                {
                    phase_step += vibrato;
                }

                this.phase = unchecked(this.phase + (uint)((phase_step * this.freqMultTimes2) / 2));
                int level = (this.envelopeLevel + this.outputLevel + this.keyScaleLevel + (this.tremoloEnable ? this.master.tremoloLevel : 0)) << 3;
                switch (this.envelopeStage)
                {
                    case EnvAtt:
                        {
                            int add = ((this.attackAdd >> this.attackTab[this.master.clock >> this.attackShift & 7]) * ~this.envelopeLevel) >> 3;
                            if (this.attackRate == 0)
                            {
                                add = 0;
                            }

                            if (this.attackMask != 0 && (this.master.clock & this.attackMask) != 0)
                            {
                                add = 0;
                            }

                            this.envelopeLevel += add;
                            if (this.envelopeLevel <= 0)
                            {
                                this.envelopeLevel = 0;
                                this.envelopeStage = EnvDec;
                            }

                            break;
                        }

                    case EnvDec:
                        {
                            int add = this.decayAdd >> this.decayTab[this.master.clock >> this.decayShift & 7];
                            if (this.decayRate == 0)
                            {
                                add = 0;
                            }

                            if (this.decayMask != 0 && (this.master.clock & this.decayMask) != 0)
                            {
                                add = 0;
                            }

                            this.envelopeLevel += add;
                            if (this.envelopeLevel >= this.sustainLevel)
                            {
                                this.envelopeLevel = this.sustainLevel;
                                this.envelopeStage = EnvSus;
                            }

                            break;
                        }

                    case EnvSus:
                        {
                            if (this.sustainMode)
                            {
                                break;
                            }

                            goto case EnvRel;
                        }

                    case EnvRel:
                        {
                            int add = this.releaseAdd >> this.releaseTab[this.master.clock >> this.releaseShift & 7];
                            if (this.releaseRate == 0)
                            {
                                add = 0;
                            }

                            if (this.releaseMask != 0 && (this.master.clock & this.releaseMask) != 0)
                            {
                                add = 0;
                            }

                            this.envelopeLevel += add;
                            if (this.envelopeLevel >= 0x1FF)
                            {
                                this.envelopeLevel = 0x1FF;
                                this.envelopeStage = EnvOff;
                                this.@out[0] = this.@out[1] = 0;
                                return 0;
                            }

                            break;
                        }

                    default:
                        this.@out[0] = this.@out[1] = 0;
                        return 0;
                }

                if (fbshift != 0)
                {
                    mod += (this.@out[0] + this.@out[1]) >> fbshift;
                }

                int phase = (ushort)(this.phase >> 10) + mod;
                int offset = phase & 0xFF;
                int logsin;
                bool negate = false;
                switch (this.waveform)
                {
                    case 0:
                        if ((phase & 0x100) != 0)
                        {
                            offset ^= 0xFF;
                        }

                        logsin = logSinTable[offset];
                        negate = (phase & 0x200) != 0;
                        break;
                    case 1:
                        if ((phase & 0x200) != 0)
                        {
                            offset = 0;
                        }
                        else if ((phase & 0x100) != 0)
                        {
                            offset ^= 0xFF;
                        }

                        logsin = logSinTable[offset];
                        break;
                    case 2:
                        if ((phase & 0x100) != 0)
                        {
                            offset ^= 0xFF;
                        }

                        logsin = logSinTable[offset];
                        break;
                    case 3:
                        if ((phase & 0x100) != 0)
                        {
                            offset = 0;
                        }

                        logsin = logSinTable[offset];
                        break;
                    case 4:
                        if ((phase & 0x200) != 0)
                        {
                            offset = 0;
                        }
                        else
                        {
                            if ((phase & 0x80) != 0)
                            {
                                offset ^= 0xFF;
                            }

                            offset = (offset + offset) & 0xFF;
                            negate = (phase & 0x100) != 0;
                        }

                        logsin = logSinTable[offset];
                        break;
                    case 5:
                        if ((phase & 0x200) != 0)
                        {
                            offset = 0;
                        }
                        else
                        {
                            offset = (offset + offset) & 0xFF;
                            if ((phase & 0x80) != 0)
                            {
                                offset ^= 0xFF;
                            }
                        }

                        logsin = logSinTable[offset];
                        break;
                    case 6:
                        logsin = 0;
                        negate = (phase & 0x200) != 0;
                        break;
                    default:
                        logsin = phase & 0x1FF;
                        if ((phase & 0x200) != 0)
                        {
                            logsin ^= 0x1FF;
                            negate = true;
                        }

                        logsin <<= 3;
                        break;
                }

                int mix = logsin + level;
                if (mix > 0x1FFF)
                {
                    mix = 0x1FFF;
                }

                int v = (expTable[mix & 0xFF] + 1024) >> (mix >> 8);
                v += v;
                if (negate)
                {
                    v = ~v;
                }

                this.@out[1] = this.@out[0];
                this.@out[0] = v;
                return v;
            }

            public void SetKeyOn(bool on)
            {
                if (this.keyOn == on)
                {
                    return;
                }

                this.keyOn = on;
                if (on)
                {
                    if (this.attackRate == 15)
                    {
                        this.envelopeStage = EnvDec;
                        this.envelopeLevel = 0;
                    }
                    else
                    {
                        this.envelopeStage = EnvAtt;
                    }

                    this.phase = 0;
                }
                else
                {
                    if (this.envelopeStage != EnvOff && this.envelopeStage != EnvRel)
                    {
                        this.envelopeStage = EnvRel;
                    }
                }
            }

            public void SetTremoloEnable(bool on)
            {
                this.tremoloEnable = on;
            }

            public void SetVibratoEnable(bool on)
            {
                this.vibratoEnable = on;
            }

            public void SetSustainMode(bool on)
            {
                this.sustainMode = on;
            }

            public void SetEnvelopeScaling(bool on)
            {
                this.keyScaleRate = on;
                ComputeRates();
            }

            public void SetFrequencyMultiplier(int scale)
            {
                ReadOnlySpan<int> mul_times_2 = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30,];
                this.freqMultTimes2 = PortableLibraryCompat.ReadAt(mul_times_2, scale & 15);
            }

            public void SetKeyScale(int scale)
            {
                ReadOnlySpan<int> kslShift = [8, 1, 2, 0];
                this.keyScaleShift = PortableLibraryCompat.ReadAt(kslShift, scale);
                ComputeKeyScaleLevel();
            }

            public void SetOutputLevel(int level)
            {
                this.outputLevel = level * 4;
            }

            public void SetAttackRate(int rate)
            {
                this.attackRate = rate;
                ComputeRates();
            }

            public void SetDecayRate(int rate)
            {
                this.decayRate = rate;
                ComputeRates();
            }

            public void SetSustainLevel(int level)
            {
                this.sustainLevel = level < 15 ? level : 31;
                this.sustainLevel *= 16;
            }

            public void SetReleaseRate(int rate)
            {
                this.releaseRate = rate;
                ComputeRates();
            }

            public void SetWaveform(int wave)
            {
                this.waveform = wave & 7;
            }

            public void ComputeRates()
            {
                int combined_rate = this.attackRate * 4 + (this.chan.GetKeyScaleNumber() >> (this.keyScaleRate ? 0 : 2));
                int rate_high = combined_rate >> 2;
                int rate_low = combined_rate & 3;
                this.attackShift = (ushort)(rate_high < 12 ? 12 - rate_high : 0);
                this.attackMask = (1 << this.attackShift) - 1;
                this.attackAdd = (rate_high < 12) ? 1 : 1 << (rate_high - 12);
                this.attackTab = rateTables[rate_low];
                if (this.attackRate == 15)
                {
                    this.attackAdd = 0xFFF;
                }

                combined_rate = this.decayRate * 4 + (this.chan.GetKeyScaleNumber() >> (this.keyScaleRate ? 0 : 2));
                rate_high = combined_rate >> 2;
                rate_low = combined_rate & 3;
                this.decayShift = (ushort)(rate_high < 12 ? 12 - rate_high : 0);
                this.decayMask = (1 << this.decayShift) - 1;
                this.decayAdd = (rate_high < 12) ? 1 : 1 << (rate_high - 12);
                this.decayTab = rateTables[rate_low];
                combined_rate = this.releaseRate * 4 + (this.chan.GetKeyScaleNumber() >> (this.keyScaleRate ? 0 : 2));
                rate_high = combined_rate >> 2;
                rate_low = combined_rate & 3;
                this.releaseShift = (ushort)(rate_high < 12 ? 12 - rate_high : 0);
                this.releaseMask = (1 << this.releaseShift) - 1;
                this.releaseAdd = (rate_high < 12) ? 1 : 1 << (rate_high - 12);
                this.releaseTab = rateTables[rate_low];
            }

            public void ComputeKeyScaleLevel()
            {
                ReadOnlySpan<int> levtab = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8, 12, 16, 20, 24, 28, 32, 0, 0, 0, 0, 0, 12, 20, 28, 32, 40, 44, 48, 52, 56, 60, 64, 0, 0, 0, 20, 32, 44, 52, 60, 64, 72, 76, 80, 84, 88, 92, 96, 0, 0, 32, 52, 64, 76, 84, 92, 96, 104, 108, 112, 116, 120, 124, 128, 0, 32, 64, 84, 96, 108, 116, 124, 128, 136, 140, 144, 148, 152, 156, 160, 0, 64, 96, 116, 128, 140, 148, 156, 160, 168, 172, 176, 180, 184, 188, 192, 0, 96, 128, 148, 160, 172, 180, 188, 192, 200, 204, 208, 212, 216, 220, 224,];
                int i = (this.chan.GetOctave() << 4) | (this.chan.GetFreq() >> 6);
                this.keyScaleLevel = PortableLibraryCompat.ReadAt(levtab, i) >> this.keyScaleShift;
            }
        }
    }
}
