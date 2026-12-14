#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace WindEngine.Audio.Tracker.Decoder
{
    /// <summary>已解析的 MO3 容器；内部乐谱采用 XM 音符与效果语义。数组索引从零开始。</summary>
    public sealed class Mo3Module
    {
        public string Name { get; internal init; } = string.Empty;
        public string Message { get; internal init; } = string.Empty;
        internal Mo3MidiMessage[][] MidiMacros { get; init; } = [];
        public byte ContainerVersion { get; internal init; }
        public uint Flags { get; internal init; }
        public Mo3ModuleType ModuleType { get; internal init; }
        public int DefaultGlobalVolume { get; internal init; } = 256;
        public ReadOnlyMemory<byte> ChannelVolumes { get; internal init; }
        public ReadOnlyMemory<byte> ChannelPanning { get; internal init; }
        public bool LinearSlides => (Flags & 1) != 0;
        public bool InstrumentMode => ModuleType == Mo3ModuleType.Xm || (Flags & 0x200) != 0;
        public bool ModPlugMode => (Flags & 0x10000) != 0;
        public int ChannelCount { get; internal init; }
        public int TrackCount { get; internal init; }
        public int RestartOrder { get; internal init; }
        public int DefaultSpeed { get; internal init; }
        public int DefaultTempo { get; internal init; }
        public int SamplePreAmp { get; internal init; }
        public ReadOnlyMemory<byte> Orders { get; internal init; }
        public IReadOnlyList<Mo3Pattern> Patterns { get; internal init; } = Array.Empty<Mo3Pattern>();
        public IReadOnlyList<Mo3Instrument> Instruments { get; internal init; } = Array.Empty<Mo3Instrument>();
        public IReadOnlyList<Mo3Sample> Samples { get; internal init; } = Array.Empty<Mo3Sample>();

        public static Mo3Module Load(ReadOnlyMemory<byte> data) => Mo3Loader.Load(data);
    }

    public enum Mo3ModuleType
    {
        Xm,
        Mod,
        Mtm,
        S3m,
        It
    }

    public sealed class Mo3Pattern
    {
        public int RowCount { get; }
        public int ChannelCount { get; }
        public ReadOnlyMemory<Mo3Cell> Cells { get; }

        internal Mo3Pattern(int rows, int channels, Mo3Cell[] cells)
        {
            RowCount = rows;
            ChannelCount = channels;
            Cells = cells;
        }

        public Mo3Cell GetCell(int row, int channel)
        {
            if ((uint)row >= (uint)RowCount || (uint)channel >= (uint)ChannelCount)
            {
                throw new ArgumentOutOfRangeException(nameof(row));
            }

            return PortableLibraryCompat.ReadAt(Cells.Span, row * ChannelCount + channel);
        }
    }

    /// <summary>Note: 0 无音符，1..96 为 XM C-0..B-7，255 为 NoteOff。Instrument: 0 无变更，其余从 1 开始。</summary>
    public readonly record struct Mo3Cell(byte Note, ushort Instrument, XmVolumeEffect VolumeEffect, byte Volume, XmEffect Effect, byte Parameter)
    {
        public static Mo3Cell Empty => new(0, 0, XmVolumeEffect.None, 0, XmEffect.None, 0);
    }

    public enum XmEffect : short
    {
        None = -1,
        Arpeggio = 0,
        PortaUp = 1,
        PortaDown = 2,
        TonePortamento = 3,
        Vibrato = 4,
        TonePortamentoVolumeSlide = 5,
        VibratoVolumeSlide = 6,
        Tremolo = 7,
        Panning = 8,
        SampleOffset = 9,
        VolumeSlide = 10,
        OrderJump = 11,
        SetVolume = 12,
        PatternBreak = 13,
        Extended = 14,
        SpeedTempo = 15,
        GlobalVolume = 16,
        GlobalVolumeSlide = 17,
        KeyOff = 20,
        EnvelopePosition = 21,
        PanningSlide = 25,
        Retrigger = 27,
        Tremor = 29,
        ExtraFinePortamento = 33,
        Panbrello = 34,
        MidiMacro = 35,
        SmoothMidiMacro = 36,
        Speed = 37,
        Tempo = 38,
        S3mExtended = 39,
        FineVibrato = 40,
        ChannelVolume = 41,
        ChannelVolumeSlide = 42,
        DelayCut = 43,
        ParameterExtension = 44,
        Finetune = 45,
        SmoothFinetune = 46,
    }

    public enum XmVolumeEffect : byte
    {
        None,
        Volume,
        Panning,
        TonePortamento,
        VolumeSlideUp,
        VolumeSlideDown,
        FineVolumeUp,
        FineVolumeDown,
        PanSlideLeft,
        PanSlideRight,
        VibratoSpeed,
        VibratoDepth,
        PortaUp,
        PortaDown,
        SampleOffset,
    }

    public sealed class Mo3Instrument
    {
        public string Name { get; internal set; } = string.Empty;
        /// <summary>96 个 XM 音符对应的全局采样槽（从 0 开始）；65535 表示无采样。</summary>
        public ReadOnlyMemory<ushort> SampleMap { get; internal set; }
        public ReadOnlyMemory<byte> NoteMap { get; internal set; }
        public Mo3Envelope PitchEnvelope { get; internal set; } = Mo3Envelope.Empty;
        public int GlobalVolume { get; internal set; } = 64;
        public byte NewNoteAction { get; internal set; }
        public byte DuplicateCheck { get; internal set; }
        public byte DuplicateAction { get; internal set; }
        public int PitchPanSeparation { get; internal set; }
        public int PitchPanCenter { get; internal set; }
        public int VolumeRampUp { get; internal set; }
        public uint PitchTempoLock { get; internal set; }
        public int MidiPitchWheelDepth { get; internal set; } = 2;
        public bool Muted { get; internal set; }
        public int VolumeSwing { get; internal set; }
        public int PanSwing { get; internal set; }
        public int FilterCutoff { get; internal set; } = -1;
        public int FilterResonance { get; internal set; } = -1;
        public int FilterMode { get; internal set; } = 255;
        public int CutoffSwing { get; internal set; }
        public int ResonanceSwing { get; internal set; }
        public int ResamplingMode { get; internal set; } = 5;
        internal int DefaultPanning { get; set; } = 128;
        public Mo3Envelope VolumeEnvelope { get; internal set; } = Mo3Envelope.Empty;
        public Mo3Envelope PanningEnvelope { get; internal set; } = Mo3Envelope.Empty;
        public int FadeOut { get; internal set; }
        public int Panning { get; internal set; } = -1;
        public byte VibratoType { get; internal set; }
        public byte VibratoSweep { get; internal set; }
        public byte VibratoDepth { get; internal set; }
        public byte VibratoRate { get; internal set; }
    }

    public sealed class Mo3Envelope
    {
        public static Mo3Envelope Empty { get; } = new();
        public bool Carry { get; internal set; }
        public bool Filter { get; internal set; }
        public int SustainEndPoint { get; internal set; }
        public int ReleasePoint { get; internal set; } = 255;
        public bool Enabled { get; internal set; }
        public bool Sustain { get; internal set; }
        public bool Loop { get; internal set; }
        public int SustainPoint { get; internal set; }
        public int LoopStartPoint { get; internal set; }
        public int LoopEndPoint { get; internal set; }
        public ReadOnlyMemory<Mo3EnvelopePoint> Points { get; internal set; }
    }

    public readonly record struct Mo3EnvelopePoint(int Tick, int Value);
    public enum Mo3LoopMode
    {
        None,
        Forward,
        PingPong
    }

    public enum Mo3SampleCompression
    {
        None,
        Delta,
        DeltaPrediction,
        Vorbis,
        Mpeg,
        SharedVorbis,
        Opl
    }

    public sealed record Mo3Sample
    {
        internal bool ItPingPong { get; init; }
        public string Name { get; internal init; } = string.Empty;
        public ReadOnlyMemory<short> Data { get; internal init; }
        /// <summary>PCM 按声道交错排列；8 位源采样扩展到 int16，但保留原量化精度。</summary>
        public int Channels { get; internal init; } = 1;
        public int SourceBitDepth { get; internal init; } = 16;
        public ReadOnlyMemory<byte> OplPatch { get; internal init; }
        public bool IsOpl => !OplPatch.IsEmpty;
        public int Length => IsOpl ? 4 : Data.Length / Channels;
        public int GlobalVolume { get; internal init; } = 64;
        public uint C5Speed { get; internal init; } = 8363;
        public int DeclaredLength { get; internal init; }
        public int LoopStart { get; internal init; }
        public int LoopEnd { get; internal init; }
        public Mo3LoopMode LoopMode { get; internal init; }
        public Mo3LoopMode SustainLoopMode { get; internal init; }
        public int SustainStart { get; internal init; }
        public int SustainEnd { get; internal init; }
        public byte VibratoType { get; internal init; }
        public byte VibratoSweep { get; internal init; }
        public byte VibratoDepth { get; internal init; }
        public byte VibratoRate { get; internal init; }
        public int FineTune { get; internal init; }
        public int RelativeNote { get; internal init; }
        public int Volume { get; internal init; }
        public int Panning { get; internal init; } = -1;
        public Mo3SampleCompression Compression { get; internal init; }
        public int EncoderDelayBytes { get; internal init; }
        public int CompressedSize { get; internal init; }
        /// <summary>扣除剩余编码延迟前，托管解码器输出的每声道帧数；不含已剥离的 MPEG 信息帧。</summary>
        public int DecodedFrameCount { get; internal init; }
    }

    /// <summary>格式损坏或超出已实现范围时给出可定位诊断，禁止以静音采样掩盖失败。</summary>
    public sealed class Mo3FormatException : IOException
    {
        public string Feature { get; }

        public Mo3FormatException(string feature, string message) : base($"MO3 [{feature}]: {message}")
        {
            Feature = feature;
        }

        public Mo3FormatException(string feature, string message, Exception inner) : base($"MO3 [{feature}]: {message}", inner)
        {
            Feature = feature;
        }
    }
}
