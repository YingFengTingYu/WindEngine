#nullable enable
using System;

// XM sequencing behaviour adapted from OpenMPT 0.8.7, Snd_fx.cpp, Sndmix.cpp and ModChannel.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt in the repository.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    /// <summary>
    /// 实验性纯托管 MO3/XM 播放器。每个实例拥有独立音序、效果和混音状态。
    /// 仅接受 Mo3Module；没有 XM 文件导入入口。调用者负责串行化控制与音频回调。
    /// </summary>
    public sealed partial class Mo3Player
    {
        private readonly Mo3Module module;
        private readonly Random random = new();
        private readonly Mo3Opl? opl;
        private readonly XmChannel[] channels;
        private readonly Mo3Sample[] sustainSamples;
        private readonly Mo3Sample[] playbackSamples;
        private readonly short[]?[] mutableSamples;
        private readonly XmChannel[] tails;
        private readonly int[] tailOwners;
        private readonly XmChannel[] seekBackup;
        private readonly XmChannel[] scanLoopChannels;
        private readonly int[] channelVolumes;
        private readonly bool[] channelMuted;
        private readonly bool[] channelMixedThisTick;
        private readonly bool[] tailMixedThisTick;
        private readonly int[] orderOffsets;
        private readonly bool[] visitedRows;
        private readonly bool[] scanVisitedRows;
        private readonly int[] mixBuffer = new int[512 * 2];
        private int dryOffsetLeft;
        private int dryOffsetRight;
        private int tempo;
        private int speed;
        private int repeatCount;
        private int pendingOrder = -1;
        private int pendingRow = -1;
        private int samplesUntilNextTick;
        private int globalVolume = 256;
        private int patternDelay;
        private int frameDelay;
        private int patternLoopRow = -1;
        private int nextPatternStartRow;
        private bool started;
        private bool hasRendered;
        private bool ended;
        private bool fadingSong;
        private double positionSeconds;
        private double masterGain = 1;
        private Mo3Interpolation interpolation = Mo3Interpolation.Sinc8;
        public Mo3Player(Mo3Module module, int sampleRate = 44100)
        {
            PortableLibraryCompat.ThrowIfNull(module);
            if (sampleRate < 8000 || sampleRate > 192000)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), "采样率必须为 8000..192000 Hz。");
            }

            ValidateModule(module);
            this.module = module;
            SampleRate = sampleRate;
            this.sustainSamples = new Mo3Sample[module.Samples.Count];
            this.playbackSamples = new Mo3Sample[module.Samples.Count];
            this.mutableSamples = new short[module.Samples.Count][];
            bool invertLoops = false;
            if (module.ModuleType == Mo3ModuleType.Mod)
            {
                foreach (Mo3Pattern pattern in module.Patterns)
                {
                    var cells = pattern.Cells.Span;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var cell = PortableLibraryCompat.ReadAt(cells, i);
                        invertLoops |= cell.Effect == XmEffect.Extended && cell.Parameter >= 0xF0;
                    }
                }
            }

            for (int sample = 0; sample < this.sustainSamples.Length; sample++)
            {
                Mo3Sample source = module.Samples[sample];
                if (invertLoops && source.LoopMode != Mo3LoopMode.None && !source.IsOpl)
                {
                    // EFx mutates the waveform. Each player owns its copy so layered
                    // playback cannot corrupt another instance's shared module.
                    this.mutableSamples[sample] = source.Data.ToArray();
                    source = source with
                    {
                        Data = this.mutableSamples[sample]!
                    };
                }

                this.playbackSamples[sample] = source;
                if (source.IsOpl && this.opl == null)
                {
                    this.opl = new Mo3Opl(sampleRate);
                }

                this.sustainSamples[sample] = source.SustainLoopMode == Mo3LoopMode.None ? source : source with
                {
                    LoopMode = source.SustainLoopMode,
                    LoopStart = source.SustainStart,
                    LoopEnd = source.SustainEnd,
                };
            }

            this.channels = new XmChannel[module.ChannelCount];
            this.tails = new XmChannel[256 - module.ChannelCount];
            this.tailOwners = new int[this.tails.Length];
            this.seekBackup = new XmChannel[module.ChannelCount];
            this.scanLoopChannels = new XmChannel[module.ChannelCount];
            this.channelVolumes = new int[module.ChannelCount];
            this.channelMuted = new bool[module.ChannelCount];
            this.channelMixedThisTick = new bool[module.ChannelCount];
            this.tailMixedThisTick = new bool[this.tails.Length];
            Array.Fill(this.channelVolumes, 64);
            this.orderOffsets = new int[module.Orders.Length + 1];
            for (int order = 0; order < module.Orders.Length; order++)
            {
                this.orderOffsets[order + 1] = checked(this.orderOffsets[order] + (PortableLibraryCompat.ReadAt(module.Orders.Span, order) >= 254 ? 1 : module.Patterns[PortableLibraryCompat.ReadAt(module.Orders.Span, order)].RowCount));
            }

            this.visitedRows = new bool[this.orderOffsets[^1]];
            this.scanVisitedRows = new bool[this.visitedRows.Length];
            XmResampler.Prepare();
            _ = XmPitch.Frequency16(4608);
            ResetSequence();
            DurationSeconds = ScanSequence(-1, -1, false);
            ResetSequence();
        }

        public int SampleRate { get; }
        public int ChannelCount => this.channels.Length;
        public int CurrentOrder { get; private set; }
        public int CurrentRow { get; private set; }
        public int CurrentTick { get; private set; }
        public int CurrentTempo => this.tempo;
        public int CurrentSpeed => this.speed;
        public int SamplesUntilNextTick => this.samplesUntilNextTick;
        public double PositionSeconds => this.positionSeconds;
        public double DurationSeconds { get; }
        public bool IsEnded => this.ended;
        public int Tempo { get => this.tempo; set => this.tempo = Math.Clamp(value, 32, 512); }
        public int Speed { get => this.speed; set => this.speed = Math.Clamp(value, 1, 65535); }

        /// <summary>Remaining repeats after the current pass; -1 repeats indefinitely. Seeking does not replenish this count.</summary>
        public int RepeatCount
        {
            get => this.repeatCount;
            set
            {
                if (value < -1)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                this.repeatCount = value;
            }
        }

        public double MasterGain
        {
            get => this.masterGain;
            set
            {
                if (!double.IsFinite(value) || value < 0 || value > 64)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                this.masterGain = value;
            }
        }

        public Mo3Interpolation Interpolation
        {
            get => this.interpolation;
            set
            {
                if (value is not (Mo3Interpolation.Nearest or Mo3Interpolation.Linear or Mo3Interpolation.Cubic or Mo3Interpolation.Sinc8 or Mo3Interpolation.WindowedFir))
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                this.interpolation = value;
            }
        }

        public bool VolumeRamping { get; set; } = true;

        public void SetChannelVolume(int channel, double volume)
        {
            if ((uint)channel >= (uint)this.channels.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(channel));
            }

            if (!double.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(volume));
            }

            this.channelVolumes[channel] = (int)Math.Round(volume * 64, MidpointRounding.AwayFromZero);
        }

        /// <summary>与 libopenmpt interactive 的硬静音一致：下一 tick 起停止采样与包络推进，仍执行乐谱效果。</summary>
        public void SetChannelMuteStatus(int channel, bool muted)
        {
            if ((uint)channel >= (uint)this.channels.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(channel));
            }

            this.channelMuted[channel] = muted;
        }

        public bool GetChannelMuteStatus(int channel)
        {
            if ((uint)channel >= (uint)this.channels.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(channel));
            }

            return this.channelMuted[channel];
        }

        public double GetChannelVolume(int channel)
        {
            if ((uint)channel >= (uint)this.channels.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(channel));
            }

            return this.channelVolumes[channel] / 64.0;
        }

        /// <summary>与 seek.sync_samples=false 一样重建音序扫描状态、停止旧采样；目标行在下一次读取时执行。</summary>
        public bool SetPositionOrderRow(int order, int row)
        {
            if ((uint)order >= (uint)this.module.Orders.Length || PortableLibraryCompat.ReadAt(this.module.Orders.Span, order) >= 254 || (uint)row >= (uint)this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, order)].RowCount)
            {
                return false;
            }

            this.opl?.Reset();
            this.channels.CopyTo(this.seekBackup, 0);
            this.positionSeconds = ScanSequence(order, row, true);
            CurrentOrder = order;
            CurrentRow = row;
            CurrentTick = 0;
            this.started = false;
            this.ended = false;
            this.fadingSong = false;
            this.samplesUntilNextTick = 0;
            this.pendingOrder = this.pendingRow = -1;
            this.patternDelay = this.frameDelay = 0;
            this.patternLoopRow = -1;
            this.scanVisitedRows.CopyTo(this.visitedRows, 0);
            if (order == 0)
            {
                PortableLibraryCompat.ClearArray(this.tails);
            }
            else
            {
                // SetCurrentOrder stops NNA pitches, but GetLength(eAdjust) only resets pattern channels.
                // Retain a live tail's final PCM contribution for EndChannelOfs on the next read.
                for (int index = 0; index < this.tails.Length; index++)
                {
                    this.tails[index].Period = 0;
                }
            }

            // OpenMPT resetTotal restores the pattern-channel settings; the game reapplies saved gains.
            Array.Fill(this.channelVolumes, 64);
            return true;
        }

        /// <summary>写入交错立体声浮点 PCM，返回实际帧数；剩余输出清零。稳态调用不分配内存。</summary>
        public int ReadInterleavedStereo(Span<float> output) => ReadCore(output, false, 1);
        /// <summary>按完整请求边界读取并叠加 PCM；保留未读区域及其他声部，gain 为有限非负音量。稳态不分配。</summary>
        public int ReadAndMixInterleavedStereo(Span<float> destination, float gain)
        {
            if (!float.IsFinite(gain) || gain < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(gain));
            }

            return ReadCore(destination, true, gain);
        }

        private int ReadCore(Span<float> output, bool additive, float songGain)
        {
            if ((output.Length & 1) != 0)
            {
                throw new ArgumentException("立体声输出长度必须是偶数。", nameof(output));
            }

            int requestedFrames = output.Length / 2;
            this.hasRendered |= requestedFrames > 0;
            int rendered = 0;
            while (rendered < requestedFrames && !this.ended)
            {
                if (this.samplesUntilNextTick == 0 && !BeginTick())
                {
                    break;
                }

                int count = Math.Min(Math.Min(requestedFrames - rendered, this.samplesUntilNextTick), this.mixBuffer.Length / 2);
                Mix(output.Slice(rendered * 2, count * 2), count, additive, songGain);
                this.samplesUntilNextTick -= count;
                rendered += count;
                this.positionSeconds += count / (double)SampleRate;
            }

            if (!additive)
            {
                output.Slice(rendered * 2).Clear();
            }

            return rendered;
        }

        public int CopyChannelStates(Span<Mo3ChannelState> destination)
        {
            if (destination.Length < this.channels.Length)
            {
                throw new ArgumentException("状态缓冲区不能小于通道数。", nameof(destination));
            }

            for (int index = 0; index < this.channels.Length; index++)
            {
                ref XmChannel channel = ref this.channels[index];
                destination[index] = new Mo3ChannelState(index, channel.Instrument, channel.SampleIndex, channel.Note, channel.Period, channel.EffectivePeriod, channel.Position / 4294967296.0, (channel.Reverse ? -channel.Increment : channel.Increment) / 4294967296.0, channel.Volume, channel.Panning, channel.VolumeEnvelopeTick, channel.PanningEnvelopeTick, channel.FadeOut, channel.KeyOff, channel.Active);
            }

            return this.channels.Length;
        }

        private void ResetSequence()
        {
            this.opl?.Reset();
            this.patternDelay = this.frameDelay = this.nextPatternStartRow = 0;
            this.patternLoopRow = -1;
            this.tempo = this.module.DefaultTempo;
            this.speed = this.module.DefaultSpeed;
            this.globalVolume = this.module.DefaultGlobalVolume;
            int firstOrder = 0;
            int firstRow = 0;
            NormalizeOrder(ref firstOrder, ref firstRow);
            CurrentOrder = firstOrder;
            CurrentRow = CurrentTick = 0;
            this.positionSeconds = 0;
            this.started = this.ended = this.fadingSong = false;
            this.pendingOrder = this.pendingRow = -1;
            this.samplesUntilNextTick = 0;
            PortableLibraryCompat.ClearArray(this.visitedRows);
            PortableLibraryCompat.ClearArray(this.tails);
            for (int index = 0; index < this.channels.Length; index++)
            {
                ResetChannel(ref this.channels[index], index);
            }
        }

        private void ResetChannel(ref XmChannel channel, int index)
        {
            int oldOffset = channel.SampleOffset;
            int oldSlide = channel.VolumeSlide;
            int oldVolumeColumn = channel.VolumeColumnMemory;
            channel = default;
            channel.SampleIndex = -1;
            channel.LastVolumeEnvelopeTick = channel.LastPanningEnvelopeTick = channel.LastPitchEnvelopeTick = -1;
            channel.ReleaseEnvelopeValue = -1;
            channel.SampleOffset = oldOffset;
            channel.VolumeSlide = oldSlide;
            channel.VolumeColumnMemory = oldVolumeColumn;
            channel.Panning = this.module.ModuleType == Mo3ModuleType.Xm ? 128 : PortableLibraryCompat.ReadAt(this.module.ChannelPanning.Span, index) == 255 ? 256 : PortableLibraryCompat.ReadAt(this.module.ChannelPanning.Span, index);
            channel.Surround = this.module.ModuleType != Mo3ModuleType.Xm && PortableLibraryCompat.ReadAt(this.module.ChannelPanning.Span, index) == 127;
            if (channel.Surround)
            {
                channel.Panning = 128;
            }

            channel.FilterCutoff = 127;
            channel.GlobalVolume = this.module.ModuleType == Mo3ModuleType.It ? Math.Min(64, (int)PortableLibraryCompat.ReadAt(this.module.ChannelVolumes.Span, index)) : 64;
            channel.ExplicitSeekVolume = -1;
            channel.Cell = Mo3Cell.Empty;
        }

        private bool BeginTick()
        {
            if (this.fadingSong)
            {
                this.ended = true;
                return false;
            }

            if (this.started)
            {
                CurrentTick++;
                if (CurrentTick >= (this.speed + this.frameDelay) * (this.patternDelay + 1))
                {
                    CurrentTick = 0;
                    AdvanceRow();
                }
            }
            else
            {
                this.started = true;
            }

            if (CurrentTick == 0)
            {
                int index = this.orderOffsets[CurrentOrder] + CurrentRow;
                if (this.visitedRows[index])
                {
                    if (this.repeatCount == 0)
                    {
                        BeginSongFade();
                        return true;
                    }

                    if (this.repeatCount > 0)
                    {
                        this.repeatCount--;
                    }

                    PortableLibraryCompat.ClearArray(this.visitedRows);
                }

                this.visitedRows[index] = true;
                this.pendingOrder = this.pendingRow = -1;
                this.patternDelay = this.frameDelay = 0;
                this.patternLoopRow = -1;
                Mo3Pattern pattern = this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, CurrentOrder)];
                for (int channelIndex = 0; channelIndex < this.channels.Length; channelIndex++)
                {
                    ref XmChannel channel = ref this.channels[channelIndex];
                    // ProcessRow restores the previous mixer targets even on hard-muted channels.
                    channel.LeftVolume = channel.TargetLeftVolume;
                    channel.RightVolume = channel.TargetRightVolume;
                    channel.Cell = pattern.GetCell(CurrentRow, channelIndex);
                    if (this.module.ModuleType == Mo3ModuleType.It)
                    {
                        channel.Cell = RecallItEffect(ref channel, channel.Cell);
                    }

                    if (this.module.ModuleType == Mo3ModuleType.S3m)
                    {
                        channel.Cell = RecallS3mEffect(ref channel, channel.Cell);
                    }

                    if (this.module.ModuleType == Mo3ModuleType.Mtm && channel.Cell.Effect == XmEffect.Extended && (channel.Cell.Parameter & 0xF0) == 0xD0)
                    {
                        channel.Cell = channel.Cell with
                        {
                            Parameter = (byte)(0x90 | (channel.Cell.Parameter & 15))
                        };
                    }

                    channel.DelayTick = channel.Cell.Effect == XmEffect.DelayCut ? channel.Cell.Parameter >> 4 : channel.Cell.Effect is XmEffect.Extended or XmEffect.S3mExtended && (channel.Cell.Parameter & 0xF0) == 0xD0 ? Math.Max(this.module.ModuleType == Mo3ModuleType.It ? 1 : 0, channel.Cell.Parameter & 15) : 0;
                }
            }

            // Even gain-zero channels must execute timing and navigation commands.
            for (int channelIndex = 0; channelIndex < this.channels.Length; channelIndex++)
            {
                ProcessChannelTick(ref this.channels[channelIndex], channelIndex);
            }

            this.samplesUntilNextTick = Math.Max(1, (int)((long)SampleRate * 5 / (2 * this.tempo)));
            for (int channelIndex = 0; channelIndex < this.channels.Length; channelIndex++)
            {
                if (this.channels[channelIndex].TriggeredNote && this.channels[channelIndex].Sample?.IsOpl == true && this.channels[channelIndex].FilterEnabled)
                {
                    this.opl?.Volume(channelIndex, this.channels[channelIndex].FilterCutoff / 2, true);
                }

                if ((this.channels[channelIndex].Cell.Effect == XmEffect.MidiMacro && CurrentTick == 0) || this.channels[channelIndex].Cell.Effect == XmEffect.SmoothMidiMacro)
                {
                    ProcessMidiMacro(ref this.channels[channelIndex], this.channels[channelIndex].Cell.Parameter, this.channels[channelIndex].Cell.Effect == XmEffect.SmoothMidiMacro, channelIndex);
                }

                this.channelMixedThisTick[channelIndex] = !this.channelMuted[channelIndex];
                if (this.channelMuted[channelIndex])
                {
                    this.opl?.Cut(channelIndex);
                    continue;
                }

                PrepareChannelMix(ref this.channels[channelIndex], this.channelVolumes[channelIndex], channelIndex);
            }

            for (int tail = 0; tail < this.tails.Length; tail++)
            {
                int owner = this.tailOwners[tail];
                this.tailMixedThisTick[tail] = !this.channelMuted[owner] && (this.tails[tail].Active || (this.tails[tail].LastLeft | this.tails[tail].LastRight) != 0);
                if (this.tailMixedThisTick[tail])
                {
                    PrepareChannelMix(ref this.tails[tail], this.channelVolumes[owner], this.channels.Length + tail);
                }
            }

            return true;
        }

        private void AdvanceRow()
        {
            int order = CurrentOrder;
            int row = CurrentRow + 1;
            if (this.pendingOrder >= 0 || this.pendingRow >= 0)
            {
                order = this.pendingOrder >= 0 ? this.pendingOrder : order + 1;
                row = this.pendingRow >= 0 ? this.pendingRow : 0;
            }
            else if (row >= this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, order)].RowCount)
            {
                order++;
                row = this.nextPatternStartRow;
                this.nextPatternStartRow = 0;
            }

            if (this.pendingOrder < 0 && this.pendingRow < 0 && this.patternLoopRow >= 0)
            {
                order = CurrentOrder;
                row = this.patternLoopRow;
            }

            NormalizeOrder(ref order, ref row);
            if (row >= this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, order)].RowCount)
            {
                row = 0;
            }

            CurrentOrder = order;
            CurrentRow = row;
        }

        private void NormalizeOrder(ref int order, ref int row)
        {
            // FE skips an order; FF ends this sequence. The visited-row table
            // detects the restart and applies the configured repeat count.
            for (int attempt = 0; attempt <= this.module.Orders.Length; attempt++)
            {
                if (order >= this.module.Orders.Length || PortableLibraryCompat.ReadAt(this.module.Orders.Span, order) == 255)
                {
                    order = Math.Clamp(this.module.RestartOrder, 0, this.module.Orders.Length - 1);
                    row = 0;
                }

                if (PortableLibraryCompat.ReadAt(this.module.Orders.Span, order) < 254)
                {
                    return;
                }

                order++;
            }

            throw new Mo3FormatException("order", "No playable pattern is reachable from the sequence restart.");
        }

        private static void ValidateModule(Mo3Module module)
        {
            if (module.ChannelCount < 1 || module.Orders.IsEmpty)
            {
                throw new Mo3FormatException("playback-structure", "通道和播放顺序不能为空。");
            }

            for (int patternIndex = 0; patternIndex < module.Patterns.Count; patternIndex++)
            {
                Mo3Pattern pattern = module.Patterns[patternIndex];
                for (int row = 0; row < pattern.RowCount; row++)
                {
                    for (int channel = 0; channel < pattern.ChannelCount; channel++)
                    {
                        Mo3Cell cell = pattern.GetCell(row, channel);
                        bool supported = cell.Effect is XmEffect.None or XmEffect.Arpeggio or XmEffect.PortaUp or XmEffect.PortaDown or XmEffect.TonePortamento or XmEffect.Panning or XmEffect.SampleOffset or XmEffect.VolumeSlide or XmEffect.OrderJump or XmEffect.SetVolume or XmEffect.PatternBreak or XmEffect.SpeedTempo or XmEffect.Vibrato or XmEffect.Tremolo or XmEffect.TonePortamentoVolumeSlide or XmEffect.VibratoVolumeSlide or XmEffect.GlobalVolume or XmEffect.GlobalVolumeSlide or XmEffect.PanningSlide or XmEffect.KeyOff or XmEffect.EnvelopePosition or XmEffect.ExtraFinePortamento or XmEffect.Retrigger or XmEffect.Tremor or XmEffect.Panbrello or XmEffect.MidiMacro or XmEffect.SmoothMidiMacro;
                        supported |= cell.Effect is XmEffect.Finetune or XmEffect.SmoothFinetune or XmEffect.ParameterExtension or XmEffect.DelayCut or XmEffect.Extended or XmEffect.Speed or XmEffect.Tempo or XmEffect.S3mExtended or XmEffect.FineVibrato or XmEffect.ChannelVolume or XmEffect.ChannelVolumeSlide;
                        bool volumeSupported = PortableLibraryCompat.IsEnumDefined(cell.VolumeEffect);
                        if (!supported || !volumeSupported)
                        {
                            throw new Mo3FormatException("playback-effect", $"Pattern {patternIndex}, row {row}, channel {channel}: 效果 {cell.Effect}/{cell.Parameter:X2} 或音量列 {cell.VolumeEffect}/{cell.Volume:X2} 尚未实现。");
                        }
                    }
                }
            }
        }
    }
}
